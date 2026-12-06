using WpfRect = System.Windows.Rect;

namespace MabiLifeAssistant.Tests;

public sealed class NpcDialogueRecognitionTests
{
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    public void Finds_skip_only_at_the_verified_dialogue_header(int width, int height)
    {
        var lines = new RecognizedLine[]
        {
            new("對話紀錄", new WpfRect(width * 0.04, height * 0.04, width * 0.06, height * 0.025)),
            new("跳過 對話", new WpfRect(width * 0.90, height * 0.04, width * 0.06, height * 0.025))
        };

        var point = NpcDialogueRecognition.FindSkipButton(lines, width, height);

        Assert.NotNull(point);
        Assert.Equal(width * 0.93, point.Value.X, precision: 6);
        Assert.Equal(height * 0.0525, point.Value.Y, precision: 6);
        Assert.Null(NpcDialogueRecognition.FindSkipButton([lines[1]], width, height));
        Assert.Null(NpcDialogueRecognition.FindSkipButton([lines[0], lines[1], lines[1]], width, height));
    }

    [Fact]
    public void Rejects_dialogue_words_in_other_parts_of_the_screen()
    {
        RecognizedLine[] lines =
        [
            new("對話紀錄", new WpfRect(48, 32, 80, 20)),
            new("跳過對話", new WpfRect(1160, 500, 80, 20))
        ];

        Assert.Null(NpcDialogueRecognition.FindSkipButton(lines, 1280, 720));
    }
}
