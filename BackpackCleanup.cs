using System.Windows.Media.Imaging;

namespace MabiLifeAssistant;

internal static class BackpackCleanup
{
    public static async Task<bool> TryRunAsync(BitmapSource gameplay, IntPtr handle, IGameWindowService window,
        Func<BitmapSource, CancellationToken, Task<IReadOnlyList<RecognizedLine>>> recognize,
        Func<bool> shouldStop, Action onStart, CancellationToken cancellationToken)
    {
        var width = gameplay.PixelWidth;
        var height = gameplay.PixelHeight;
        var detectedFromBadge = BackpackRecognition.HasLandscapeOverweightBadge(gameplay);
        if (!detectedFromBadge)
        {
            var warningArea = new CroppedBitmap(gameplay, new System.Windows.Int32Rect(
                width / 8, height * 7 / 10, width * 3 / 4, height * 26 / 100));
            warningArea.Freeze();
            if (!BackpackRecognition.HasOverweightWarning(await recognize(warningArea, cancellationToken)))
                return false;
        }
        if (Stopped())
            return false;

        onStart();
        if (!window.Focus(handle))
            throw new InvalidOperationException("無法切換至遊戲視窗開啟背包。");
        if (Stopped())
            return false;
        window.PressInventory(handle);

        var openedInventoryOrganize = false;
        var attempt = 0;
        while (attempt < 7)
        {
            var (frame, lines) = await ReadAsync(attempt++ == 0 ? 650 : 400);
            if (Stopped())
                return false;
            // Opening an already-overweight backpack can land directly on the organize dialog.
            var recognizedDialog = !detectedFromBadge || openedInventoryOrganize
                || BackpackRecognition.HasOverweightLandscapeInventoryBar(lines, width, height)
                ? BackpackRecognition.ReadOrganizeDialog(frame, lines) : null;
            if (recognizedDialog is null && openedInventoryOrganize && width > height)
            {
                var panel = new System.Windows.Int32Rect(width / 4, height / 10, width / 2, height * 9 / 10);
                var crop = new CroppedBitmap(frame, panel);
                crop.Freeze();
                var panelLines = await recognize(crop, cancellationToken);
                recognizedDialog = BackpackRecognition.ReadOrganizeDialog(frame, panelLines.Select(line =>
                {
                    var bounds = line.Bounds;
                    bounds.Offset(panel.X, panel.Y);
                    return line with { Bounds = bounds };
                }).ToArray());
                if (Stopped())
                    return false;
            }
            if (recognizedDialog is { } dialog)
            {
                if (dialog.BoldEnabled is false)
                {
                    window.Click(handle, dialog.Toggle);
                    for (var settle = 0; settle < 3 && dialog.BoldEnabled is not true; settle++)
                    {
                        (frame, lines) = await ReadAsync(500);
                        if (Stopped())
                            return false;
                        if (BackpackRecognition.ReadOrganizeDialog(frame, lines) is { } refreshed)
                            dialog = refreshed;
                    }
                }

                if (dialog.BoldEnabled is not true || dialog.Organize is not { } organize)
                    throw new InvalidOperationException("無法確認大膽整理已開啟，或找不到可執行的整理按鈕。");
                if (Stopped())
                    return false;
                window.Click(handle, organize);
                return await WaitForCompletionAsync();
            }

            if (!openedInventoryOrganize && BackpackRecognition.FindInventoryOrganize(lines, height) is { } entry)
            {
                window.Click(handle, entry);
                openedInventoryOrganize = true;
                // Opening the dialog begins a new transition with its own recognition attempts.
                attempt = 0;
            }
            else if (detectedFromBadge && !openedInventoryOrganize && BackpackRecognition.ConfirmsCleanup(lines)
                && BackpackRecognition.IsInventory(lines))
            {
                window.PressEscape(handle);
                return false;
            }
        }

        throw new InvalidOperationException("未能確認背包的簡單整理視窗。");

        async Task<bool> WaitForCompletionAsync()
        {
            var submittedReview = false;
            var closedReceipt = false;
            for (var attempt = 0; attempt < 12; attempt++)
            {
                var (frame, lines) = await ReadAsync(600);
                if (Stopped())
                    return false;
                if (BackpackRecognition.IsHighGradeReview(lines))
                {
                    if (!submittedReview && BackpackRecognition.FindHighGradeReviewConfirm(frame, lines) is { } confirm)
                    {
                        window.Click(handle, confirm);
                        submittedReview = true;
                    }
                    continue;
                }

                if (BackpackRecognition.IsCleanupReceipt(lines))
                {
                    if (!closedReceipt && BackpackRecognition.FindCleanupReceiptDismiss(frame, lines) is { } dismiss)
                    {
                        window.Click(handle, dismiss);
                        closedReceipt = true;
                    }
                    continue;
                }

                if (!BackpackRecognition.ConfirmsCleanup(lines))
                    continue;

                if (BackpackRecognition.IsInventory(lines))
                    window.PressEscape(handle);
                return true;
            }

            throw new InvalidOperationException("已送出一次整理，但無法確認背包重量已解除或遊戲已完成整理。");
        }

        async Task<(BitmapSource Frame, IReadOnlyList<RecognizedLine> Lines)> ReadAsync(int delay)
        {
            await Task.Delay(delay, cancellationToken);
            var frame = await Task.Run(() => window.CaptureClient(handle), cancellationToken);
            if (frame.PixelWidth != width || frame.PixelHeight != height)
                throw new InvalidOperationException("整理背包期間遊戲視窗尺寸有變動。");
            return (frame, await recognize(frame, cancellationToken));
        }

        bool Stopped()
        {
            cancellationToken.ThrowIfCancellationRequested();
            return shouldStop();
        }
    }
}
