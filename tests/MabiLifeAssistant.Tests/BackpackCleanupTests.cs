using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace MabiLifeAssistant.Tests;

public sealed class BackpackCleanupTests
{
    private static readonly RecognizedLine[] OrganizeLines =
    [
        new("簡單整理", new WpfRect(498, 313, 67, 18)),
        new("詳細整理", new WpfRect(725, 313, 64, 18)),
        new("大膽整理", new WpfRect(525, 346, 55, 18)),
        new("背包重量", new WpfRect(510, 568, 73, 20)),
        new("整理6,546個", new WpfRect(650, 647, 97, 20))
    ];

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task Verifies_bold_mode_before_sending_one_cleanup_and_returns_after_confirmed_result(
        bool initiallyBold, bool showsHighGradeReview, bool startsOverweight)
    {
        var gameplay = startsOverweight ? DrawBadge(Color.FromRgb(234, 64, 39)) : CreateDialog(false, false);
        var preview = CreateDialog(false, true);
        var boldPreview = CreateDialog(true, true);
        var result = CreateDialog(false, false);
        var review = CreateGreenFooter();
        var receipt = CreateGreenFooter();
        var game = new BackpackWindow(initiallyBold ? boldPreview : preview, boldPreview, result,
            showsHighGradeReview ? review : null, receipt);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(12));

        var completed = await BackpackCleanup.TryRunAsync(gameplay, new IntPtr(1), game,
            (frame, _) =>
            {
                if (frame is CroppedBitmap)
                    return Task.FromResult<IReadOnlyList<RecognizedLine>>(
                        [new("太重了，力氣都快沒了。得整理一下背包了。", new WpfRect(300, 97, 290, 20))]);
                if (ReferenceEquals(frame, review))
                    return Task.FromResult<IReadOnlyList<RecognizedLine>>(
                        [new("整理對象", new WpfRect(590, 158, 100, 25)),
                         new("在要整理的道具中有", new WpfRect(550, 212, 180, 20)),
                         new("販售道具", new WpfRect(590, 268, 100, 22)),
                         new("整理", new WpfRect(612, 665, 56, 18))]);
                if (ReferenceEquals(frame, receipt))
                    return Task.FromResult<IReadOnlyList<RecognizedLine>>(
                        [new("整理完成", new WpfRect(590, 158, 100, 25)), new("確認", new WpfRect(612, 665, 56, 18))]);
                IReadOnlyList<RecognizedLine> lines = ReferenceEquals(frame, result)
                        ? [new("裝備", new WpfRect(915, 670, 28, 15)), new("工具", new WpfRect(960, 670, 28, 15)),
                           new("道具", new WpfRect(1005, 670, 28, 15)), new("639.16 / 1,010", new WpfRect(955, 613, 110, 18))]
                        : startsOverweight ? [.. OrganizeLines, new("1,010.35/1,010", new WpfRect(978, 561, 158, 26))]
                        : OrganizeLines;
                return Task.FromResult(lines);
            }, () => false, () => { }, cancellation.Token);

