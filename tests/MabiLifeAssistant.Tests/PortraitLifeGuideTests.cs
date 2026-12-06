using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace MabiLifeAssistant.Tests;

public sealed class PortraitLifeGuideTests
{
    private const int Width = 762;
    private const int Height = 1170;
    private static readonly Color Green = Color.FromRgb(14, 176, 117);
    private static readonly RecognizedLine Heading = new("生活力指南", new WpfRect(78, 48, 164, 34));

    [Fact]
    public void Matches_visible_names_to_their_own_buttons_and_excludes_the_footer()
    {
        var visibleButton = new WpfRect(580, 915, 86, 50);
        var obscuredButton = new WpfRect(580, 1037, 86, 50);
        var source = CreateFrame(visibleButton, obscuredButton);
        RecognizedLine[] lines =
        [
            Heading,
            new("採集藥草", new WpfRect(198, 907, 82, 21)),
            new("進行", new WpfRect(600, 925, 45, 27)),
            new("剪羊毛", new WpfRect(199, 1026, 71, 24)),
            new("進行", new WpfRect(601, 1047, 44, 27))
        ];

        var buttons = GameWindowService.FindProceedButtons(source, lines);
        Assert.Equal(new WpfPoint(623, 940), buttons[6]);
        Assert.Null(buttons[3]);
        Assert.Single(buttons.OfType<WpfPoint>());
        Assert.Empty(GameWindowService.FindProceedButtons(source, lines.Where(line => line != Heading).ToArray())
            .OfType<WpfPoint>());
    }

    [Fact]
    public void Recognizes_the_bottom_character_stat_only_when_its_value_matches_the_row()
    {
        var stat = new RecognizedLine("生活力", new WpfRect(139, 909, 67, 29));
        var value = new RecognizedLine("14,498", new WpfRect(215, 897, 137, 53));

        Assert.Equal(stat, RecognitionRules.FindLifePowerCardLine([stat, value], Width, Height));
        Assert.Null(RecognitionRules.FindLifePowerCardLine([stat], Width, Height));
        Assert.Null(RecognitionRules.FindLifePowerCardLine(
            [stat, value with { Bounds = new WpfRect(215, 790, 137, 53) }], Width, Height));
    }

    [Fact]
    public void Confirmation_requires_a_green_action_and_the_collection_prompt()
    {
        var frame = CreateFrame(new WpfRect(386, 1024, 249, 72));
        var confirm = new RecognizedLine("進行", new WpfRect(480, 1048, 53, 26));
        var cancel = new RecognizedLine("ESC 取消", new WpfRect(180, 1048, 98, 26));
        var prompt = new RecognizedLine("採集推薦採集物10次。", new WpfRect(263, 935, 235, 29));

        Assert.Equal(new WpfPoint(510.5, 1060), GameWindowService.FindConfirmationButton(frame, [confirm, cancel, prompt]));
        Assert.Null(GameWindowService.FindConfirmationButton(frame, [confirm, prompt]));
        Assert.Null(GameWindowService.FindConfirmationButton(frame, [confirm, cancel]));
        Assert.Null(GameWindowService.FindConfirmationButton(frame, [cancel, prompt]));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public async Task Drags_the_verified_guide_then_clicks_only_the_revealed_skill(bool targetAbove, int dragCount)
    {
        var visibleButton = new WpfRect(580, 779, 86, 50);
        var hiddenButton = new WpfRect(580, 1037, 86, 50);
        var initial = CreateFrame(hiddenButton);
        var revealed = CreateFrame(visibleButton);
        var expected = new WpfPoint(623, 804);
        RecognizedLine[] initialLines =
        [
            Heading,
            new("昆蟲採集", new WpfRect(197, 1025, 72, 22)),
            new("進行", new WpfRect(599, 1047, 48, 27))
        ];
        RecognizedLine[] revealedLines =
        [
            new("昆蟲採集", new WpfRect(197, 770, 72, 22)),
            new("進行", new WpfRect(599, 790, 48, 27)),
            new("內容", new WpfRect(139, 1128, 47, 24)),
            new("等級", new WpfRect(246, 1128, 47, 24)),
            new("生活力", new WpfRect(456, 1128, 68, 24))
        ];

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var window = new GuideWindow(initial, revealed, targetAbove, cancellation.Cancel);
        var orchestrator = new AutomationOrchestrator(
            new WindowChoice { Handle = new IntPtr(1) }, 7,
            () => Environment.TickCount64 - 10_000,
            (_, _, _) => Task.FromResult<IReadOnlyList<RecognizedLine>?>(initialLines),
            _ => false, _ => { }, (_, _, _) => { }, ex => throw ex,
            (frame, _) => Task.FromResult<IReadOnlyList<RecognizedLine>>(ReferenceEquals(frame, initial)
                ? initialLines : ReferenceEquals(frame, revealed) ? revealedLines : []),
            window);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => orchestrator.RunAsync(cancellation.Token));
        Assert.Equal(expected, Assert.Single(window.Clicks));
        Assert.Equal(dragCount, window.Drags.Count);
        Assert.All(window.Drags, drag =>
            Assert.Equal(Height * 0.15, Math.Abs(drag.To.Y - drag.From.Y), precision: 6));
        Assert.True(window.Drags[0].From.Y > window.Drags[0].To.Y);
        Assert.Equal(targetAbove, window.Drags[^1].From.Y < window.Drags[^1].To.Y);
    }

