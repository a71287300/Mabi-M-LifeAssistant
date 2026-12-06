using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace MabiLifeAssistant;

internal static class PortraitLifeGuide
{
    private const double HeadingBottom = 0.13;
    private const double ListTop = 0.44;
    private const double ButtonTop = 0.46;
    private const double ListBottom = 0.90;

    public static bool IsVisible(IReadOnlyList<RecognizedLine> lines, int width, int height)
    {
        if (lines.Any(line => line.Bounds.Top >= 0 && line.Bounds.Bottom <= height * HeadingBottom
            && line.Bounds.Left <= width * 0.30
            && ScreenTextRecognizer.Normalize(line.Text) == "生活力指南"))
            return true;

        // The title may move out of view on a scrolled layout. Verify that the
        // guide's navigation and a visible list control are both in place.
        var footer = lines.Where(line => line.Bounds.Top >= height * 0.91)
            .Select(line => ScreenTextRecognizer.Normalize(line.Text)).ToArray();
        return footer.Contains("生活力")
            && footer.Count(text => text is "內容" or "等級" or "戰鬥力" or "魅力") >= 2
            && ReadProceedLabels(lines, width, height).Any();
    }

    public static IReadOnlyList<WpfRect?> FindButtons(IReadOnlyList<RecognizedLine>? lines,
        IEnumerable<WpfRect> greenButtons, int width, int height)
    {
        var result = new WpfRect?[SkillCatalog.Names.Length];
        if (lines is null || !IsVisible(lines, width, height))
            return result;

        var proceedLabels = ReadProceedLabels(lines, width, height).ToArray();
        var buttons = greenButtons.Where(button => button.Top >= height * ButtonTop
            && button.Bottom <= height * ListBottom
            && button.Left >= width * 0.66 && button.Right <= width * 0.94
            && proceedLabels.Any(label => button.Contains(new WpfPoint(CenterX(label.Bounds), CenterY(label.Bounds)))))
            .ToArray();

        for (var index = 0; index < result.Length; index++)
        {
            var skill = SkillCatalog.Names[index];
            var labels = lines.Where(line => IsRowLabel(line.Bounds, width, height)
                && ScreenTextRecognizer.Normalize(line.Text) == skill).ToArray();
            var matches = buttons.Where(button => labels.Any(label =>
                Math.Abs(CenterY(label.Bounds) - CenterY(button)) <= button.Height * 0.74)).ToArray();
            if (matches.Length == 1)
                result[index] = matches[0];
        }

        foreach (var duplicate in result.OfType<WpfRect>().GroupBy(rect => rect).Where(group => group.Count() > 1))
            for (var index = 0; index < result.Length; index++)
                if (result[index] == duplicate.Key)
                    result[index] = null;

        return result;
    }

    public static IReadOnlyList<(string Text, double Y)> ReadListPositions(
        IReadOnlyList<RecognizedLine> lines, int width, int height) =>
        lines.Where(line => IsRowLabel(line.Bounds, width, height))
            .Select(line => (ScreenTextRecognizer.Normalize(line.Text), CenterY(line.Bounds)))
            .Where(row => row.Item1.Length > 0)
            .OrderBy(row => row.Item2).ToArray();

    public static bool ListHasMoved(IReadOnlyList<(string Text, double Y)> previous,
        IReadOnlyList<(string Text, double Y)> current, int height) =>
        previous.Count == 0 || current.Count == 0 || previous.Count != current.Count
        || previous.Zip(current).Any(pair => pair.First.Text != pair.Second.Text
            || Math.Abs(pair.First.Y - pair.Second.Y) > height * 0.009);

    public static string? ReadResource(IReadOnlyList<RecognizedLine> lines, WpfPoint button, int width, int height)
    {
        var resources = lines.Where(line => line.Bounds.Left >= width * 0.53
                && line.Bounds.Right < button.X - width * 0.035
                && Math.Abs(CenterY(line.Bounds) - button.Y) <= height * 0.020)
            .Select(line => ScreenTextRecognizer.Normalize(line.Text))
            .Where(text => text.StartsWith("採集", StringComparison.Ordinal) && text.Length > 3)
            .Select(text => text[2..]).Distinct().ToArray();
        return resources.Length == 1 ? resources[0] : null;
    }

    public static bool ConfirmationMatchesResource(IReadOnlyList<RecognizedLine> lines, string resource, int height) =>
        lines.Where(line => line.Bounds.Top >= height * 0.55 && line.Bounds.Bottom <= height * 0.87)
            .Any(line => ScreenTextRecognizer.Normalize(line.Text).Contains(resource, StringComparison.Ordinal));

    public static WpfPoint? FindConfirmationButton(IReadOnlyList<RecognizedLine>? lines,
        IEnumerable<WpfRect> greenButtons, int width, int height)
    {
        if (lines is null)
            return null;

        var modalLines = lines.Where(line => line.Bounds.Left >= width * 0.10
            && line.Bounds.Right <= width * 0.90 && line.Bounds.Top >= height * 0.30)
            .Select(line => (Bounds: line.Bounds, Text: ScreenTextRecognizer.Normalize(line.Text).ToUpperInvariant())).ToArray();
        var labels = modalLines.Where(line => line.Text is "確認" or "確定" or "開始" or "開始採集" or "進行"
            or "前往" or "SPACE確認" or "SPACE確定" or "SPACE開始" or "SPACE進行" or "SPACE前往").ToArray();
        var buttons = greenButtons.Where(button => button.Width >= width * 0.13
            && button.Top >= height * 0.48 && button.Bottom <= height * 0.98
            && CenterX(button) >= width * 0.36 && CenterX(button) <= width * 0.82
            && labels.Any(label => button.Contains(new WpfPoint(CenterX(label.Bounds), CenterY(label.Bounds))))
            && modalLines.Any(line => CenterY(line.Bounds) < button.Top
                && (line.Text.Contains("次數", StringComparison.Ordinal)
                    || line.Text.Contains("10次", StringComparison.Ordinal)
                    || line.Text.Contains("十次", StringComparison.Ordinal)
                    || line.Text.Contains("要進行", StringComparison.Ordinal)
                    || line.Text.Contains("要開始", StringComparison.Ordinal)
                    || line.Text.Contains("前往採集", StringComparison.Ordinal)
                    || line.Text.Contains("自動採集", StringComparison.Ordinal)))
            && modalLines.Any(line => line.Text is "取消" or "ESC取消"
                && Math.Abs(CenterY(line.Bounds) - CenterY(button)) <= height * 0.15))
            .ToArray();
        return buttons.Length == 1 ? new WpfPoint(CenterX(buttons[0]), CenterY(buttons[0])) : null;
    }

    private static IEnumerable<RecognizedLine> ReadProceedLabels(IReadOnlyList<RecognizedLine> lines,
        int width, int height) => lines.Where(line => CenterX(line.Bounds) >= width * 0.66
            && CenterX(line.Bounds) <= width * 0.94 && line.Bounds.Top >= height * ListTop
            && line.Bounds.Bottom <= height * ListBottom && ScreenTextRecognizer.Normalize(line.Text) == "進行");

    private static bool IsRowLabel(WpfRect bounds, int width, int height) =>
        bounds.Height > 0 && bounds.Width > 0 && bounds.Left >= width * 0.17 && bounds.Right <= width * 0.54
        && bounds.Top >= height * ListTop && bounds.Bottom <= height * ListBottom;

    private static double CenterX(WpfRect bounds) => bounds.Left + bounds.Width / 2;
    private static double CenterY(WpfRect bounds) => bounds.Top + bounds.Height / 2;
}
