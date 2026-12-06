using System.Windows.Media;

namespace MabiLifeAssistant.Tests;

public sealed class GameWindowRecognitionTests
{
    private static readonly Color Background = Color.FromRgb(18, 24, 30);
    private static readonly Color Green = Color.FromRgb(40, 220, 70);

    [Fact]
    public void Finds_all_eight_green_skill_buttons()
    {
        const int width = 1000;
        const int height = 800;
        var positions = new (int Row, int Column)[]
        {
            (0, 0), (1, 0), (0, 1), (2, 0), (3, 0), (2, 1), (1, 1), (3, 1)
        };
        var source = BitmapTestFactory.Create(width, height, (x, y) =>
        {
            foreach (var (row, column) in positions)
            {
                var centerX = (int)(width * (column == 0 ? 0.497 : 0.798));
                var centerY = (int)(height * (0.335 + row * 0.103));
                if (Math.Abs(x - centerX) <= 20 && Math.Abs(y - centerY) <= 10)
                    return Green;
            }

            return Background;
        });

        var bounds = MabiLifeAssistant.GameWindowService.FindProceedButtonBounds(source);
        var cardBounds = MabiLifeAssistant.GameWindowService.FindSkillCardBounds(source);

        Assert.Equal(8, bounds.Count(point => point.HasValue));
        Assert.Equal(8, cardBounds.Count(card => card.HasValue));
    }

    [Fact]
    public void Finds_all_eight_buttons_when_the_guide_is_centered_in_a_wider_window()
    {
        const int width = 1400;
        const int height = 800;
        const int guideWidth = 1000;
        var guideLeft = (width - guideWidth) / 2;
        var positions = new (int Row, int Column)[]
        {
            (0, 0), (1, 0), (0, 1), (2, 0), (3, 0), (2, 1), (1, 1), (3, 1)
        };
        var source = BitmapTestFactory.Create(width, height, (x, y) =>
        {
            foreach (var (row, column) in positions)
            {
                var centerX = guideLeft + (int)(guideWidth * (column == 0 ? 0.497 : 0.798));
                var centerY = (int)(height * (0.335 + row * 0.103));
                if (Math.Abs(x - centerX) <= 20 && Math.Abs(y - centerY) <= 10)
                    return Green;
            }

            return Background;
        });

        var bounds = MabiLifeAssistant.GameWindowService.FindProceedButtonBounds(source);
        var cardBounds = MabiLifeAssistant.GameWindowService.FindSkillCardBounds(source);

        Assert.Equal(8, bounds.Count(point => point.HasValue));
        Assert.Equal(8, cardBounds.Count(card => card.HasValue));
        Assert.InRange(bounds[2]!.Value.X + bounds[2]!.Value.Width / 2, guideLeft + 797, guideLeft + 799);
        Assert.InRange(bounds[7]!.Value.X + bounds[7]!.Value.Width / 2, guideLeft + 797, guideLeft + 799);
        Assert.True(cardBounds[6]!.Value.Width > cardBounds[0]!.Value.Width);
    }

    [Fact]
    public void Keeps_the_fourth_button_row_near_the_bottom_of_the_720p_guide()
    {
        var rowCenters = new[] { 349, 454, 560, 665 };
        var source = BitmapTestFactory.Create(1280, 720, (x, y) =>
            (Math.Abs(x - 634) < 37 || Math.Abs(x - 1185) < 37)
            && rowCenters.Any(center => Math.Abs(y - center) < 22) ? Green : Background);
        RecognizedLine[] lines =
        [
            new("日常採集", new System.Windows.Rect(263, 318, 64, 18)),
            new("採礦", new System.Windows.Rect(263, 424, 32, 18)),
            new("伐木", new System.Windows.Rect(813, 318, 32, 18)),
            new("剪羊毛", new System.Windows.Rect(263, 530, 48, 18)),
            new("鋤地", new System.Windows.Rect(263, 635, 32, 18)),
            new("收割", new System.Windows.Rect(813, 530, 32, 18)),
            new("採集藥草", new System.Windows.Rect(813, 424, 64, 18)),
            new("昆蟲採集", new System.Windows.Rect(813, 635, 64, 18))
        ];

        var buttons = GameWindowService.FindProceedButtons(source, lines);

        Assert.Equal(8, buttons.Count(point => point.HasValue));
        Assert.InRange(buttons[5]!.Value.Y, 559, 561);
        Assert.InRange(buttons[7]!.Value.Y, 664, 666);
    }

    [Fact]
    public void Rejects_a_guide_frame_without_green_buttons()
    {
        var source = BitmapTestFactory.Create(1000, 800, (_, _) => Background);

        var bounds = MabiLifeAssistant.GameWindowService.FindProceedButtonBounds(source);

        Assert.All(bounds, point => Assert.Null(point));
    }

