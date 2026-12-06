using System.Windows;
using System.Windows.Media.Imaging;

namespace MabiLifeAssistant;

internal readonly record struct MissingCollectionItemsDialog(bool HasCancelButton);

internal static class MissingCollectionItemsRecognition
{
    public static async Task<MissingCollectionItemsDialog?> ReadAsync(
        BitmapSource frame,
        Func<BitmapSource, CancellationToken, Task<IReadOnlyList<RecognizedLine>>> recognizeAsync,
        CancellationToken cancellationToken)
    {
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        var portrait = height > width;
        var left = (int)(width * (portrait ? 0.10 : 0.27));
        var top = (int)(height * (portrait ? 0.23 : 0.38));
        var right = (int)Math.Ceiling(width * (portrait ? 0.90 : 0.73));
        var bottom = (int)Math.Ceiling(height * 0.98);
        var dialogRegion = new CroppedBitmap(frame, new Int32Rect(left, top, right - left, bottom - top));
        dialogRegion.Freeze();

        var lines = await recognizeAsync(dialogRegion, cancellationToken);
        var cancelPositions = new List<double>();
        double? titleY = null;
        foreach (var line in lines)
        {
            var bounds = line.Bounds;
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
                continue;

            var x = left + bounds.Left + bounds.Width / 2;
            var y = top + bounds.Top + bounds.Height / 2;
            if (x < width * 0.40 || x > width * 0.60)
                continue;

            var text = ScreenTextRecognizer.Normalize(line.Text);
            if (y >= height * (portrait ? 0.30 : 0.42) && y <= height * (portrait ? 0.77 : 0.66)
                && (text.Contains("沒有任務所需的道具", StringComparison.Ordinal)
                    || text.Contains("缺少任務所需的道具", StringComparison.Ordinal)))
            {
                titleY = y;
            }
            else if (y >= height * (portrait ? 0.58 : 0.77) && y <= height * (portrait ? 0.98 : 0.94)
                     && (text == "取消" || text.Equals("ESC取消", StringComparison.OrdinalIgnoreCase)))
            {
                cancelPositions.Add(y);
            }
        }

        return titleY is { } headingY
            ? new MissingCollectionItemsDialog(cancelPositions.Count == 1 && cancelPositions[0] >= headingY + height * 0.08)
            : null;
    }
}
