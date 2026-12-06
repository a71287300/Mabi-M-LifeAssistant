using System.Windows.Media.Imaging;

namespace MabiLifeAssistant;

internal sealed class AutomationOrchestrator
{
    public const int InputStabilitySeconds = 3;
    private const int VisualStabilitySeconds = 5;
    private const int DialogueProbeIntervalMs = 2500;
    private const int MissingItemsProbeIntervalMs = 1800;

    private readonly WindowChoice _target;
    private readonly int _initialSkillIndex;
    private readonly Func<long> _getLastUserInputMilliseconds;
    private readonly Func<WindowChoice, CancellationToken, Func<bool>?, Task<IReadOnlyList<RecognizedLine>?>> _openGuideAsync;
    private readonly Func<long, bool> _hasUserActedSince;
    private readonly Action<string> _setStage;
    private readonly Action<string, string, string> _setStatus;
    private readonly Action<Exception> _reportRecoverableError;
    private readonly IGameWindowService _windowService;
    private readonly Func<BitmapSource, CancellationToken, Task<IReadOnlyList<RecognizedLine>>> _recognizeFrameAsync;
    private readonly Action<int>? _onSkillChanged;
    private readonly Func<bool> _shouldContinueAfterMissingItems;
    private readonly Func<bool> _shouldCleanBackpack;

    public AutomationOrchestrator(
        WindowChoice target,
        int selectedSkillIndex,
        Func<long> getLastUserInputMilliseconds,
        Func<WindowChoice, CancellationToken, Func<bool>?, Task<IReadOnlyList<RecognizedLine>?>> openGuideAsync,
        Func<long, bool> hasUserActedSince,
        Action<string> setStage,
        Action<string, string, string> setStatus,
        Action<Exception> reportRecoverableError,
        Func<BitmapSource, CancellationToken, Task<IReadOnlyList<RecognizedLine>>> recognizeFrameAsync,
        IGameWindowService? windowService = null,
        Action<int>? onSkillChanged = null,
        Func<bool>? shouldContinueAfterMissingItems = null,
        Func<bool>? shouldCleanBackpack = null)
    {
        if (!SkillCatalog.IsValidIndex(selectedSkillIndex))
            throw new ArgumentOutOfRangeException(nameof(selectedSkillIndex));

        _target = target;
        _initialSkillIndex = selectedSkillIndex;
        _getLastUserInputMilliseconds = getLastUserInputMilliseconds ?? throw new ArgumentNullException(nameof(getLastUserInputMilliseconds));
        _openGuideAsync = openGuideAsync;
        _hasUserActedSince = hasUserActedSince;
        _setStage = setStage;
        _setStatus = setStatus;
        _reportRecoverableError = reportRecoverableError;
        _windowService = windowService ?? new NativeGameWindowService();
        _recognizeFrameAsync = recognizeFrameAsync ?? throw new ArgumentNullException(nameof(recognizeFrameAsync));
        _onSkillChanged = onSkillChanged;
        _shouldContinueAfterMissingItems = shouldContinueAfterMissingItems ?? (() => true);
        _shouldCleanBackpack = shouldCleanBackpack ?? (() => false);
    }