    [Theory]
    [InlineData(1000, 800, 1000)]
    [InlineData(1400, 800, 1000)]
    [InlineData(1600, 900, 1250)]
    public void Finds_supported_skills_when_fishing_and_crafting_buttons_are_also_visible(int width, int height, int guideWidth)
    {
        var (source, lines) = CreateGuideWithExtraRows(width, height, guideWidth);

        var bounds = MabiLifeAssistant.GameWindowService.FindProceedButtonBounds(source, lines);

        Assert.Equal(8, bounds.Count(button => button.HasValue));
        Assert.Equal(8, MabiLifeAssistant.GameWindowService.FindProceedButtons(source, lines).Count(button => button.HasValue));
        Assert.Equal(8, MabiLifeAssistant.GameWindowService.FindSkillCardBounds(source, lines).Count(card => card.HasValue));
        var expectedX = (width - guideWidth) / 2 + (int)(guideWidth * 0.497);
        var expectedY = (int)(height * (0.335 + 2 * 0.103));
        Assert.InRange(bounds[3]!.Value.X + bounds[3]!.Value.Width / 2, expectedX - 1, expectedX + 1);
        Assert.InRange(bounds[3]!.Value.Y + bounds[3]!.Value.Height / 2, expectedY - 1, expectedY + 1);
    }

    [Fact]
    public void Does_not_guess_the_first_four_rows_when_extra_rows_have_no_text_anchors()
    {
        var (source, _) = CreateGuideWithExtraRows(1000, 800, 1000);

        Assert.All(MabiLifeAssistant.GameWindowService.FindProceedButtonBounds(source), Assert.Null);
    }

    [Fact]
    public void Does_not_reindex_other_skills_when_the_first_row_labels_are_missing()
    {
        var (source, lines) = CreateGuideWithExtraRows(1000, 800, 1000);
        var remainingLines = lines.Where(line => line.Text is not "日常採集" and not "伐木").ToArray();

        var bounds = MabiLifeAssistant.GameWindowService.FindProceedButtonBounds(source, remainingLines);

        Assert.Null(bounds[0]);
        Assert.Null(bounds[2]);
        Assert.Equal(6, bounds.Count(button => button.HasValue));
        Assert.InRange(bounds[3]!.Value.Y + bounds[3]!.Value.Height / 2, 431, 434);
    }

    [Fact]
    public void Rejects_a_skill_label_that_matches_two_different_rows()
    {
        var (source, lines) = CreateGuideWithExtraRows(1000, 800, 1000);
        var duplicate = new MabiLifeAssistant.RecognizedLine("剪羊毛", new System.Windows.Rect(317, 655, 80, 20));

        var bounds = MabiLifeAssistant.GameWindowService.FindProceedButtonBounds(source, lines.Append(duplicate).ToArray());

        Assert.Null(bounds[3]);
        Assert.Equal(7, bounds.Count(button => button.HasValue));
    }

    [Fact]
    public void Rejects_conflicting_names_assigned_to_the_same_button()
    {
        var (source, lines) = CreateGuideWithExtraRows(1000, 800, 1000);
        var conflict = lines.Select(line => line.Text == "鋤地" ? line with { Bounds = lines[3].Bounds } : line).ToArray();

        var bounds = MabiLifeAssistant.GameWindowService.FindProceedButtonBounds(source, conflict);

        Assert.Null(bounds[3]);
        Assert.Null(bounds[4]);
        Assert.Equal(6, bounds.Count(button => button.HasValue));
    }

    private static (System.Windows.Media.Imaging.BitmapSource Source, IReadOnlyList<MabiLifeAssistant.RecognizedLine> Lines)
        CreateGuideWithExtraRows(int width, int height, int guideWidth)
    {
        var guideLeft = (width - guideWidth) / 2;
        var skillPositions = new (int Row, int Column)[]
        {
            (0, 0), (1, 0), (0, 1), (2, 0), (3, 0), (2, 1), (1, 1), (3, 1)
        };
        var halfWidth = (int)(guideWidth * 0.02);
        var halfHeight = (int)(height * 0.013);
        var source = BitmapTestFactory.Create(width, height, (x, y) =>
        {
            for (var row = 0; row < 6; row++)
            for (var column = 0; column < 2; column++)
            {
                var centerX = guideLeft + (int)(guideWidth * (column == 0 ? 0.497 : 0.798));
                var centerY = (int)(height * (0.335 + row * 0.103));
                if (Math.Abs(x - centerX) <= halfWidth && Math.Abs(y - centerY) <= halfHeight)
                    return Green;
            }

            return Background;
        });
        var lines = skillPositions.Select((position, index) => new MabiLifeAssistant.RecognizedLine(
            MabiLifeAssistant.SkillCatalog.Names[index],
            new System.Windows.Rect(
                guideLeft + guideWidth * (position.Column == 0 ? 0.317 : 0.618),
                height * (0.335 + position.Row * 0.103) - halfHeight * 2.5,
                guideWidth * 0.08,
                halfHeight * 2))).ToArray();
        return (source, lines);
    }

    [Fact]
    public void Finds_the_wide_green_confirmation_button()
    {
        var source = BitmapTestFactory.Create(1000, 800, (x, y) =>
            x >= 560 && x <= 690 && y >= 700 && y <= 742 ? Green : Background);

        var point = MabiLifeAssistant.GameWindowService.FindConfirmationButton(source);

        Assert.NotNull(point);
        Assert.InRange(point!.Value.X, 620, 630);
        Assert.InRange(point.Value.Y, 718, 724);
    }
}
