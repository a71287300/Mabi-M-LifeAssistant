namespace MabiLifeAssistant.Tests;

public sealed class WindowSelectionPolicyTests
{
    [Theory]
    [InlineData("MabinogiMobile", "角色視窗")]
    [InlineData("MabinogiMobile-Win64-Shipping", "角色視窗")]
    [InlineData("MabiMobile", "角色視窗")]
    [InlineData("Client", "瑪奇 Mobile")]
    [InlineData("Client", "MABINOGI MOBILE")]
    [InlineData("Client", "마비노기 모바일")]
    public void Automatically_selects_the_only_game_among_unrelated_windows(string process, string title)
    {
        var game = Window(1, process, title);
        WindowChoice[] windows = [Window(2, "notepad", "筆記"), game, Window(3, "chrome", "瑪奇 Mobile 攻略 - Google Chrome")];

        Assert.Same(game, WindowSelectionPolicy.Select(windows, IntPtr.Zero));
    }

    [Theory]
    [InlineData("MabiLifeAssistant", "MABI HUB · 瑪奇工具入口")]
    [InlineData("MabiLifeAssistant", "瑪奇 Mobile")]
    [InlineData("chrome", "瑪奇 Mobile")]
    [InlineData("msedge", "Mabinogi Mobile")]
    [InlineData("MabinogiMobileLauncher", "NexonLauncher")]
    [InlineData("notepad", "Mabinogi Mobile 攻略")]
    [InlineData("Mabinogi", "Mabinogi")]
    public void Does_not_automatically_select_browsers_assistants_launchers_or_desktop_game(string process, string title)
    {
        Assert.Null(WindowSelectionPolicy.Select([Window(1, process, title)], IntPtr.Zero));
    }

    [Fact]
    public void Multiple_game_windows_require_manual_selection()
    {
        WindowChoice[] windows = [Window(1, "MabinogiMobile", "角色 A"), Window(2, "MabinogiMobile", "角色 B")];
        Assert.Null(WindowSelectionPolicy.Select(windows, IntPtr.Zero));
        Assert.Same(windows[1], WindowSelectionPolicy.Select(windows, windows[1].Handle));
    }

    [Fact]
    public void Preserves_manual_selection_while_it_exists()
    {
        var manual = Window(1, "OtherClient", "手動指定視窗");
        var game = Window(2, "MabinogiMobile", "角色視窗");

        Assert.Same(manual, WindowSelectionPolicy.Select([game, manual], manual.Handle));
    }

    [Fact]
    public void Automatically_reconnects_when_the_previous_window_is_gone()
    {
        var reopened = Window(2, "MabinogiMobile", "角色視窗");

        Assert.Same(reopened, WindowSelectionPolicy.Select([reopened], new IntPtr(1)));
        Assert.Null(WindowSelectionPolicy.Select([], new IntPtr(1)));
    }

    private static WindowChoice Window(int handle, string process, string title) => new()
    {
        Handle = new IntPtr(handle),
        ProcessName = process,
        Title = title,
        DisplayName = $"{title} · {process}"
    };
}
