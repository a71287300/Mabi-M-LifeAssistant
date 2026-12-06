using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace MabiLifeAssistant;

internal readonly record struct BackpackOrganizeDialog(WpfPoint Toggle, bool? BoldEnabled, WpfPoint? Organize);

internal static partial class BackpackRecognition
{
    private static string Text(RecognizedLine line) => ScreenTextRecognizer.Normalize(line.Text);
    private static WpfPoint Center(WpfRect bounds) => new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);

    public static bool HasOverweightWarning(IReadOnlyList<RecognizedLine> lines) =>
        lines.Any(line =>
        {
            var text = Text(line);
            return text is "背包已滿" or "背包重量已達上限"
                || (text.Contains("太重了", StringComparison.Ordinal) && text.Contains("整理一下背包", StringComparison.Ordinal));
        });

    public static bool HasLandscapeOverweightBadge(BitmapSource frame)
    {
        var height = frame.PixelHeight;
        if (frame.PixelWidth * 9 != height * 16)
            return false;

        // At 16:9 the backpack has a fixed HUD offset relative to the lower right corner.
        var centerX = frame.PixelWidth - height * 0.276;
        var centerY = height * 0.91;
        var radius = height * 0.05;
        var halfSample = height * 0.006;
        var pixels = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        return IsRed(centerX - radius, centerY) && IsRed(centerX + radius, centerY)
            && IsRed(centerX, centerY - radius) && IsRed(centerX, centerY + radius);

        bool IsRed(double x, double y) =>
            ReadColors(pixels, x - halfSample, y - halfSample, x + halfSample, y + halfSample).WarningRed > 0.45;
    }

    public static BackpackOrganizeDialog? ReadOrganizeDialog(BitmapSource frame, IReadOnlyList<RecognizedLine> lines)
    {
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        // The centered landscape dialog places its heading higher than the portrait layout.
        var panelText = lines.Where(line => line.Bounds.Left >= width * 0.06 && line.Bounds.Right <= width * 0.83
            && Center(line.Bounds).Y >= height * 0.15).ToArray();
        var boldLabels = panelText.Where(line => Text(line) == "大膽整理").ToArray();
        if (boldLabels.Length != 1)
            return null;

        var bold = boldLabels[0].Bounds;
        if (!panelText.Any(line => Text(line) == "簡單整理" && Center(line.Bounds).Y < bold.Top)
            || !panelText.Any(line => Text(line) == "詳細整理" && Center(line.Bounds).Y < bold.Top)
            || !panelText.Any(line => Text(line) == "背包重量" && line.Bounds.Top > bold.Bottom))
            return null;

        // Find the switch beside its label, then read both the track and knob.
        var labelHeight = bold.Height;
        var knobY = Center(bold).Y;
        var switchLeft = bold.Left - labelHeight * 1.82;
        var switchRight = bold.Left - labelHeight * 0.10;
        var toggle = new WpfPoint((switchLeft + switchRight) / 2, knobY);
        var available = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var switchColors = ReadColors(available, switchLeft, knobY - labelHeight * 0.28, switchRight, knobY + labelHeight * 0.28);
        var boldEnabled = switchColors.Warm > 0.22 && switchColors.WhiteOnRight > 0.10
            ? true
            : switchColors.Warm < 0.05 && switchColors.WhiteOnLeft > 0.10 && switchColors.WhiteOnRight < 0.08
                ? false : (bool?)null;

        var buttons = panelText.Where(line => line.Bounds.Top > height * 0.70
            && line.Bounds.Top > bold.Bottom
            && OrganizeCount().IsMatch(Text(line)))
            .Where(line =>
            {
                var label = line.Bounds;
                // The active bulk action has a red-orange background.
                return ReadColors(available, label.Left, label.Bottom + label.Height * 0.15,
                    label.Right, label.Bottom + label.Height * 0.55).Warm > 0.60;
            }).ToArray();
        return new BackpackOrganizeDialog(toggle, boldEnabled, buttons.Length == 1 ? Center(buttons[0].Bounds) : null);
    }

    public static bool IsInventory(IReadOnlyList<RecognizedLine> lines) =>
        !lines.Any(line => Text(line) == "詳細整理背包")
        && lines.Count(line => Text(line) is "裝備" or "工具" or "道具" or "時裝") >= 3;

    public static bool HasOverweightLandscapeInventoryBar(IReadOnlyList<RecognizedLine> lines, int width, int height) =>
        lines.Any(line => line.Bounds.Left >= width * 0.73
            && line.Bounds.Top >= height * 0.73 && line.Bounds.Bottom <= height * 0.86
            && ReadWeight(line.Text) is { IsOverweight: true });

    public static bool IsHighGradeReview(IReadOnlyList<RecognizedLine> lines) =>
        lines.Any(line => Text(line) == "整理對象")
        && lines.Any(line => Text(line).Contains("在要整理的道具中有", StringComparison.Ordinal))
        && lines.Any(line => Text(line) is "販售道具" or "分解道具");

    public static WpfPoint? FindHighGradeReviewConfirm(BitmapSource frame, IReadOnlyList<RecognizedLine> lines)
    {
        return IsHighGradeReview(lines) ? FindGreenFooterButton(frame, lines, "整理") : null;
    }

    public static bool IsCleanupReceipt(IReadOnlyList<RecognizedLine> lines) =>
        lines.Any(line => Text(line) is "整理完成" or "背包整理完成");

    public static WpfPoint? FindCleanupReceiptDismiss(BitmapSource frame, IReadOnlyList<RecognizedLine> lines)
    {
        return IsCleanupReceipt(lines) ? FindGreenFooterButton(frame, lines, "確認") : null;
    }

    private static WpfPoint? FindGreenFooterButton(BitmapSource frame, IReadOnlyList<RecognizedLine> lines, string action)
    {
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var buttons = lines.Where(line =>
        {
            var label = line.Bounds;
            var point = Center(label);
            var text = Text(line).ToUpperInvariant();
            return point.X >= width * 0.30 && point.X <= width * 0.70
                && label.Top >= height * 0.75 && label.Bottom <= height * 0.99
                && (text == action || text == "SPACE" + action)
                && ReadColors(converted, label.Left, label.Bottom + label.Height * 0.16,
                    label.Right, label.Bottom + label.Height * 0.48).Green > 0.65;
        }).ToArray();
        return buttons.Length == 1 ? Center(buttons[0].Bounds) : null;
    }

    public static WpfPoint? FindInventoryOrganize(IReadOnlyList<RecognizedLine> lines, int height)
    {
        if (!IsInventory(lines))
            return null;

        var weights = lines.Where(line => line.Bounds.Top >= height * 0.65 && ReadWeight(line.Text) is { IsOverweight: true }).ToArray();
        var buttons = lines.Where(line => line.Bounds.Top >= height * 0.65 && Text(line).EndsWith("整理", StringComparison.Ordinal)
            && weights.Any(weight => Math.Abs(Center(weight.Bounds).Y - Center(line.Bounds).Y) < height * 0.025
                && line.Bounds.Left >= weight.Bounds.Left && line.Bounds.Left <= weight.Bounds.Right + height * 0.14))
            .ToArray();
        if (buttons.Length != 1)
            return null;
        var label = buttons[0].Bounds;
        return new WpfPoint(label.Right - Math.Min(label.Width / 2, label.Height), Center(label).Y);
    }

    public static bool ConfirmsCleanup(IReadOnlyList<RecognizedLine> lines) =>
        lines.Any(line => Text(line) is "已整理背包" or "已完成整理")
        || (IsInventory(lines) && !lines.Any(line => Text(line) == "大膽整理")
            && lines.Any(line => ReadWeight(line.Text) is { IsOverweight: false })
            && !lines.Any(line => ReadWeight(line.Text) is { IsOverweight: true }));

    private static (bool IsOverweight, decimal Capacity)? ReadWeight(string text)
    {
        var match = WeightPair().Match(text.Replace(",", "").Replace("，", ""));
        if (!match.Success || !decimal.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var weight)
            || !decimal.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out var capacity)
            || capacity < 100)
            return null;
        return (weight >= capacity, capacity);
    }

    private static (double Warm, double WhiteOnLeft, double WhiteOnRight, double Green, double WarningRed) ReadColors(
        BitmapSource bitmap, double left, double top, double right, double bottom)
    {
        var x = Math.Clamp((int)Math.Floor(left), 0, bitmap.PixelWidth - 1);
        var y = Math.Clamp((int)Math.Floor(top), 0, bitmap.PixelHeight - 1);
        var width = Math.Clamp((int)Math.Ceiling(right) - x, 1, bitmap.PixelWidth - x);
        var height = Math.Clamp((int)Math.Ceiling(bottom) - y, 1, bitmap.PixelHeight - y);
        var stride = width * 4;
        var pixels = new byte[stride * height];
        bitmap.CopyPixels(new System.Windows.Int32Rect(x, y, width, height), pixels, stride, 0);
        var warm = 0;
        var whiteLeft = 0;
        var whiteRight = 0;
        var greenAction = 0;
        var warningRed = 0;
        for (var index = 0; index < pixels.Length; index += 4)
        {
            int blue = pixels[index], green = pixels[index + 1], red = pixels[index + 2];
            if (red >= 150 && red - green >= 40 && red - blue >= 28)
                warm++;
            if (green >= 115 && green - red >= 45 && green - blue >= 22)
                greenAction++;
            if (red >= 190 && green is >= 35 and <= 100 && blue is >= 15 and <= 70 && red - green >= 115)
                warningRed++;
            if (red >= 210 && green >= 210 && blue >= 210)
            {
                if (index % stride < stride / 2)
                    whiteLeft++;
                else
                    whiteRight++;
            }
        }

        var area = (double)width * height;
        return (warm / area, whiteLeft / area, whiteRight / area, greenAction / area, warningRed / area);
    }

    [GeneratedRegex(@"^整理[1-9][0-9]*個$")]
    private static partial Regex OrganizeCount();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*[/／]\s*(\d+(?:\.\d+)?)")]
    private static partial Regex WeightPair();
}
