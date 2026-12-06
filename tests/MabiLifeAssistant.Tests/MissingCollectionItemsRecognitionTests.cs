using System.Windows.Media;
using WpfRect = System.Windows.Rect;

namespace MabiLifeAssistant.Tests;

public sealed class MissingCollectionItemsRecognitionTests
{
    [Theory]
    [InlineData(1264, 712, "沒有任務所需的道具。", "取消")]
    [InlineData(1280, 720, "沒有任務所需的道具。", "取消")]
    [InlineData(1920, 1080, "缺少任務所需的道具", "ESC 取消")]
    [InlineData(2560, 1440, "沒有任務所需的道具。", "ESC 取消")]
    public async Task Verifies_the_dialog_and_cancel_button_at_each_resolution(
        int width, int height, string title, string cancel)
    {
        var dialog = await ReadAsync(
            width, height,
            new(title, new WpfRect(width * 0.16, height * 0.10, width * 0.14, height * 0.04)),
            new(cancel, new WpfRect(width * 0.21, height * 0.48, width * 0.04, height * 0.04)));

        Assert.True(Assert.IsType<MissingCollectionItemsDialog>(dialog).HasCancelButton);
    }

    [Fact]
    public async Task Ignores_unrelated_cancel_dialogs_and_rejects_unverified_coordinates()
    {
        var cancel = new RecognizedLine("取消", new WpfRect(263, 343, 55, 31));
        var title = new RecognizedLine("沒有任務所需的道具。", new WpfRect(184, 74, 204, 27));

        Assert.Null(await ReadAsync(1280, 720, cancel));
        Assert.Null(await ReadAsync(1280, 720, title with { Bounds = new WpfRect(10, 74, 204, 27) }, cancel));
        Assert.False(Assert.IsType<MissingCollectionItemsDialog>(await ReadAsync(1280, 720, title)).HasCancelButton);
        Assert.False(Assert.IsType<MissingCollectionItemsDialog>(await ReadAsync(1280, 720, title, cancel, cancel)).HasCancelButton);
        Assert.False(Assert.IsType<MissingCollectionItemsDialog>(
            await ReadAsync(1280, 720, title, cancel with { Bounds = new WpfRect(263, 180, 55, 31) })).HasCancelButton);
    }

    private static Task<MissingCollectionItemsDialog?> ReadAsync(int width, int height, params RecognizedLine[] lines)
    {
        var frame = BitmapTestFactory.Create(width, height, (_, _) => Colors.Black);
        return MissingCollectionItemsRecognition.ReadAsync(frame,
            (_, _) => Task.FromResult<IReadOnlyList<RecognizedLine>>(lines), CancellationToken.None);
    }
}
