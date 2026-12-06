namespace MabiLifeAssistant;

internal sealed class WindowChoice
{
    public IntPtr Handle { get; init; }
    public uint ProcessId { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
}

internal static class WindowSelectionPolicy
{
    public static WindowChoice? Select(IReadOnlyList<WindowChoice> windows, IntPtr previousHandle)
    {
        var previous = windows.FirstOrDefault(window => window.Handle == previousHandle && previousHandle != IntPtr.Zero);
        if (previous is not null)
            return previous;

        var candidates = windows.Where(IsGameWindow).Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    public static bool IsGameWindow(WindowChoice window)
    {
        var process = Normalize(window.ProcessName);
        if (process is "mabimobile" or "mabinogimobile" or "mabinogimobilewin64shipping" or "mabinogimobilewingdkshipping")
            return true;

        // Exact titles support localized clients without matching guides, browser tabs,
        // launchers, or other copies of this assistant that mention the game's name.
        if (process is "mabilifeassistant" or "chrome" or "msedge" or "firefox" or "brave" or "opera" or "codex")
            return false;

        return Normalize(window.Title) is "瑪奇mobile" or "mabinogimobile" or "마비노기모바일";
    }

    private static string Normalize(string value) =>
        string.Concat(value.Where(char.IsLetterOrDigit)).ToLowerInvariant();
}
