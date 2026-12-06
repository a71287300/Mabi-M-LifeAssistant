namespace MabiLifeAssistant.Tests;

public sealed class AutomationOrchestratorTests
{
    [Fact]
    public void Rejects_a_skill_index_outside_the_supported_catalog()
    {
        var target = new MabiLifeAssistant.WindowChoice();

        Assert.Throws<ArgumentOutOfRangeException>(() => new MabiLifeAssistant.AutomationOrchestrator(
            target,
            MabiLifeAssistant.SkillCatalog.Names.Length,
            getLastUserInputMilliseconds: null!,
            openGuideAsync: null!,
            hasUserActedSince: null!,
            setStage: null!,
            setStatus: null!,
            reportRecoverableError: null!,
            recognizeFrameAsync: null!));
    }

    [Fact]
    public async Task Stops_before_interacting_when_window_is_unusable()
    {
        var orchestrator = new MabiLifeAssistant.AutomationOrchestrator(
            new MabiLifeAssistant.WindowChoice { Handle = new IntPtr(1) },
            selectedSkillIndex: 0,
            getLastUserInputMilliseconds: () => Environment.TickCount64,
            openGuideAsync: (_, _, _) => Task.FromResult<IReadOnlyList<MabiLifeAssistant.RecognizedLine>?>(Array.Empty<MabiLifeAssistant.RecognizedLine>()),
            hasUserActedSince: _ => false,
            setStage: _ => { },
            setStatus: (_, _, _) => { },
            reportRecoverableError: _ => { },
            recognizeFrameAsync: (_, _) => Task.FromResult<IReadOnlyList<MabiLifeAssistant.RecognizedLine>>(Array.Empty<MabiLifeAssistant.RecognizedLine>()),
            windowService: new FakeGameWindowService());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => orchestrator.RunAsync(CancellationToken.None));

        Assert.Contains("關閉或最小化", exception.Message);
    }

    [Fact]
    public async Task Rechecks_dialogue_and_only_clicks_skip_once_while_it_stays_open()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(9));
        var frame = BitmapTestFactory.Create(1280, 720, (_, _) => System.Windows.Media.Colors.Black);
        var window = new DialogueWindowService(frame);
        var reads = 0;
        var orchestrator = new AutomationOrchestrator(
            new WindowChoice { Handle = new IntPtr(1) },
            selectedSkillIndex: 0,
            getLastUserInputMilliseconds: () => Environment.TickCount64 - 10_000,
            openGuideAsync: (_, _, _) => throw new InvalidOperationException("Do not open the guide during dialogue."),
            hasUserActedSince: _ => false,
            setStage: _ => { },
            setStatus: (_, detail, _) =>
            {
                if (reads >= 4 && detail.Contains("已點擊", StringComparison.Ordinal))
                    cancellation.Cancel();
            },
            reportRecoverableError: _ => { },
            recognizeFrameAsync: (image, _) =>
            {
                Assert.Equal(87, image.PixelHeight);
                reads++;
                IReadOnlyList<RecognizedLine> lines =
                [
                    new("對話紀錄", new System.Windows.Rect(48, 29, 80, 20)),
                    new("跳過對話", new System.Windows.Rect(1150, 29, 80, 20))
                ];
                return Task.FromResult(reads == 3 ? Array.Empty<RecognizedLine>() : lines);
            },
            windowService: window);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => orchestrator.RunAsync(cancellation.Token));

        Assert.True(reads >= 4);
        Assert.Equal(1, window.FocusCount);
        Assert.Equal(new System.Windows.Point(1190, 39), Assert.Single(window.Clicks));
    }

    private sealed class DialogueWindowService(System.Windows.Media.Imaging.BitmapSource frame) : IGameWindowService
    {
        public int FocusCount { get; private set; }
        public List<System.Windows.Point> Clicks { get; } = [];
        public bool IsUsable(IntPtr handle) => true;
        public System.Windows.Media.Imaging.BitmapSource CaptureClient(IntPtr handle) => frame;
        public bool Focus(IntPtr handle)
        {
            FocusCount++;
            return true;
        }
        public void Click(IntPtr handle, System.Windows.Point point) => Clicks.Add(point);
        public void PressEscape(IntPtr handle) => throw new InvalidOperationException("No cancellation during dialogue.");
        public void PressInventory(IntPtr handle) => throw new InvalidOperationException("No inventory input during dialogue.");
        public Task DragAsync(IntPtr handle, System.Windows.Point from, System.Windows.Point to, Func<bool> shouldStop,
            CancellationToken cancellationToken) => throw new InvalidOperationException("No dragging during dialogue.");
        public IReadOnlyList<System.Windows.Point?> FindProceedButtons(System.Windows.Media.Imaging.BitmapSource source,
            IReadOnlyList<RecognizedLine> guideLines) => throw new InvalidOperationException("No skill clicks during dialogue.");
        public System.Windows.Point? FindConfirmationButton(System.Windows.Media.Imaging.BitmapSource source,
            IReadOnlyList<RecognizedLine>? lines = null) =>
            throw new InvalidOperationException("No collection confirmation during dialogue.");
    }

    private sealed class FakeGameWindowService : MabiLifeAssistant.IGameWindowService
    {
        public bool IsUsable(IntPtr handle) => false;

        public System.Windows.Media.Imaging.BitmapSource CaptureClient(IntPtr handle) =>
            throw new NotSupportedException();

        public bool Focus(IntPtr handle) => true;

        public void Click(IntPtr handle, System.Windows.Point point) =>
            throw new NotSupportedException();
        public void PressEscape(IntPtr handle) => throw new NotSupportedException();
        public void PressInventory(IntPtr handle) => throw new NotSupportedException();
        public Task DragAsync(IntPtr handle, System.Windows.Point from, System.Windows.Point to, Func<bool> shouldStop,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public IReadOnlyList<System.Windows.Point?> FindProceedButtons(System.Windows.Media.Imaging.BitmapSource source, IReadOnlyList<MabiLifeAssistant.RecognizedLine> guideLines) =>
            Array.Empty<System.Windows.Point?>();

        public System.Windows.Point? FindConfirmationButton(System.Windows.Media.Imaging.BitmapSource source,
            IReadOnlyList<RecognizedLine>? lines = null) => null;
    }
}
