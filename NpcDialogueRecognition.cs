using System.Windows;
using System.Windows.Media.Imaging;
using WpfPoint = System.Windows.Point;

namespace MabiLifeAssistant;

internal static class NpcDialogueRecognition
{
    private const double HeaderHeightRatio = 0.12;

    public static async Task<WpfPoint?> ReadSkipButtonAsync(
        BitmapSource frame,
        Func<BitmapSource, CancellationToken, Task<IReadOnlyList<RecognizedLine>>> recognizeAsync,
        CancellationToken cancellationToken)
    {
        var height = (int)Math.Ceiling(frame.PixelHeight * HeaderHeightRatio);
        var header = new CroppedBitmap(frame, new Int32Rect(0, 0, frame.PixelWidth, height));
        header.Freeze();
        return FindSkipButton(await recognizeAsync(header, cancellationToken), frame.PixelWidth, frame.PixelHeight);
    }

    internal static WpfPoint? FindSkipButton(IReadOnlyList<RecognizedLine> lines, int width, int height)
    {
        RecognizedLine? history = null;
        RecognizedLine? skip = null;
        foreach (var line in lines)
        {
            var bounds = line.Bounds;
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0
                || bounds.Top < 0 || bounds.Bottom > height * HeaderHeightRatio)
                continue;

            var text = ScreenTextRecognizer.Normalize(line.Text);
            if (text is "對話紀錄" or "對話記錄" && bounds.Left >= 0 && bounds.Right <= width * 0.20)
            {
                if (history is not null)
                    return null;
                history = line;
            }
            else if (text == "跳過對話" && bounds.Left >= width * 0.80 && bounds.Right <= width)
            {
                if (skip is not null)
                    return null;
                skip = line;
            }
        }

        if (history is null || skip is null)
            return null;

        static double CenterY(Rect rect) => rect.Top + rect.Height / 2;
        if (Math.Abs(CenterY(history.Bounds) - CenterY(skip.Bounds)) > height * 0.025)
            return null;

        return new WpfPoint(skip.Bounds.Left + skip.Bounds.Width / 2, CenterY(skip.Bounds));
    }
}