    public async Task<string> RunAsync(CancellationToken cancellationToken)
    {
        var lastInputSeen = _getLastUserInputMilliseconds();
        var lastUiUpdate = 0L;
        var motionDetector = new GameMotionDetector();
        var workStateClassifier = WorkStateClassifier.Create();
        var lastMotionAt = Environment.TickCount64;
        var lastMotionSampleAt = 0L;
        var roundTracker = new WorkStateRoundTracker();
        BitmapSource? latestFrame = null;
        BitmapSource? dialogueProbeFrame = null;
        var nextDialogueProbeAt = 0L;
        var dialogueVisible = false;
        var dialogueSkipSent = false;
        var skillIndex = _initialSkillIndex;
        var unavailableSkillCount = 0;
        var nextMissingItemsProbeAt = 0L;
        var nextBackpackProbeAt = 0L;
        var collectionPromptPending = false;
        var resumeOpenGuide = false;
        string? stopReason = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _setStage("檢查遊戲視窗");
            if (!_windowService.IsUsable(_target.Handle))
                throw new InvalidOperationException("遊戲視窗已關閉或最小化。請重新選取視窗後再開始。");

            var now = Environment.TickCount64;
            var lastInput = _getLastUserInputMilliseconds();
            if (now - lastMotionSampleAt >= 900)
            {
                _setStage("搜尋遊戲畫面中的指南針或工作圖案");
                var frame = await Task.Run(() => _windowService.CaptureClient(_target.Handle), cancellationToken);
                latestFrame = frame;
                var workPrediction = workStateClassifier.PredictAnywhere(frame);
                var observedState = workPrediction.State == WorkState.Unknown && motionDetector.IsWorkIndicatorActive(frame, workPrediction.Bounds)
                    ? WorkState.Working
                    : workPrediction.State;
                if (observedState == WorkState.Working)
                {
                    motionDetector.Reset();
                }
                else if (motionDetector.HasSignificantMotion(frame, workPrediction.Bounds))
                {
                    lastMotionAt = Environment.TickCount64;
                }

                // The stop square can be visible for fewer than three samples,
                // so the five-frame vote may never become WorkIndicatorActive.
                // Remember any confirmed working sample for this submitted
                // round instead of relying only on the debounced UI state.
                // A round must first show the in-game working indicator. Once
                // that indicator has disappeared and two consecutive idle
                // frames have arrived, release the round gate and start a
                // fresh stability timer for the next round.
                if (roundTracker.Observe(observedState))
                {
                    lastMotionAt = Environment.TickCount64;
                    motionDetector.Reset();
                }
                lastMotionSampleAt = Environment.TickCount64;
            }

            var inputIdleFor = Math.Max(0, now - lastInput);
            var visualIdleFor = Math.Max(0, now - lastMotionAt);
            if (resumeOpenGuide && _hasUserActedSince(lastInputSeen))
                resumeOpenGuide = false;

            var idleRemaining = Math.Max(
                InputStabilitySeconds * 1000L - inputIdleFor,
                resumeOpenGuide ? 0 : VisualStabilitySeconds * 1000L - visualIdleFor);

            if (_shouldCleanBackpack() && latestFrame is not null && now >= nextBackpackProbeAt
                && inputIdleFor >= InputStabilitySeconds * 1000L)
            {
                nextBackpackProbeAt = now + 1600;
                if (await BackpackCleanup.TryRunAsync(latestFrame, _target.Handle, _windowService, _recognizeFrameAsync,
                    () => !_shouldCleanBackpack() || _hasUserActedSince(lastInput),
                    () =>
                    {
                        _setStage("清理背包");
                        _setStatus("清理背包", "已偵測到背包超重，正在確認大膽整理。按 Esc 暫停。", "#E8C78B");
                    }, cancellationToken))
                {
                    var resumedAt = Environment.TickCount64;
                    nextBackpackProbeAt = resumedAt + 15000;
                    lastMotionAt = resumedAt;
                    lastMotionSampleAt = 0;
                    collectionPromptPending = false;
                    resumeOpenGuide = false;
                    dialogueVisible = false;
                    dialogueSkipSent = false;
                    roundTracker = new WorkStateRoundTracker();
                    motionDetector.Reset();
                    _setStatus("已清理背包", $"確認整理完成，將接續「{SkillCatalog.Names[skillIndex]}」。", "#A6E4C1");
                    lastUiUpdate = resumedAt;
                    continue;
                }
                if (_hasUserActedSince(lastInput))
                    continue;
            }

            if (latestFrame is not null && inputIdleFor >= InputStabilitySeconds * 1000L
                && now >= nextMissingItemsProbeAt && !roundTracker.WorkIndicatorActive
                && (collectionPromptPending || roundTracker.WaitingForRoundActivity))
            {
                nextMissingItemsProbeAt = now + MissingItemsProbeIntervalMs;
                if (await TrySwitchSkillAsync(latestFrame, lastInput))
                {
                    if (stopReason is not null)
                        return stopReason;
                    await Task.Delay(250, cancellationToken);
                    continue;
                }
            }

            var skillName = SkillCatalog.Names[skillIndex];
            if (roundTracker.WorkIndicatorActive && !resumeOpenGuide)
            {
                dialogueVisible = false;
                dialogueSkipSent = false;
                if (now - lastUiUpdate > 900)
                {
                    _setStatus("工作中", $"「{skillName}」進行中，已辨識遊戲的停止圖案。按 Esc 暫停。", "#67D99B");
                    lastUiUpdate = now;
                }

                await Task.Delay(250, cancellationToken);
                continue;
            }

            // An NPC conversation hides the HUD. Check unknown screens and verify
            // before opening the guide when a frame was classified as idle.
            var readyToOpenGuide = idleRemaining <= 0
                && !roundTracker.WorkStateUnknown && !roundTracker.WaitingForRoundActivity;
            var probeBeforeOpeningGuide = readyToOpenGuide && !dialogueVisible && latestFrame != dialogueProbeFrame;
            var probeWaitingScreen = (roundTracker.WorkStateUnknown || dialogueVisible) && now >= nextDialogueProbeAt;
            if (!resumeOpenGuide && (probeBeforeOpeningGuide || probeWaitingScreen)
                && inputIdleFor >= InputStabilitySeconds * 1000L && latestFrame is not null)
            {
                _setStage("辨識 NPC 對話");
                var skip = await NpcDialogueRecognition.ReadSkipButtonAsync(latestFrame, _recognizeFrameAsync, cancellationToken);
                dialogueProbeFrame = latestFrame;
                nextDialogueProbeAt = Environment.TickCount64 + DialogueProbeIntervalMs;
                if (skip.HasValue)
                    dialogueVisible = true;
                else if (!dialogueSkipSent || !roundTracker.WorkStateUnknown)
                {
                    // A missed OCR frame alone does not prove the dialogue was dismissed.
                    dialogueVisible = false;
                    dialogueSkipSent = false;
                }

                if (skip.HasValue && !dialogueSkipSent && !_hasUserActedSince(lastInput)
                    && await TrySkipNpcDialogueAsync(lastInput, cancellationToken))
                {
                    dialogueSkipSent = true;
                    roundTracker.ResetObservations();
                    motionDetector.Reset();
                    lastMotionAt = Environment.TickCount64;
                    lastMotionSampleAt = 0;
                }

                if (!dialogueVisible && roundTracker.WorkStateUnknown && !roundTracker.WaitingForRoundActivity
                    && !collectionPromptPending && latestFrame.PixelHeight > latestFrame.PixelWidth)
                {
                    var visibleLines = await _recognizeFrameAsync(latestFrame, cancellationToken);
                    if (PortraitLifeGuide.IsVisible(visibleLines, latestFrame.PixelWidth, latestFrame.PixelHeight)
                        && !_hasUserActedSince(lastInput))
                    {
                        resumeOpenGuide = true;
                        lastInputSeen = lastInput;
                        continue;
                    }
                }
            }

            if (dialogueVisible)
            {
                if (now - lastUiUpdate > 900)
                {
                    _setStatus("NPC 對話", dialogueSkipSent
                        ? "已點擊「跳過對話」，正在確認返回遊戲畫面。"
                        : "已辨識 NPC 對話，等待可以安全點擊「跳過對話」。", "#E8C78B");
                    lastUiUpdate = now;
                }
                await Task.Delay(250, cancellationToken);
                continue;
            }

            if (roundTracker.WorkStateUnknown && !resumeOpenGuide)
            {
                if (now - lastUiUpdate > 900)
                {
                    _setStatus("確認中", "尚未連續找到可確認的指南針或工作圖案，暫停辨識與點擊以避免誤操作。按 Esc 暫停。", "#E8C78B");
                    lastUiUpdate = now;
                }

                await Task.Delay(250, cancellationToken);
                continue;
            }

            if (roundTracker.WaitingForRoundActivity)
            {
                if (now - lastUiUpdate > 900)
                {
                    var workSeenText = roundTracker.RoundWorkSeen ? "已確認工作圖案出現" : "等待確認工作圖案出現";
                    _setStatus("等待完成", $"「{skillName}」{workSeenText}；確認停止後，等待指南針穩定 {VisualStabilitySeconds} 秒再開始下一輪。按 Esc 暫停。", "#E8C78B");
                    lastUiUpdate = now;
                }

                await Task.Delay(250, cancellationToken);
                continue;
            }

            if (now - lastUiUpdate > 900)
            {
                var waitingSeconds = (int)Math.Ceiling(Math.Max(0, idleRemaining) / 1000d);
                var inputStableSeconds = Math.Min(InputStabilitySeconds, inputIdleFor / 1000);
                var visualStableSeconds = Math.Min(VisualStabilitySeconds, visualIdleFor / 1000);
                var runTitle = waitingSeconds > 0 ? "閒置中" : "準備開始";
                var runDetail = waitingSeconds > 0 && resumeOpenGuide
                    ? $"生活力指南已開啟，等待輸入穩定後接續「{skillName}」。按 Esc 暫停。"
                    : waitingSeconds > 0
                    ? $"等待「{skillName}」：輸入穩定 {inputStableSeconds}/{InputStabilitySeconds} 秒，指南針穩定 {visualStableSeconds}/{VisualStabilitySeconds} 秒。按 Esc 暫停。"
                    : $"鍵鼠與指南針已穩定，即將執行「{skillName}」。按 Esc 暫停。";
                _setStatus(runTitle, runDetail, "#A6E4C1");
                lastUiUpdate = now;
            }

            if (idleRemaining > 0)
            {
                await Task.Delay(250, cancellationToken);
                continue;
            }

            if (_hasUserActedSince(lastInput))
                continue;
            lastInputSeen = lastInput;
            _setStage("切換至指定遊戲視窗");
            if (!_windowService.Focus(_target.Handle))
            {
                _reportRecoverableError(new InvalidOperationException("指定視窗目前無法取得前景焦點；程式沒有送出任何遊戲操作。"));
                await Task.Delay(1000, cancellationToken);
                continue;
            }

            await Task.Delay(250, cancellationToken);
            if (_hasUserActedSince(lastInputSeen))
                continue;

            _setStage("辨識生活力指南");
            _setStatus("辨識中", "只分析選取視窗；先確認生活力指南，再定位所選技能。按 Esc 可停止。", "#A6D7E4");
            collectionPromptPending = false;
            var lines = await _openGuideAsync(_target, cancellationToken, () => _hasUserActedSince(lastInputSeen));
            if (lines is null || _hasUserActedSince(lastInputSeen))
                continue;
            resumeOpenGuide = false;

            _setStage("定位所選採集項目");
            var skillFrame = await Task.Run(() => _windowService.CaptureClient(_target.Handle), cancellationToken);
            var skillLines = await _recognizeFrameAsync(skillFrame, cancellationToken);
            var (proceedButton, expectedResource) = await FindProceedAsync(skillFrame, skillLines, skillIndex, lastInputSeen, cancellationToken);
            if (_hasUserActedSince(lastInputSeen))
                continue;
            if (proceedButton is null)
                throw new InvalidOperationException($"生活力指南已確認，但無法確認「{skillName}」名稱與對應的綠色進行按鈕。");

            cancellationToken.ThrowIfCancellationRequested();
            _setStage("點擊所選採集項目的進行按鈕");
            _windowService.Click(_target.Handle, proceedButton.Value);
            collectionPromptPending = true;
            nextMissingItemsProbeAt = 0;
            await Task.Delay(450, cancellationToken);
            if (_hasUserActedSince(lastInputSeen))
                continue;

            _setStage("等待遊戲確認視窗");
            System.Windows.Point? confirmationButton = null;
            var missingItemsDetected = false;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                await Task.Delay(attempt == 0 ? 250 : 350, cancellationToken);
                var confirmationFrame = await Task.Run(() => _windowService.CaptureClient(_target.Handle), cancellationToken);
                if (await TrySwitchSkillAsync(confirmationFrame, lastInputSeen))
                {
                    missingItemsDetected = true;
                    break;
                }
                var confirmationLines = confirmationFrame.PixelHeight > confirmationFrame.PixelWidth
                    ? await _recognizeFrameAsync(confirmationFrame, cancellationToken)
                    : null;
                confirmationButton = _windowService.FindConfirmationButton(confirmationFrame, confirmationLines);
                if (confirmationButton.HasValue && expectedResource is not null && confirmationLines is not null
                    && !PortraitLifeGuide.ConfirmationMatchesResource(confirmationLines, expectedResource, confirmationFrame.PixelHeight))
                {
                    confirmationButton = null;
                    continue;
                }
                if (confirmationButton is not null)
                    break;
            }