    private static BitmapSource CreateFrame(params WpfRect[] buttons) =>
        BitmapTestFactory.Create(Width, Height, (x, y) => buttons.Any(button =>
            x >= button.Left && x < button.Right && y >= button.Top && y < button.Bottom)
            ? Green : Colors.Black);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Preserves_the_missing_items_prompt_when_auto_continue_is_off(bool afterConfirmation)
    {
        var guide = CreateFrame(new WpfRect(580, 779, 86, 50));
        var missingItems = CreateFrame();
        RecognizedLine[] guideLines =
        [
            Heading,
            new("昆蟲採集", new WpfRect(197, 770, 72, 22)),
            new("進行", new WpfRect(599, 790, 48, 27))
        ];
        RecognizedLine[] modalLines =
        [
            new("沒有任務所需的道具。", new WpfRect(187, 480, 230, 30)),
            new("取消", new WpfRect(279, 730, 50, 25))
        ];

        var window = new MissingItemsWindow(guide, missingItems, afterConfirmation);
        var orchestrator = new AutomationOrchestrator(
            new WindowChoice { Handle = new IntPtr(1) }, 7,
            () => Environment.TickCount64 - 10_000,
            (_, _, _) => Task.FromResult<IReadOnlyList<RecognizedLine>?>(guideLines),
            _ => false, _ => { }, (_, _, _) => { }, ex => throw ex,
            (frame, _) => Task.FromResult<IReadOnlyList<RecognizedLine>>(ReferenceEquals(frame, guide)
                ? guideLines : frame is CroppedBitmap crop && ReferenceEquals(crop.Source, missingItems) ? modalLines : []),
            window,
            onSkillChanged: _ => throw new InvalidOperationException("The skill must not change."),
            shouldContinueAfterMissingItems: () => false);

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var reason = await orchestrator.RunAsync(cancellation.Token);
        Assert.Contains("昆蟲採集", reason);
        Assert.Contains("自動延續工作已關閉", reason);
        Assert.Equal(afterConfirmation ? 2 : 1, window.ClickCount);
    }

    private sealed class MissingItemsWindow(BitmapSource guide, BitmapSource modal, bool afterConfirmation) : IGameWindowService
    {
        public int ClickCount { get; private set; }
        public bool IsUsable(IntPtr handle) => true;
        public bool Focus(IntPtr handle) => true;
        public BitmapSource CaptureClient(IntPtr handle) => ClickCount > (afterConfirmation ? 1 : 0) ? modal : guide;
        public void Click(IntPtr handle, WpfPoint point) => ClickCount++;
        public void PressEscape(IntPtr handle) => throw new InvalidOperationException("The prompt must stay open.");
        public void PressInventory(IntPtr handle) => throw new InvalidOperationException("Unexpected inventory input.");
        public Task DragAsync(IntPtr handle, WpfPoint from, WpfPoint to, Func<bool> shouldStop, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The selected skill is already visible.");
        public IReadOnlyList<WpfPoint?> FindProceedButtons(BitmapSource source, IReadOnlyList<RecognizedLine> lines) =>
            GameWindowService.FindProceedButtons(source, lines);
        public WpfPoint? FindConfirmationButton(BitmapSource source, IReadOnlyList<RecognizedLine>? lines = null) =>
            ReferenceEquals(source, guide) && afterConfirmation ? new WpfPoint(530, 890)
                : throw new InvalidOperationException("The missing-items prompt must be handled before confirmation.");
    }

    private sealed class GuideWindow(BitmapSource initial, BitmapSource revealed, bool targetAbove, Action onClick)
        : IGameWindowService
    {
        private bool _targetVisible;
        public List<(WpfPoint From, WpfPoint To)> Drags { get; } = [];
        public List<WpfPoint> Clicks { get; } = [];
        public bool IsUsable(IntPtr handle) => true;
        public bool Focus(IntPtr handle) => true;
        public BitmapSource CaptureClient(IntPtr handle) => _targetVisible ? revealed : initial;
        public void PressEscape(IntPtr handle) => throw new InvalidOperationException("Unexpected dialog dismissal.");
        public void PressInventory(IntPtr handle) => throw new InvalidOperationException("Unexpected inventory input.");

        public Task DragAsync(IntPtr handle, WpfPoint from, WpfPoint to, Func<bool> shouldStop, CancellationToken cancellationToken)
        {
            Assert.False(shouldStop());
            Assert.Equal(from.X, to.X);
            Drags.Add((from, to));
            _targetVisible = targetAbove == (from.Y < to.Y);
            return Task.CompletedTask;
        }

        public void Click(IntPtr handle, WpfPoint point)
        {
            Assert.True(_targetVisible);
            Clicks.Add(point);
            onClick();
        }

        public IReadOnlyList<WpfPoint?> FindProceedButtons(BitmapSource source, IReadOnlyList<RecognizedLine> lines) =>
            GameWindowService.FindProceedButtons(source, lines);
        public WpfPoint? FindConfirmationButton(BitmapSource source, IReadOnlyList<RecognizedLine>? lines = null) =>
            throw new InvalidOperationException("The verification ends after the skill is clicked.");
    }
}
