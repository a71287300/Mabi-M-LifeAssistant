using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Interop;

namespace MabiLifeAssistant;

internal static class GameWindowService
{
    private const uint PrintWindowClientOnly = 0x00000001;
    private const uint PrintWindowRenderFullContent = 0x00000002;
    private const int ShowRestore = 9;
    private const uint ResizeWindowFlags = 0x0004 | 0x0010 | 0x0200 | 0x4000; // NOZORDER, NOACTIVATE, NOOWNERZORDER, ASYNCWINDOWPOS
    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;
    private const uint MouseAbsoluteMove = 0x0001 | 0x4000 | 0x8000;
    private const uint KeyUp = 0x0002;
    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const ushort VirtualKeyC = 0x43;
    private const ushort VirtualKeyEscape = 0x1B;

    public static IReadOnlyList<WindowChoice> FindVisibleWindows(int ownProcessId)
    {
        var windows = new List<WindowChoice>();
        EnumWindows((handle, parameter) =>
        {
            if (!IsWindowVisible(handle) || GetWindow(handle, 4) != IntPtr.Zero)
                return true;

            var length = GetWindowTextLength(handle);
            if (length <= 0)
                return true;

            var title = new System.Text.StringBuilder(length + 1);
            _ = GetWindowText(handle, title, title.Capacity);
            var windowTitle = title.ToString().Trim();
            if (string.IsNullOrWhiteSpace(windowTitle))
                return true;

            _ = GetWindowThreadProcessId(handle, out var processId);
            if (processId == ownProcessId)
                return true;

            string processName;
            try
            {
                processName = Process.GetProcessById((int)processId).ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                processName = "應用程式";
            }

            windows.Add(new WindowChoice
            {
                Handle = handle,
                ProcessId = processId,
                Title = windowTitle,
                ProcessName = processName,
                DisplayName = $"{windowTitle}   ·   {processName}"
            });
            return true;
        }, IntPtr.Zero);

        return windows.OrderByDescending(WindowSelectionPolicy.IsGameWindow)
            .ThenBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public static bool IsUsable(IntPtr handle) => handle != IntPtr.Zero && IsWindow(handle) && !IsIconic(handle);

    public static System.Windows.Size GetClientSize(IntPtr handle)
    {
        if (!GetClientRect(handle, out var rect))
            throw new InvalidOperationException("無法讀取遊戲視窗尺寸。");
        return new System.Windows.Size(rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    public static async Task<(System.Windows.Size Size, bool FitsWorkArea)> ResizeClientAsync(
        WindowChoice target, int width, int height, bool fitPortrait = false)
    {
        if (!WindowSelectionPolicy.IsGameWindow(target))
            throw new InvalidOperationException("請先連結瑪奇 Mobile 遊戲視窗。");

        var handle = target.Handle;
        EnsureResizableTarget();
        if (!GetWindowRect(handle, out var outer))
            throw new InvalidOperationException("無法讀取遊戲視窗外框。");

        // Use the current frame thickness in pixels, including Windows' invisible resize border.
        var client = GetClientSize(handle);
        var frameWidth = outer.Right - outer.Left - (int)client.Width;
        var frameHeight = outer.Bottom - outer.Top - (int)client.Height;
        var workArea = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        if (fitPortrait)
        {
            const double portraitWidthRatio = 0.65;
            height = Math.Min(workArea.Height - frameHeight, (int)((workArea.Width - frameWidth) / portraitWidthRatio));
            width = (int)Math.Round(height * portraitWidthRatio);
        }
        var outerWidth = width + frameWidth;
        var outerHeight = height + frameHeight;
        var x = Math.Clamp(outer.Left, workArea.Left, Math.Max(workArea.Left, workArea.Right - outerWidth));
        var y = Math.Clamp(outer.Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - outerHeight));
        if (!SetWindowPos(handle, IntPtr.Zero, x, y, outerWidth, outerHeight, ResizeWindowFlags))
            throw new InvalidOperationException("Windows 無法調整遊戲視窗。請確認遊戲已切到一般視窗模式。");

        // The game processes its resize asynchronously. Read back its actual accepted size.
        for (var attempt = 0; attempt < 6; attempt++)
        {
            await Task.Delay(100);
            EnsureResizableTarget();
            client = GetClientSize(handle);
            if (client.Width == width && client.Height == height)
                break;
        }
        var fits = !GetWindowRect(handle, out var resized) ||
            (resized.Left >= workArea.Left && resized.Top >= workArea.Top
            && resized.Right <= workArea.Right && resized.Bottom <= workArea.Bottom);
        return (client, fits);

        void EnsureResizableTarget()
        {
            if (!IsUsable(handle) || GetWindowThreadProcessId(handle, out var processId) == 0
                || processId != target.ProcessId)
                throw new InvalidOperationException("遊戲視窗已關閉或最小化，請還原視窗後重試。");
            if (IsZoomed(handle))
                throw new InvalidOperationException("請先取消遊戲視窗的最大化，再套用尺寸。");
        }
    }

    public static bool Focus(IntPtr handle)
    {
        if (handle == IntPtr.Zero || !IsWindow(handle))
            return false;
        if (IsIconic(handle))
            _ = ShowWindow(handle, ShowRestore);
        _ = SetForegroundWindow(handle);
        _ = BringWindowToTop(handle);
        Thread.Sleep(120);
        return GetForegroundWindow() == handle;
    }

    public static BitmapSource CaptureClient(IntPtr handle)
    {
        if (!IsUsable(handle))
            throw new InvalidOperationException("遊戲視窗已關閉或最小化。");
        if (!GetClientRect(handle, out var rect))
            throw new InvalidOperationException("無法讀取遊戲視窗尺寸。");

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width < 16 || height < 16 || width > 8192 || height > 8192)
            throw new InvalidOperationException("遊戲視窗尺寸不正確。");

        var origin = new NativePoint { X = rect.Left, Y = rect.Top };
        _ = ClientToScreen(handle, ref origin);
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            var hdc = graphics.GetHdc();
            bool printed;
            try
            {
                printed = PrintWindow(handle, hdc, PrintWindowClientOnly | PrintWindowRenderFullContent);
            }
            finally
            {
                graphics.ReleaseHdc(hdc);
            }

            if (!printed || IsAllBlack(bitmap))
                graphics.CopyFromScreen(origin.X, origin.Y, 0, 0, new System.Drawing.Size(width, height), CopyPixelOperation.SourceCopy);
        }

        var hBitmap = bitmap.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            _ = DeleteObject(hBitmap);
        }
    }

    public static void PressC(IntPtr handle) => PressKey(handle, VirtualKeyC);

    public static void PressInventory(IntPtr handle) => PressKey(handle, 0x49);

    public static void PressEscape(IntPtr handle) => PressKey(handle, VirtualKeyEscape);

    private static void PressKey(IntPtr handle, ushort virtualKey)
    {
        if (GetForegroundWindow() != handle)
            throw new InvalidOperationException("選取的遊戲視窗不在前景，已取消按鍵以免操作到其他程式。");
        SendKey(virtualKey);
    }

    public static void Click(IntPtr handle, System.Windows.Point point)
    {
        var screenPoint = GetScreenPoint(handle, point);
        UserActivityMonitor.SuppressProgrammaticMouseMove();
        if (!SetCursorPos(screenPoint.X, screenPoint.Y))
            throw new InvalidOperationException("無法將游標移到遊戲選項。");

        SendMouseButton(MouseLeftDown);
        Thread.Sleep(35);
        SendMouseButton(MouseLeftUp);
    }

    public static async Task DragAsync(IntPtr handle, System.Windows.Point from, System.Windows.Point to,
        Func<bool> shouldStop, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (shouldStop())
            return;

        var start = GetScreenPoint(handle, from);
        var end = GetScreenPoint(handle, to);
        MoveMouse(start.X, start.Y);
        if (shouldStop() || GetForegroundWindow() != handle)
            return;
        cancellationToken.ThrowIfCancellationRequested();
        SendMouseButton(MouseLeftDown);
        try
        {
            const int steps = 20;
            for (var step = 1; step <= steps; step++)
            {
                await Task.Delay(25, cancellationToken);
                if (shouldStop() || GetForegroundWindow() != handle)
                    return;
                MoveMouse(start.X + (end.X - start.X) * step / steps,
                    start.Y + (end.Y - start.Y) * step / steps);
            }
            // Let the game sample a stationary pointer before release to reduce inertial scrolling.
            await Task.Delay(100, cancellationToken);
        }
        finally
        {
            SendMouseButton(MouseLeftUp);
        }
    }

    private static NativePoint GetScreenPoint(IntPtr handle, System.Windows.Point point)
    {
        if (GetForegroundWindow() != handle || !GetClientRect(handle, out var rect))
            throw new InvalidOperationException("選取的遊戲視窗不在前景，已取消點擊以免操作到其他程式。");

        var clientWidth = rect.Right - rect.Left;
        var clientHeight = rect.Bottom - rect.Top;
        if (clientWidth <= 0 || clientHeight <= 0)
            throw new InvalidOperationException("遊戲視窗目前沒有可點擊的畫面。");
        var clientPoint = new NativePoint
        {
            X = (int)Math.Round(point.X),
            Y = (int)Math.Round(point.Y)
        };
        if (clientPoint.X < 0 || clientPoint.X >= clientWidth || clientPoint.Y < 0 || clientPoint.Y >= clientHeight)
            throw new InvalidOperationException("辨識到的位置超出遊戲視窗，已取消點擊。");
        if (!ClientToScreen(handle, ref clientPoint))
            throw new InvalidOperationException("無法定位遊戲中的選項。");
        if (!System.Windows.Forms.Screen.AllScreens.Any(screen => screen.Bounds.Contains(clientPoint.X, clientPoint.Y)))
            throw new InvalidOperationException("辨識到的位置超出螢幕可見區域，請選用較小的視窗尺寸。");

        return clientPoint;
    }

    public static IReadOnlyList<System.Windows.Point?> FindProceedButtons(BitmapSource source, IReadOnlyList<RecognizedLine>? guideLines = null)
    {
        return FindProceedButtonBounds(source, guideLines)
            .Select(bounds => bounds is { } value
                ? new System.Windows.Point(value.X + value.Width / 2, value.Y + value.Height / 2)
                : (System.Windows.Point?)null)
            .ToArray();
    }

    public static IReadOnlyList<System.Windows.Rect?> FindSkillCardBounds(BitmapSource source, IReadOnlyList<RecognizedLine>? guideLines = null)
    {
        var buttonBounds = FindProceedButtonBounds(source, guideLines);
        if (source.PixelHeight > source.PixelWidth)
        {
            return buttonBounds.Select(button => button is { } value
                ? new System.Windows.Rect(source.PixelWidth * 0.09, Math.Max(0, value.Top - value.Height * 0.60),
                    source.PixelWidth * 0.82, value.Height * 2.20)
                : (System.Windows.Rect?)null).ToArray();
        }
        if (buttonBounds.Any(bounds => bounds is null))
            return new System.Windows.Rect?[buttonBounds.Count];

        var visualRows = new[]
        {
            (LeftIndex: 0, RightIndex: 2),
            (LeftIndex: 1, RightIndex: 6),
            (LeftIndex: 3, RightIndex: 5),
            (LeftIndex: 4, RightIndex: 7)
        };
        var rowCenters = visualRows.Select(row => CenterY(buttonBounds[row.LeftIndex]!.Value)).ToArray();
        var rowSpacing = Median(rowCenters.Zip(rowCenters.Skip(1), (first, second) => second - first).ToArray());
        var columnSpacing = Median(visualRows.Select(row =>
            CenterX(buttonBounds[row.RightIndex]!.Value) - CenterX(buttonBounds[row.LeftIndex]!.Value)).ToArray());
        if (rowSpacing <= 0 || columnSpacing <= 0)
            return new System.Windows.Rect?[buttonBounds.Count];

        var results = new System.Windows.Rect?[buttonBounds.Count];
        for (var index = 0; index < buttonBounds.Count; index++)
        {
            var column = index is 2 or 5 or 6 or 7 ? 1 : 0;
            var button = buttonBounds[index]!.Value;
            var centerX = CenterX(button);
            var centerY = CenterY(button);
            var cardLeft = centerX - columnSpacing * 0.90;
            var cardRight = centerX + columnSpacing * (column == 0 ? 0.06 : 0.20);
            var cardTop = Math.Max(0, centerY - rowSpacing * 0.47);
            var cardBottom = Math.Min(source.PixelHeight, centerY + rowSpacing * 0.47);
            cardLeft = Math.Clamp(cardLeft, 0, source.PixelWidth);
            cardRight = Math.Clamp(cardRight, cardLeft, source.PixelWidth);
            results[index] = new System.Windows.Rect(cardLeft, cardTop, cardRight - cardLeft, cardBottom - cardTop);
        }

        return results;
    }

    public static IReadOnlyList<System.Windows.Rect?> FindProceedButtonBounds(BitmapSource source, IReadOnlyList<RecognizedLine>? guideLines = null)
    {
        // The guide can stay centered while the game client is resized, so locate its
        // visible controls in the captured client image instead of projecting fixed window percentages.
        const int buttonCount = 8;
        var noButtons = new System.Windows.Rect?[buttonCount];
        if (source.PixelWidth < 64 || source.PixelHeight < 64)
            return noButtons;

        var pixels = new byte[source.PixelWidth * source.PixelHeight * 4];
        var converted = new FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        converted.CopyPixels(pixels, source.PixelWidth * 4, 0);

        var candidates = FindGreenComponents(pixels, source.PixelWidth, source.PixelHeight);
        if (source.PixelHeight > source.PixelWidth)
            return PortraitLifeGuide.FindButtons(guideLines, candidates.Select(candidate => candidate.Bounds),
                source.PixelWidth, source.PixelHeight);

        if (candidates.Count < buttonCount)
            return noButtons;

        var rows = GroupButtonRows(candidates, Math.Max(12, Math.Min(source.PixelWidth, source.PixelHeight) * 0.04));
        var pairedRows = rows.Select(SelectButtonPair)
            .Where(pair => pair is not null)
            .Select(pair => pair!.Value)
            .OrderBy(pair => CenterY(pair.Left.Bounds))
            .ToArray();
        if (pairedRows.Length < 4)
            return noButtons;

        var columnSpacings = pairedRows.Select(pair => CenterX(pair.Right.Bounds) - CenterX(pair.Left.Bounds)).ToArray();
        var medianColumnSpacing = Median(columnSpacings);
        var spacingTolerance = Math.Max(18, medianColumnSpacing * 0.22);
        if (guideLines is not null)
        {
            // The full guide also contains fishing and crafting rows. Bind each
            // supported skill's own label to a button rather than reindexing the
            // first four visible rows, which can change when the guide is scrolled.
            var guideButtons = pairedRows.Where((pair, index) =>
                    Math.Abs(columnSpacings[index] - medianColumnSpacing) <= spacingTolerance)
                .SelectMany(pair => new[] { pair.Left, pair.Right });
            return MatchNamedSkillButtons(guideButtons, guideLines, medianColumnSpacing);
        }

        // Without text anchors, only exactly four complete rows can be mapped
        // by layout. Extra rows must never be guessed by position.
        if (pairedRows.Length != 4 || columnSpacings.Any(spacing => Math.Abs(spacing - medianColumnSpacing) > spacingTolerance))
            return noButtons;

        var results = new System.Windows.Rect?[buttonCount];
        var skillIndicesByRow = new (int Left, int Right)[] { (0, 2), (1, 6), (3, 5), (4, 7) };
        for (var row = 0; row < pairedRows.Length; row++)
        {
            var indices = skillIndicesByRow[row];
            results[indices.Left] = pairedRows[row].Left.Bounds;
            results[indices.Right] = pairedRows[row].Right.Bounds;
        }

        return results;
    }

    private static IReadOnlyList<System.Windows.Rect?> MatchNamedSkillButtons(
        IEnumerable<GreenComponent> candidates,
        IReadOnlyList<RecognizedLine> guideLines,
        double columnSpacing)
    {
        var buttons = candidates.ToArray();
        var results = new System.Windows.Rect?[SkillCatalog.Names.Length];
        for (var index = 0; index < SkillCatalog.Names.Length; index++)
        {
            var skillName = ScreenTextRecognizer.Normalize(SkillCatalog.Names[index]);
            var labels = guideLines.Where(line => line.Bounds.Width > 0 && line.Bounds.Height > 0
                && ScreenTextRecognizer.Normalize(line.Text).Equals(skillName, StringComparison.Ordinal)).ToArray();
            var matches = buttons.Where(button => labels.Any(label =>
                    label.Bounds.Left >= CenterX(button.Bounds) - columnSpacing * 0.92
                    && label.Bounds.Right <= button.Bounds.Left
                    && Math.Abs(CenterY(label.Bounds) - CenterY(button.Bounds)) <= button.Bounds.Height * 1.25))
                .Select(button => button.Bounds)
                .Distinct()
                .ToArray();
            if (matches.Length == 1)
                results[index] = matches[0];
        }

        // Conflicting OCR labels must not assign the same physical button to
        // two different skills.
        var duplicateBounds = results.Where(bounds => bounds.HasValue)
            .GroupBy(bounds => bounds!.Value)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet();
        for (var index = 0; index < results.Length; index++)
            if (results[index] is { } bounds && duplicateBounds.Contains(bounds))
                results[index] = null;

        return results;
    }

    private static List<GreenComponent> FindGreenComponents(byte[] pixels, int width, int height,
        double maxWidthRatio = 0.16, double maxHeightRatio = 0.09)
    {
        var visited = new byte[width * height];
        var queue = new List<int>(256);
        var components = new List<GreenComponent>();
        var scanLeft = (int)(width * 0.04);
        var scanRight = (int)(width * 0.96);
        var scanTop = (int)(height * 0.10);
        // At 720p the last visible guide row can extend past the bottom 10%.
        var scanBottom = (int)(height * 0.98);
        var maxComponentPixels = Math.Max(100_000, (scanRight - scanLeft) * (scanBottom - scanTop) / 20);

        for (var y = scanTop; y < scanBottom; y++)
        for (var x = scanLeft; x < scanRight; x++)
        {
            var seed = y * width + x;
            if (visited[seed] != 0 || !IsGuideGreen(pixels, seed * 4))
                continue;

            queue.Clear();
            queue.Add(seed);
            visited[seed] = 1;
            var minX = x;
            var maxX = x;
            var minY = y;
            var maxY = y;
            var componentPixels = 0;

            for (var queueIndex = 0; queueIndex < queue.Count; queueIndex++)
            {
                var current = queue[queueIndex];
                var currentX = current % width;
                var currentY = current / width;
                componentPixels++;
                minX = Math.Min(minX, currentX);
                maxX = Math.Max(maxX, currentX);
                minY = Math.Min(minY, currentY);
                maxY = Math.Max(maxY, currentY);
                if (componentPixels > maxComponentPixels)
                    return new List<GreenComponent>();

                for (var neighborY = Math.Max(scanTop, currentY - 1); neighborY <= Math.Min(scanBottom - 1, currentY + 1); neighborY++)
                for (var neighborX = Math.Max(scanLeft, currentX - 1); neighborX <= Math.Min(scanRight - 1, currentX + 1); neighborX++)
                {
                    var neighbor = neighborY * width + neighborX;
                    if (visited[neighbor] != 0 || !IsGuideGreen(pixels, neighbor * 4))
                        continue;

                    visited[neighbor] = 1;
                    queue.Add(neighbor);
                }
            }

            var bounds = new System.Windows.Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
            var minSide = Math.Min(width, height);
            var componentWidth = bounds.Width;
            var componentHeight = bounds.Height;
            var boundsArea = componentWidth * componentHeight;
            if (componentWidth < Math.Max(12, minSide * 0.025)
                || componentWidth > minSide * maxWidthRatio
                || componentHeight < Math.Max(8, minSide * 0.018)
                || componentHeight > minSide * maxHeightRatio
                || componentWidth / componentHeight < 1.2
                || componentPixels < Math.Max(100, boundsArea * 0.20))
                continue;

            components.Add(new GreenComponent(bounds, componentPixels));
        }

        return components;
    }

    private static List<List<GreenComponent>> GroupButtonRows(
        IReadOnlyList<GreenComponent> candidates,
        double verticalTolerance)
    {
        var rows = new List<List<GreenComponent>>();
        foreach (var candidate in candidates.OrderBy(component => CenterY(component.Bounds)))
        {
            var centerY = CenterY(candidate.Bounds);
            var row = rows.LastOrDefault(existing =>
                Math.Abs(existing.Average(component => CenterY(component.Bounds)) - centerY) <= verticalTolerance);
            if (row is null)
            {
                row = new List<GreenComponent>();
                rows.Add(row);
            }

            row.Add(candidate);
        }

        return rows;
    }

    private static (GreenComponent Left, GreenComponent Right)? SelectButtonPair(IReadOnlyList<GreenComponent> row)
    {
        if (row.Count < 2)
            return null;

        (GreenComponent Left, GreenComponent Right)? bestPair = null;
        var bestScore = double.NegativeInfinity;
        for (var first = 0; first < row.Count; first++)
        for (var second = first + 1; second < row.Count; second++)
        {
            var leftIndex = row[first].Bounds.X <= row[second].Bounds.X ? first : second;
            var rightIndex = leftIndex == first ? second : first;
            var left = row[leftIndex];
            var right = row[rightIndex];
            var spacing = CenterX(right.Bounds) - CenterX(left.Bounds);
            if (spacing < Math.Min(left.Bounds.Height, right.Bounds.Height) * 4
                || spacing > left.Bounds.Height * 30)
                continue;

            var widthDifference = Math.Abs(left.Bounds.Width - right.Bounds.Width);
            var heightDifference = Math.Abs(left.Bounds.Height - right.Bounds.Height);
            var areaDifference = Math.Abs(left.GreenPixels - right.GreenPixels)
                / (double)Math.Max(left.GreenPixels, right.GreenPixels);
            var score = spacing - widthDifference * 2 - heightDifference * 3 - areaDifference * spacing;
            if (score <= bestScore)
                continue;

            bestScore = score;
            bestPair = (left, right);
        }

        return bestPair;
    }

    private static bool IsGuideGreen(byte[] pixels, int pixelIndex)
    {
        var blue = pixels[pixelIndex];
        var green = pixels[pixelIndex + 1];
        var red = pixels[pixelIndex + 2];
        return green >= 100 && green - red >= 45 && green - blue >= 15;
    }

    private static double CenterX(System.Windows.Rect bounds) => bounds.X + bounds.Width / 2;

    private static double CenterY(System.Windows.Rect bounds) => bounds.Y + bounds.Height / 2;

    private static double Median(double[] values)
    {
        if (values.Length == 0)
            return 0;

        Array.Sort(values);
        var middle = values.Length / 2;
        return values.Length % 2 == 0 ? (values[middle - 1] + values[middle]) / 2 : values[middle];
    }

    public static System.Windows.Point? FindConfirmationButton(BitmapSource source,
        IReadOnlyList<RecognizedLine>? lines = null)
    {
        var pixels = new byte[source.PixelWidth * source.PixelHeight * 4];
        var converted = new FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        converted.CopyPixels(pixels, source.PixelWidth * 4, 0);
        if (source.PixelHeight > source.PixelWidth)
        {
            var buttons = FindGreenComponents(pixels, source.PixelWidth, source.PixelHeight,
                maxWidthRatio: 0.68, maxHeightRatio: 0.13);
            return PortraitLifeGuide.FindConfirmationButton(lines, buttons.Select(button => button.Bounds),
                source.PixelWidth, source.PixelHeight);
        }

        // The game confirmation dialog is centered near the bottom of the guide.
        // Restricting the search to this dialog area avoids the green buttons in
        // the cards behind the dimmed modal.
        var left = Math.Clamp((int)(source.PixelWidth * 0.45), 0, source.PixelWidth - 1);
        var top = Math.Clamp((int)(source.PixelHeight * 0.83), 0, source.PixelHeight - 1);
        var right = Math.Clamp((int)(source.PixelWidth * 0.70), left + 1, source.PixelWidth);
        var bottom = Math.Clamp((int)(source.PixelHeight * 0.98), top + 1, source.PixelHeight);
        var minX = right;
        var maxX = left;
        var minY = bottom;
        var maxY = top;
        var greenPixels = 0;

        for (var y = top; y < bottom; y++)
        for (var x = left; x < right; x++)
        {
            var pixelIndex = (y * source.PixelWidth + x) * 4;
            var blue = pixels[pixelIndex];
            var green = pixels[pixelIndex + 1];
            var red = pixels[pixelIndex + 2];
            if (green < 100 || green - red < 45 || green - blue < 15)
                continue;

            greenPixels++;
            minX = Math.Min(minX, x);
            maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
        }

        var width = maxX - minX + 1;
        var height = maxY - minY + 1;
        var regionArea = (right - left) * (bottom - top);
        if (greenPixels < regionArea * 0.025
            || width < source.PixelWidth * 0.07
            || height < source.PixelHeight * 0.03
            || width > source.PixelWidth * 0.22
            || height > source.PixelHeight * 0.10
            || width / (double)height < 2.0)
            return null;

        return new System.Windows.Point((minX + maxX) / 2d, (minY + maxY) / 2d);
    }

    private static bool IsAllBlack(Bitmap bitmap)
    {
        var xs = new[] { bitmap.Width / 4, bitmap.Width / 2, bitmap.Width * 3 / 4 };
        var ys = new[] { bitmap.Height / 4, bitmap.Height / 2, bitmap.Height * 3 / 4 };
        foreach (var x in xs)
        foreach (var y in ys)
        {
            var color = bitmap.GetPixel(x, y);
            if (color.R > 3 || color.G > 3 || color.B > 3)
                return false;
        }
        return true;
    }

    private static void SendKey(ushort virtualKey)
    {
        var down = new NativeInput { Type = InputKeyboard, Union = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = virtualKey } } };
        var up = new NativeInput { Type = InputKeyboard, Union = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = virtualKey, Flags = KeyUp } } };
        if (SendInput(1, new[] { down }, Marshal.SizeOf<NativeInput>()) != 1 || SendInput(1, new[] { up }, Marshal.SizeOf<NativeInput>()) != 1)
            throw new InvalidOperationException("無法向遊戲送出按鍵。");
    }

    private static void SendMouseButton(uint flags)
    {
        var input = new NativeInput { Type = InputMouse, Union = new InputUnion { Mouse = new MouseInput { Flags = flags } } };
        if (SendInput(1, new[] { input }, Marshal.SizeOf<NativeInput>()) != 1)
            throw new InvalidOperationException("無法向遊戲送出滑鼠操作。");
    }

    private static void MoveMouse(int x, int y)
    {
        var desktop = System.Windows.Forms.SystemInformation.VirtualScreen;
        var input = new NativeInput
        {
            Type = InputMouse,
            Union = new InputUnion
            {
                Mouse = new MouseInput
                {
                    Dx = (int)(((x - desktop.Left) + 0.5) * 65536.0 / desktop.Width),
                    Dy = (int)(((y - desktop.Top) + 0.5) * 65536.0 / desktop.Height),
                    Flags = MouseAbsoluteMove
                }
            }
        };
        if (SendInput(1, new[] { input }, Marshal.SizeOf<NativeInput>()) != 1)
            throw new InvalidOperationException("無法拖動遊戲的採集列表。");
    }

    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

    private readonly record struct GreenComponent(System.Windows.Rect Bounds, int GreenPixels);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeInput { public uint Type; public InputUnion Union; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int Dx, Dy; public uint MouseData, Flags, Time; public IntPtr ExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput { public ushort VirtualKey, ScanCode; public uint Flags, Time; public IntPtr ExtraInfo; }

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr handle, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr handle, System.Text.StringBuilder text, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr handle);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr handle, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr handle, ref NativePoint point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr handle);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint inputCount, NativeInput[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr handle, IntPtr hdc, uint flags);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
}
