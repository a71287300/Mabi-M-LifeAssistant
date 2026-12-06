using System.Windows;
using System.Windows.Media.Imaging;
using WpfPoint = System.Windows.Point;

namespace MabiLifeAssistant;

/// <summary>
/// Boundary for desktop window capture and input. The automation workflow uses
/// this interface so its safety decisions can be tested without touching Win32.
/// </summary>
internal interface IGameWindowService
{
    bool IsUsable(IntPtr handle);
    BitmapSource CaptureClient(IntPtr handle);
    bool Focus(IntPtr handle);
    void Click(IntPtr handle, WpfPoint point);
    void PressEscape(IntPtr handle);
    void PressInventory(IntPtr handle);
    Task DragAsync(IntPtr handle, WpfPoint from, WpfPoint to, Func<bool> shouldStop, CancellationToken cancellationToken);
    IReadOnlyList<WpfPoint?> FindProceedButtons(BitmapSource source, IReadOnlyList<RecognizedLine> guideLines);
    WpfPoint? FindConfirmationButton(BitmapSource source, IReadOnlyList<RecognizedLine>? lines = null);
}

internal sealed class NativeGameWindowService : IGameWindowService
{
    public bool IsUsable(IntPtr handle) => GameWindowService.IsUsable(handle);

    public BitmapSource CaptureClient(IntPtr handle) => GameWindowService.CaptureClient(handle);

    public bool Focus(IntPtr handle) => GameWindowService.Focus(handle);

    public void Click(IntPtr handle, WpfPoint point) => GameWindowService.Click(handle, point);
    public void PressEscape(IntPtr handle) => GameWindowService.PressEscape(handle);
    public void PressInventory(IntPtr handle) => GameWindowService.PressInventory(handle);
    public Task DragAsync(IntPtr handle, WpfPoint from, WpfPoint to, Func<bool> shouldStop, CancellationToken cancellationToken) =>
        GameWindowService.DragAsync(handle, from, to, shouldStop, cancellationToken);

    public IReadOnlyList<WpfPoint?> FindProceedButtons(BitmapSource source, IReadOnlyList<RecognizedLine> guideLines) =>
        GameWindowService.FindProceedButtons(source, guideLines);

    public WpfPoint? FindConfirmationButton(BitmapSource source, IReadOnlyList<RecognizedLine>? lines = null) =>
        GameWindowService.FindConfirmationButton(source, lines);
}