        Assert.True(completed);
        Assert.Equal(1, game.OpenCount);
        Assert.Equal(1, game.OrganizeCount);
        Assert.Equal(initiallyBold ? 0 : 1, game.ToggleCount);
        Assert.Equal(showsHighGradeReview ? 1 : 0, game.ReviewCount);
        Assert.Equal(showsHighGradeReview ? 1 : 0, game.ReceiptCount);
        Assert.Equal(1, game.CloseCount);
    }

    [Fact]
    public void Landscape_overweight_badge_requires_a_red_ring()
    {
        Assert.True(BackpackRecognition.HasLandscapeOverweightBadge(DrawBadge(Color.FromRgb(234, 64, 39))));
        Assert.False(BackpackRecognition.HasLandscapeOverweightBadge(DrawBadge(Color.FromRgb(236, 186, 82))));
    }

    private static BitmapSource DrawBadge(Color color) => BitmapTestFactory.Create(1280, 720, (x, y) =>
    {
        var squaredRadius = (x - 1081) * (x - 1081) + (y - 655) * (y - 655);
        return squaredRadius is >= 31 * 31 and <= 39 * 39 ? color : Colors.DarkGreen;
    });

    [Fact]
    public void Finds_bulk_action_in_the_720p_organize_dialog()
    {
        var frame = BitmapTestFactory.Create(1280, 720, (x, y) =>
        {
            if (x is >= 418 and <= 462 && y is >= 193 and <= 217)
                return x >= 441 ? Colors.White : Color.FromRgb(255, 104, 42);
            if (x is >= 595 and <= 865 && y is >= 591 and <= 656)
                return Color.FromRgb(247, 64, 75);
            return Color.FromRgb(34, 38, 48);
        });
        RecognizedLine[] lines =
        [
            new("簡單整理", new WpfRect(414, 143, 94, 28)),
            new("詳細整理", new WpfRect(763, 143, 83, 28)),
            new("大膽整理", new WpfRect(463, 189, 80, 28)),
            new("簡單整理", new WpfRect(492, 277, 68, 21)),
            new("背包重量", new WpfRect(455, 497, 73, 24)),
            new("整理", new WpfRect(1155, 562, 38, 23)),
            new("整理3707個", new WpfRect(663, 605, 130, 31))
        ];

        var dialog = BackpackRecognition.ReadOrganizeDialog(frame, lines);

        Assert.True(dialog?.BoldEnabled);
        Assert.Equal(new WpfPoint(728, 620.5), dialog?.Organize);
    }

    [Fact]
    public void Unverified_or_empty_actions_are_rejected()
    {
        var preview = CreateDialog(true, true);
        Assert.Null(BackpackRecognition.ReadOrganizeDialog(preview, OrganizeLines.Where(line => line.Text != "簡單整理").ToArray()));
        var empty = OrganizeLines.Select(line => line.Text == "整理6,546個" ? line with { Text = "整理0個" } : line).ToArray();
        Assert.Null(BackpackRecognition.ReadOrganizeDialog(preview, empty)?.Organize);
        Assert.Null(BackpackRecognition.ReadOrganizeDialog(CreateDialog(true, false), OrganizeLines)?.Organize);
    }

    private static BitmapSource CreateDialog(bool boldOn, bool activeAction) =>
        BitmapTestFactory.Create(1280, 720, (x, y) =>
        {
            if (x is >= 492 and <= 523 && y is >= 348 and <= 361)
            {
                if (boldOn ? x >= 511 : x <= 503)
                    return Colors.White;
                return boldOn ? Color.FromRgb(255, 101, 42) : Color.FromRgb(74, 76, 82);
            }
            return activeAction && x is >= 608 and <= 790 && y is >= 630 and <= 687
                ? Color.FromRgb(247, 64, 75) : Color.FromRgb(34, 38, 48);
        });

    private static BitmapSource CreateGreenFooter() => BitmapTestFactory.Create(1280, 720, (x, y) =>
        x is >= 500 and <= 780 && y is >= 640 and <= 702 ? Color.FromRgb(11, 175, 113) : Color.FromRgb(34, 38, 48));

    private sealed class BackpackWindow(BitmapSource initial, BitmapSource bold, BitmapSource result,
        BitmapSource? review, BitmapSource receipt) : IGameWindowService
    {
        private BitmapSource _current = initial;
        public int OpenCount { get; private set; }
        public int OrganizeCount { get; private set; }
        public int ToggleCount { get; private set; }
        public int CloseCount { get; private set; }
        public int ReviewCount { get; private set; }
        public int ReceiptCount { get; private set; }
        public bool IsUsable(IntPtr handle) => true;
        public bool Focus(IntPtr handle) => true;
        public BitmapSource CaptureClient(IntPtr handle) => _current;
        public void PressInventory(IntPtr handle) => OpenCount++;
        public void PressEscape(IntPtr handle) => CloseCount++;
        public void Click(IntPtr handle, WpfPoint point)
        {
            if (ReferenceEquals(_current, review))
            {
                ReviewCount++;
                _current = receipt;
                return;
            }
            if (ReferenceEquals(_current, receipt))
            {
                ReceiptCount++;
                _current = result;
                return;
            }
            if (point.X < 600)
            {
                ToggleCount++;
                _current = bold;
                return;
            }
            Assert.Same(bold, _current);
            OrganizeCount++;
            _current = review ?? result;
        }
        public Task DragAsync(IntPtr handle, WpfPoint from, WpfPoint to, Func<bool> shouldStop, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public IReadOnlyList<WpfPoint?> FindProceedButtons(BitmapSource source, IReadOnlyList<RecognizedLine> lines) =>
            throw new NotSupportedException();
        public WpfPoint? FindConfirmationButton(BitmapSource source, IReadOnlyList<RecognizedLine>? lines = null) =>
            throw new NotSupportedException();
    }
}