            if (stopReason is not null)
                return stopReason;
            if (missingItemsDetected || _hasUserActedSince(lastInputSeen))
                continue;

            if (confirmationButton is not { } confirmationPoint)
                throw new InvalidOperationException("點擊採集項目後，連續 3 次擷取都找不到確認按鈕；已停止，沒有進入下一輪等待。");

            _setStage("確認十次採集");
            _setStatus("確認採集", "已定位遊戲確認視窗，正在確認十次採集。按 Esc 可停止。", "#A6D7E4");
            if (_hasUserActedSince(lastInputSeen))
                continue;
            cancellationToken.ThrowIfCancellationRequested();
            _windowService.Click(_target.Handle, confirmationPoint);
            await Task.Delay(450, cancellationToken);

            _setStage("等待遊戲動作完成");
            collectionPromptPending = false;
            nextMissingItemsProbeAt = 0;
            roundTracker.BeginRound();
            motionDetector.Reset();
            lastMotionAt = Environment.TickCount64;
            lastMotionSampleAt = 0;
            _setStatus("等待採集", $"已送出「{skillName}」十次採集的確認，等待遊戲開始。按 Esc 暫停。", "#E8C78B");
            lastUiUpdate = Environment.TickCount64;
        }

        async Task<bool> TrySwitchSkillAsync(BitmapSource frame, long lastInput)
        {
            if (await MissingCollectionItemsRecognition.ReadAsync(frame, _recognizeFrameAsync, cancellationToken) is null)
                return false;
            cancellationToken.ThrowIfCancellationRequested();
            var missingSkill = SkillCatalog.Names[skillIndex];
            if (!_shouldContinueAfterMissingItems())
                return StopForMissingItems($"「{missingSkill}」缺少所需道具，自動延續工作已關閉。");
            if (_hasUserActedSince(lastInput))
                return true;

            _setStage("取消缺少道具提示");
            if (!_windowService.Focus(_target.Handle))
                throw new InvalidOperationException("無法切換至遊戲視窗以取消缺少道具提示。");

            var freshFrame = await Task.Run(() => _windowService.CaptureClient(_target.Handle), cancellationToken);
            var dialog = await MissingCollectionItemsRecognition.ReadAsync(freshFrame, _recognizeFrameAsync, cancellationToken);
            if (dialog is null || _hasUserActedSince(lastInput))
                return true;
            if (!dialog.Value.HasCancelButton)
                throw new InvalidOperationException("已辨識缺少道具提示，但無法確認取消按鈕的位置。");

            cancellationToken.ThrowIfCancellationRequested();
            _windowService.PressEscape(_target.Handle);
            var dismissedFrames = 0;
            var frameAfterCancel = freshFrame;
            for (var attempt = 0; attempt < 4 && dismissedFrames < 2; attempt++)
            {
                await Task.Delay(350, cancellationToken);
                frameAfterCancel = await Task.Run(() => _windowService.CaptureClient(_target.Handle), cancellationToken);
                var remainingDialog = await MissingCollectionItemsRecognition.ReadAsync(frameAfterCancel, _recognizeFrameAsync, cancellationToken);
                dismissedFrames = remainingDialog is null ? dismissedFrames + 1 : 0;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (dismissedFrames < 2)
                throw new InvalidOperationException("送出取消後缺少道具的提示仍在，無法切換採集項目。");
            if (!_shouldContinueAfterMissingItems())
                return StopForMissingItems($"「{missingSkill}」缺少所需道具，自動延續工作已關閉。");

            unavailableSkillCount++;
            if (unavailableSkillCount == SkillCatalog.Names.Length)
                return StopForMissingItems("八種生活技能都缺少所需道具，已停止自動生活。");

            skillIndex = (skillIndex + 1) % SkillCatalog.Names.Length;
            _onSkillChanged?.Invoke(skillIndex);
            _setStatus("切換採集項目", $"「{missingSkill}」缺少所需道具，將接續「{SkillCatalog.Names[skillIndex]}」。", "#E8C78B");
            lastUiUpdate = Environment.TickCount64;

            // Depending on when the game raised the prompt, Cancel can return
            // to the guide rather than to the world with its compass visible.
            if (!_hasUserActedSince(lastInput))
            {
                var linesAfterCancel = await _recognizeFrameAsync(frameAfterCancel, cancellationToken);
                resumeOpenGuide = frameAfterCancel.PixelHeight > frameAfterCancel.PixelWidth
                    ? PortraitLifeGuide.IsVisible(linesAfterCancel, frameAfterCancel.PixelWidth, frameAfterCancel.PixelHeight)
                    : RecognitionRules.IsLifeSkillsGuide(linesAfterCancel);
            }
            collectionPromptPending = false;
            dialogueVisible = false;
            dialogueSkipSent = false;
            roundTracker = new WorkStateRoundTracker();
            motionDetector.Reset();
            lastInputSeen = lastInput;
            lastMotionAt = Environment.TickCount64;
            lastMotionSampleAt = 0;
            return true;
        }

        bool StopForMissingItems(string reason)
        {
            stopReason = reason;
            _setStatus("已停止", reason, "#E8C78B");
            return true;
        }
    }

    private async Task<(System.Windows.Point? Button, string? Resource)> FindProceedAsync(BitmapSource frame, IReadOnlyList<RecognizedLine> lines,
        int skillIndex, long lastInput, CancellationToken cancellationToken)
    {
        var buttons = _windowService.FindProceedButtons(frame, lines);
        var button = buttons.ElementAtOrDefault(skillIndex);
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        if (height <= width)
            return (button, null);
        if (button is { } visible)
            return (visible, PortraitLifeGuide.ReadResource(lines, visible, width, height));

        var skill = SkillCatalog.Names[skillIndex];
        // Scan from the current scroll position toward the end, then back to
        // the beginning. Skill order can vary with the character's levels.
        foreach (var direction in new[] { 1, -1 })
        {
            var unchangedFrames = 0;
            for (var drag = 0; drag < 16 && unchangedFrames < 2; drag++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_hasUserActedSince(lastInput) || !PortraitLifeGuide.IsVisible(lines, width, height))
                    return (null, null);

                _setStage("拖動直式採集列表");
                _setStatus("搜尋採集項目", $"正在直式生活力指南中尋找「{skill}」。按 Esc 暫停。", "#A6D7E4");
                var upper = new System.Windows.Point(width * 0.52, height * 0.58);
                var lower = new System.Windows.Point(width * 0.52, height * 0.73);
                await _windowService.DragAsync(_target.Handle,
                    direction > 0 ? lower : upper, direction > 0 ? upper : lower,
                    () => _hasUserActedSince(lastInput), cancellationToken);
                await Task.Delay(1000, cancellationToken);
                if (_hasUserActedSince(lastInput))
                    return (null, null);

                var before = PortraitLifeGuide.ReadListPositions(lines, width, height);
                frame = await Task.Run(() => _windowService.CaptureClient(_target.Handle), cancellationToken);
                if (frame.PixelWidth != width || frame.PixelHeight != height)
                    throw new InvalidOperationException("搜尋採集項目時遊戲視窗尺寸有變動。");
                lines = await _recognizeFrameAsync(frame, cancellationToken);
                button = _windowService.FindProceedButtons(frame, lines).ElementAtOrDefault(skillIndex);
                for (var sample = 0; sample < 4 && button is { } previousPoint; sample++)
                {
                    await Task.Delay(300, cancellationToken);
                    if (_hasUserActedSince(lastInput))
                        return (null, null);
                    frame = await Task.Run(() => _windowService.CaptureClient(_target.Handle), cancellationToken);
                    if (frame.PixelWidth != width || frame.PixelHeight != height)
                        throw new InvalidOperationException("搜尋採集項目時遊戲視窗尺寸有變動。");
                    lines = await _recognizeFrameAsync(frame, cancellationToken);
                    button = _windowService.FindProceedButtons(frame, lines).ElementAtOrDefault(skillIndex);
                    if (button is { } settled && (settled - previousPoint).Length <= 3)
                        return (settled, PortraitLifeGuide.ReadResource(lines, settled, width, height));
                }

                var after = PortraitLifeGuide.ReadListPositions(lines, width, height);
                unchangedFrames = PortraitLifeGuide.ListHasMoved(before, after, height) ? 0 : unchangedFrames + 1;
            }
        }

        return (null, null);
    }

    private async Task<bool> TrySkipNpcDialogueAsync(long lastInput, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_windowService.Focus(_target.Handle))
            return false;

        var frame = await Task.Run(() => _windowService.CaptureClient(_target.Handle), cancellationToken);
        var skip = await NpcDialogueRecognition.ReadSkipButtonAsync(frame, _recognizeFrameAsync, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (skip is not { } point || _hasUserActedSince(lastInput))
            return false;

        _setStage("跳過 NPC 對話");
        _windowService.Click(_target.Handle, point);
        return true;
    }
}
