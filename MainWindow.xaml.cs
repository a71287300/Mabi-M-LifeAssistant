using Microsoft.Web.WebView2.Core;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfButton = System.Windows.Controls.Button;
using WpfBrush = System.Windows.Media.Brush;
using WpfRadioButton = System.Windows.Controls.RadioButton;
using WpfColor = System.Windows.Media.Color;
using WpfRectangle = System.Windows.Shapes.Rectangle;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace MabiLifeAssistant;

public partial class MainWindow : Window
{
    private static readonly Uri GuideUri = new("https://mabi-mobile-s1-rune-guide.constantmyna16.chatgpt.site/");
    private static string[] SkillNames => SkillCatalog.Names;

    private readonly ObservableCollection<WindowChoice> _windows = new();
    private readonly UserActivityMonitor _activityMonitor;
    private readonly DispatcherTimer _previewTimer;
    private readonly DispatcherTimer _windowScanTimer;
    private readonly AutomationSettings _settings;
    private readonly bool _useGpuAtStartup;
    private readonly ActivityHistoryStore _historyStore;
    private CancellationTokenSource? _runCancellation;
    private ActivityHistoryEntry? _activeHistoryEntry;
    private ScreenTextRecognizer? _recognizer;
    private string? _recognitionUnavailableReason;
    private int _selectedSkillIndex;
    private int _previewRevision;
    private bool _captureBusy;
    private bool _resizingGameWindow;
    private bool _refreshingWindows;
    private bool _testingRecognition;
    private bool _closing;
    private bool _guideRequested;
    private HotkeyCaptureTarget _hotkeyCaptureTarget;
    private string _automationStage = "尚未開始";
    private string? _lastDebugDetails;
    private IReadOnlyList<RecognitionMarker> _recognitionMarkers = Array.Empty<RecognitionMarker>();

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ApplyDarkTitleBar();
        WindowComboBox.ItemsSource = _windows;
        _settings = AutomationSettingsStore.Load();
        _useGpuAtStartup = _settings.EnableOcrHardwareAcceleration;
        OcrHardwareAccelerationCheckBox.IsChecked = _useGpuAtStartup;
        OcrHardwareAccelerationCheckBox.Checked += OcrAccelerationSettingChanged;
        OcrHardwareAccelerationCheckBox.Unchecked += OcrAccelerationSettingChanged;
        _historyStore = new ActivityHistoryStore();
        _selectedSkillIndex = Math.Clamp(_settings.SelectedSkillIndex, 0, SkillNames.Length - 1);
        ((WpfRadioButton)FindName($"Skill{_selectedSkillIndex}")!).IsChecked = true;
        UpdateHotkeyLabels();
        AutoContinueWorkCheckBox.IsChecked = _settings.AutoContinueWork;
        AutoContinueWorkCheckBox.Checked += AutoContinueWorkChanged;
        AutoContinueWorkCheckBox.Unchecked += AutoContinueWorkChanged;
        AutoCleanBackpackCheckBox.IsChecked = _settings.AutoCleanBackpack;
        AutoCleanBackpackCheckBox.Checked += AutoCleanBackpackChanged;
        AutoCleanBackpackCheckBox.Unchecked += AutoCleanBackpackChanged;
        SaveSettings(); // Drop old coordinate calibration settings; positions are now found from the selected game's text.

        _activityMonitor = new UserActivityMonitor(OnEmergencyStop);
        _activityMonitor.ConfigureHotkeys(_settings.StartHotkeyVirtualKey, _settings.StopHotkeyVirtualKey);
        _activityMonitor.HotkeyPressed += UserHotkeyPressed;
        _previewTimer = new DispatcherTimer();
        _previewTimer.Tick += PreviewTimerTick;
        PreviewEnabledCheckBox.IsChecked = _settings.PreviewEnabled;
        PreviewFrameRateComboBox.ItemsSource = AutomationSettingsStore.PreviewFrameRates;
        PreviewFrameRateComboBox.SelectedItem = _settings.PreviewFramesPerSecond;
        ApplyPreviewSettings();
        PreviewEnabledCheckBox.Checked += PreviewSettingsChanged;
        PreviewEnabledCheckBox.Unchecked += PreviewSettingsChanged;
        PreviewFrameRateComboBox.SelectionChanged += PreviewSettingsChanged;
        LifeWorkspacePanel.IsVisibleChanged += (_, _) => UpdatePreviewState();
        StateChanged += (_, _) => UpdatePreviewState();
        _windowScanTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _windowScanTimer.Tick += (_, _) => RefreshWindows();
        RefreshWindows(reportStatus: true);
        UpdateRecognitionUi();
        Loaded += (_, _) =>
        {
            try
            {
                // Initialize RapidOCR on the WPF startup thread so model loading
                // errors are shown before the user starts automation.
                _recognizer = ScreenTextRecognizer.Create(_useGpuAtStartup);
            }
            catch (Exception ex)
            {
                _recognitionUnavailableReason = ex.Message;
            }
            UpdateRecognitionUi();
            UpdateSelectedWindow();
            _windowScanTimer.Start();
        };
        ShowHomeModule();
    }

    private WindowChoice? SelectedWindow => WindowComboBox.SelectedItem as WindowChoice;
    private bool IsRunning => _runCancellation is not null;

    private void HomeNavigationClick(object sender, RoutedEventArgs e) => ShowHomeModule();

    private void LifeNavigationClick(object sender, RoutedEventArgs e) => ShowLifeAssistantModule();

    private void HistoryNavigationClick(object sender, RoutedEventArgs e) => ShowHistoryModule();

    private void ModuleNavigationClick(object sender, RoutedEventArgs e)
    {
        var module = (sender as WpfButton)?.Tag?.ToString();
        if (!string.IsNullOrWhiteSpace(module))
        {
            if (string.Equals(module, "history", StringComparison.OrdinalIgnoreCase))
                ShowHistoryModule();
            else if (string.Equals(module, "guides", StringComparison.OrdinalIgnoreCase))
                _ = ShowProfessionGuidesModuleAsync();
            else if (string.Equals(module, "settings", StringComparison.OrdinalIgnoreCase))
                ShowSettingsModule();

        }
    }

    private void ShowHomeModule()
    {
        HomePanel.Visibility = Visibility.Visible;
        HistoryPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        ProfessionGuidesPanel.Visibility = Visibility.Collapsed;
        LifeWorkspacePanel.Visibility = Visibility.Collapsed;
        AutomationOptionsPanel.Visibility = Visibility.Collapsed;
        RunStripPanel.Visibility = Visibility.Collapsed;
        SetNavigationSelection(HomeNavButton);
    }

    private void ShowLifeAssistantModule()
    {
        HomePanel.Visibility = Visibility.Collapsed;
        HistoryPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        ProfessionGuidesPanel.Visibility = Visibility.Collapsed;
        LifeWorkspacePanel.Visibility = Visibility.Visible;
        AutomationOptionsPanel.Visibility = Visibility.Visible;
        RunStripPanel.Visibility = Visibility.Visible;
        SetNavigationSelection(LifeNavButton);
    }

    private void ShowHistoryModule()
    {
        HomePanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        ProfessionGuidesPanel.Visibility = Visibility.Collapsed;
        LifeWorkspacePanel.Visibility = Visibility.Collapsed;
        AutomationOptionsPanel.Visibility = Visibility.Collapsed;
        RunStripPanel.Visibility = Visibility.Collapsed;
        HistoryPanel.Visibility = Visibility.Visible;
        SetNavigationSelection(HistoryNavButton);
        RefreshHistoryView();
    }

    private void ShowSettingsModule()
    {
        HomePanel.Visibility = Visibility.Collapsed;
        HistoryPanel.Visibility = Visibility.Collapsed;
        ProfessionGuidesPanel.Visibility = Visibility.Collapsed;
        LifeWorkspacePanel.Visibility = Visibility.Collapsed;
        AutomationOptionsPanel.Visibility = Visibility.Collapsed;
        RunStripPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Visible;
        SettingsStoragePathText.Text = $"設定檔：{AutomationSettingsStore.DefaultPath}";
        SetNavigationSelection(SettingsNavButton);
    }

    private async Task ShowProfessionGuidesModuleAsync()
    {
        HomePanel.Visibility = Visibility.Collapsed;
        HistoryPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        LifeWorkspacePanel.Visibility = Visibility.Collapsed;
        AutomationOptionsPanel.Visibility = Visibility.Collapsed;
        RunStripPanel.Visibility = Visibility.Collapsed;
        ProfessionGuidesPanel.Visibility = Visibility.Visible;
        SetNavigationSelection(GuidesNavButton);
        if (!_guideRequested)
            await LoadGuideAsync();
    }

    private async void RetryGuideClick(object sender, RoutedEventArgs e) => await LoadGuideAsync();

    private async Task LoadGuideAsync()
    {
        _guideRequested = true;
        GuideWebView.Visibility = Visibility.Hidden;
        GuideStatusPanel.Visibility = Visibility.Visible;
        GuideStatusText.Text = "正在載入職業攻略…";
        RetryGuideButton.Visibility = Visibility.Collapsed;
        try
        {
            if (GuideWebView.CoreWebView2 is null)
            {
                var profileDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MabiLifeAssistant", "GuideWebView");
                var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profileDirectory);
                if (_closing)
                    return;
                await GuideWebView.EnsureCoreWebView2Async(environment);
            }

            if (_closing)
                return;

            var viewer = GuideWebView.CoreWebView2 ?? throw new InvalidOperationException("WebView2 未完成初始化。");
            viewer.Navigate(GuideUri.AbsoluteUri);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowGuideError("請安裝 Microsoft Edge WebView2 Runtime，再重新載入職業攻略。");
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            ShowGuideError("無法開啟職業攻略，請重試。");
        }
    }

    private void GuideNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_closing || e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
            return;
        if (!e.IsSuccess || e.HttpStatusCode >= 400)
        {
            ShowGuideError("無法載入職業攻略，請確認網路連線後重試。");
            return;
        }

        GuideStatusPanel.Visibility = Visibility.Collapsed;
        GuideWebView.Visibility = Visibility.Visible;
    }

    private void ShowGuideError(string message)
    {
        if (_closing)
            return;
        GuideWebView.Visibility = Visibility.Hidden;
        GuideStatusText.Text = message;
        GuideStatusPanel.Visibility = Visibility.Visible;
        RetryGuideButton.Visibility = Visibility.Visible;
    }

    private void RefreshHistoryClick(object sender, RoutedEventArgs e) => RefreshHistoryView();

    private void RefreshHistoryView()
    {
        var entries = _historyStore.Load().Where(entry => entry.ModuleId != "combat");
        var items = entries.Select(entry => new ActivityHistoryDisplayItem(
            entry.StartedAt.ToLocalTime().ToString("MM/dd HH:mm"),
            string.IsNullOrWhiteSpace(entry.SkillName)
                ? entry.ActivityName
                : $"{entry.ActivityName} · {entry.SkillName}",
            string.IsNullOrWhiteSpace(entry.WindowTitle)
                ? "未指定視窗"
                : entry.WindowTitle,
            entry.Outcome,
            FormatDuration(entry.Duration))).ToArray();

        HistoryListBox.ItemsSource = items;
        HistoryEmptyText.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        HistorySummaryText.Text = items.Length == 0
            ? "目前還沒有活動紀錄。"
            : $"最近顯示 {items.Length} 筆活動；資料只保存在本機。";
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalHours >= 1)
            return $"{(int)duration.TotalHours} 小時 {duration.Minutes:00} 分";
        if (duration.TotalMinutes >= 1)
            return $"{duration.Minutes} 分 {duration.Seconds:00} 秒";
        return $"{Math.Max(0, duration.Seconds)} 秒";
    }

    private void SetNavigationSelection(WpfButton selected)
    {
        var buttons = new[] { HomeNavButton, LifeNavButton, GuidesNavButton, HistoryNavButton, SettingsNavButton };
        foreach (var button in buttons)
        {
            button.Background = ReferenceEquals(button, selected) ? new SolidColorBrush(WpfColor.FromRgb(43, 74, 55)) : (WpfBrush)FindResource("PanelRaised");
            button.BorderBrush = ReferenceEquals(button, selected) ? (WpfBrush)FindResource("Mint") : (WpfBrush)FindResource("Line");
            button.Foreground = ReferenceEquals(button, selected) ? (WpfBrush)FindResource("Mint") : (WpfBrush)FindResource("TextMain");
        }
    }

    private void RefreshWindowsClick(object sender, RoutedEventArgs e) => RefreshWindows(reportStatus: true);

    private void RefreshWindows(bool reportStatus = false)
    {
        if (_closing || IsRunning || _testingRecognition || _resizingGameWindow || WindowComboBox.IsDropDownOpen)
            return;

        var previousHandle = SelectedWindow?.Handle ?? IntPtr.Zero;
        var found = GameWindowService.FindVisibleWindows(Process.GetCurrentProcess().Id);
        var selected = WindowSelectionPolicy.Select(found, previousHandle);
        var changed = !_windows.Select(window => (window.Handle, window.ProcessId, window.Title, window.ProcessName))
            .SequenceEqual(found.Select(window => (window.Handle, window.ProcessId, window.Title, window.ProcessName)));
        if (changed)
        {
            _refreshingWindows = true;
            try
            {
                _windows.Clear();
                foreach (var item in found)
                    _windows.Add(item);
                WindowComboBox.SelectedItem = selected;
            }
            finally
            {
                _refreshingWindows = false;
            }
        }
        else
        {
            WindowComboBox.SelectedItem = _windows.FirstOrDefault(window => window.Handle == selected?.Handle);
        }

        UpdateWindowDetectionStatus();
        if (IsLoaded && previousHandle != (SelectedWindow?.Handle ?? IntPtr.Zero))
            UpdateSelectedWindow();

        if (SelectedWindow is null && (reportStatus || previousHandle != IntPtr.Zero))
            SetStatus("等待遊戲視窗", WindowDetectionStatusText.Text, "#E8C78B");
        UpdateRecognitionUi();
    }

    private void WindowSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _refreshingWindows)
            return;

        UpdateWindowDetectionStatus();
        UpdateSelectedWindow();
    }

    private void UpdateWindowDetectionStatus()
    {
        WindowDetectionStatusText.Text = SelectedWindow is not null
            ? "已連結視窗；需要切換時可使用上方清單。"
            : _windows.Count(WindowSelectionPolicy.IsGameWindow) > 1
                ? "偵測到多個遊戲視窗，請從上方清單選擇角色。"
                : "正在自動尋找瑪奇 Mobile；開啟遊戲後會自動連結，也可手動選取。";
    }

    private void UpdateSelectedWindow()
    {
        WindowResizeStatusText.Visibility = Visibility.Collapsed;
        ClearRecognitionMarkers();
        UpdatePreviewState(resetFrame: true);
        if (SelectedWindow is { } target)
        {
            if (_recognitionUnavailableReason is { } reason)
                SetStatus("辨識元件無法載入", reason, "#E8C78B");
            else
                SetStatus("已選取遊戲視窗", target.Title, "#A6E4C1");
        }
        UpdateRecognitionUi();
    }

    private async void ResizeGameWindowClick(object sender, RoutedEventArgs e)
    {
        if (_closing || IsRunning || _testingRecognition || _resizingGameWindow
            || SelectedWindow is not { } target || !WindowSelectionPolicy.IsGameWindow(target)
            || sender is not WpfButton { Tag: string preset })
            return;

        var portrait = preset == "portrait";
        var height = preset switch
        {
            "720" => 720,
            "1080" => 1080,
            "1440" => 1440,
            _ => 0
        };
        if (height == 0 && !portrait)
            return;

        var width = height * 16 / 9;
        var presetLabel = portrait ? "直式" : $"{height}p";
        _resizingGameWindow = true;
        WindowResizeStatusText.Text = $"正在套用{presetLabel}…";
        WindowResizeStatusText.Visibility = Visibility.Visible;
        ClearRecognitionMarkers();
        UpdatePreviewState();
        UpdateRecognitionUi();
        try
        {
            var (actual, fits) = await GameWindowService.ResizeClientAsync(target, width, height, fitPortrait: portrait);
            if (_closing)
                return;
            var measured = $"{actual.Width:0} × {actual.Height:0}";
            var matched = portrait ? actual.Height > actual.Width : actual.Width == width && actual.Height == height;
            var status = matched
                ? $"已套用{presetLabel}（{measured}）"
                : $"未能套用{presetLabel}，目前為 {measured}";
            WindowResizeStatusText.Text = fits ? status : $"{status}。視窗超出螢幕可用範圍。";
        }
        catch (InvalidOperationException ex)
        {
            if (!_closing)
                WindowResizeStatusText.Text = ex.Message;
        }
        finally
        {
            _resizingGameWindow = false;
            if (!_closing)
            {
                UpdatePreviewState();
                UpdateRecognitionUi();
            }
        }
    }

    private void PreviewSettingsChanged(object sender, RoutedEventArgs e)
    {
        _settings.PreviewEnabled = PreviewEnabledCheckBox.IsChecked == true;
        if (PreviewFrameRateComboBox.SelectedItem is int fps)
            _settings.PreviewFramesPerSecond = fps;
        ApplyPreviewSettings();
        UpdatePreviewState();
        SaveSettings();
    }

    private void AutoContinueWorkChanged(object sender, RoutedEventArgs e)
    {
        _settings.AutoContinueWork = AutoContinueWorkCheckBox.IsChecked == true;
        SaveSettings();
    }

    private void AutoCleanBackpackChanged(object sender, RoutedEventArgs e)
    {
        _settings.AutoCleanBackpack = AutoCleanBackpackCheckBox.IsChecked == true;
        SaveSettings();
    }

    private void ApplyPreviewSettings()
    {
        PreviewFrameRateComboBox.IsEnabled = _settings.PreviewEnabled;
        _previewTimer.Interval = TimeSpan.FromSeconds(1d / _settings.PreviewFramesPerSecond);
    }

    private bool CanShowPreview => !_closing && !_resizingGameWindow && _settings.PreviewEnabled
        && LifeWorkspacePanel.IsVisible && WindowState != WindowState.Minimized
        && SelectedWindow is not null;

    private void UpdatePreviewState(bool resetFrame = false)
    {
        var active = CanShowPreview;
        if (!active || resetFrame)
        {
            _previewTimer.Stop();
            _previewRevision++;
            ShowPreviewPlaceholder(!_settings.PreviewEnabled ? "預覽已關閉"
                : SelectedWindow is null ? WindowDetectionStatusText.Text : "正在擷取視窗…");
        }

        if (active && !_previewTimer.IsEnabled)
        {
            _previewTimer.Start();
            _ = RefreshPreviewAsync();
        }
    }

    private void ShowPreviewPlaceholder(string message)
    {
        PreviewImage.Source = null;
        PreviewImage.Visibility = Visibility.Collapsed;
        PreviewTag.Visibility = Visibility.Collapsed;
        PreviewPlaceholder.Text = message;
        PreviewPlaceholder.Visibility = Visibility.Visible;
        PreviewOverlay.Children.Clear();
    }

    private async void PreviewTimerTick(object? sender, EventArgs e) => await RefreshPreviewAsync();

    private async Task RefreshPreviewAsync()
    {
        if (!CanShowPreview || _captureBusy || SelectedWindow is not { } target)
            return;

        if (!GameWindowService.IsUsable(target.Handle))
        {
            const string unavailable = "請還原遊戲視窗以繼續預覽。";
            if (PreviewPlaceholder.Text != unavailable || !PreviewPlaceholder.IsVisible)
                ShowPreviewPlaceholder(unavailable);
            return;
        }

        var revision = _previewRevision;
        _captureBusy = true;
        try
        {
            var bitmap = await Task.Run(() => GameWindowService.CaptureClient(target.Handle));
            if (_closing || revision != _previewRevision)
                return;

            var previous = PreviewImage.Source as BitmapSource;
            PreviewImage.Source = bitmap;
            PreviewImage.Visibility = Visibility.Visible;
            PreviewTag.Visibility = Visibility.Visible;
            PreviewPlaceholder.Visibility = Visibility.Collapsed;
            if (previous?.PixelWidth != bitmap.PixelWidth || previous?.PixelHeight != bitmap.PixelHeight)
                RenderRecognitionMarkers();
        }
        catch (Exception ex)
        {
            const string captureError = "無法擷取此視窗，請確認遊戲在視窗模式下且未最小化。";
            if (!_closing && revision == _previewRevision
                && (PreviewPlaceholder.Text != captureError || !PreviewPlaceholder.IsVisible))
            {
                ShowPreviewPlaceholder(captureError);
                if (!IsRunning && !_testingRecognition)
                    SetErrorStatus("預覽擷取失敗", BuildErrorDetail(ex));
            }
        }
        finally
        {
            _captureBusy = false;
        }
    }

    private void SetRecognitionMarkers(IReadOnlyList<RecognitionMarker> markers)
    {
        _recognitionMarkers = markers;
        RenderRecognitionMarkers();
    }

    private void PreviewOverlaySizeChanged(object sender, SizeChangedEventArgs e) => RenderRecognitionMarkers();

    private void ClearRecognitionMarkers()
    {
        _recognitionMarkers = Array.Empty<RecognitionMarker>();
        if (PreviewOverlay is not null)
            PreviewOverlay.Children.Clear();
    }

    private void RenderRecognitionMarkers()
    {
        if (PreviewOverlay is null)
            return;

        PreviewOverlay.Children.Clear();
        if (PreviewImage.Source is not BitmapSource source ||
            PreviewOverlay.ActualWidth <= 0 || PreviewOverlay.ActualHeight <= 0)
            return;

        var scale = Math.Min(PreviewOverlay.ActualWidth / source.PixelWidth,
            PreviewOverlay.ActualHeight / source.PixelHeight);
        var displayWidth = source.PixelWidth * scale;
        var displayHeight = source.PixelHeight * scale;
        var offsetX = (PreviewOverlay.ActualWidth - displayWidth) / 2;
        var offsetY = (PreviewOverlay.ActualHeight - displayHeight) / 2;

        foreach (var marker in _recognitionMarkers)
        {
            var left = offsetX + marker.Bounds.X * scale;
            var top = offsetY + marker.Bounds.Y * scale;
            var width = Math.Max(2, marker.Bounds.Width * scale);
            var height = Math.Max(2, marker.Bounds.Height * scale);
            var color = (WpfColor)System.Windows.Media.ColorConverter.ConvertFromString(marker.ColorHex);

            var box = new WpfRectangle
            {
                Width = width,
                Height = height,
                Stroke = new SolidColorBrush(color),
                StrokeThickness = 2,
                Fill = new SolidColorBrush(WpfColor.FromArgb(24, color.R, color.G, color.B))
            };
            Canvas.SetLeft(box, left);
            Canvas.SetTop(box, top);
            PreviewOverlay.Children.Add(box);

            var label = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromArgb(225, color.R, color.G, color.B)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 2, 5, 2),
                Child = new TextBlock
                {
                    Text = marker.Label,
                    Foreground = new SolidColorBrush(WpfColor.FromRgb(12, 25, 18)),
                    FontSize = 10,
                    FontWeight = FontWeights.Bold
                }
            };
            Canvas.SetLeft(label, Math.Max(0, left));
            Canvas.SetTop(label, Math.Max(0, top - 23));
            PreviewOverlay.Children.Add(label);
        }
    }

    private static System.Windows.Rect CreateLifePowerMarker(RecognizedLine line, double width, double height)
    {
        var centerY = line.Bounds.Y + line.Bounds.Height / 2;
        var top = Math.Max(height * 0.16, centerY - height * 0.045);
        var bottom = Math.Min(height * 0.44, centerY + height * 0.045);
        return new System.Windows.Rect(width * 0.065, top, width * 0.31, Math.Max(height * 0.055, bottom - top));
    }

    private void OpenMenuClick(object sender, RoutedEventArgs e)
    {
        if (SelectedWindow is not { } target)
        {
            SetStatus("請先選取遊戲視窗", "選取後可將 C 送到該遊戲視窗。", "#E8C78B");
            return;
        }

        if (!GameWindowService.Focus(target.Handle))
        {
            SetStatus("無法切換至遊戲", "請先確認遊戲視窗沒有最小化，再試一次。", "#E8C78B");
            return;
        }

        try
        {
            GameWindowService.PressC(target.Handle);
            PreviewHelpText.Text = "已在指定遊戲視窗按下 C。接著辨識角色面板中的「生活力」數值卡片。";
            SetStatus("已在遊戲中按下 C", "按「測試辨識」會打開生活力指南並驗證技能清單，不會開始採集。", "#A6E4C1");
        }
        catch (Exception ex)
        {
            SetErrorStatus("無法操作遊戲視窗", BuildErrorDetail(ex));
        }
    }

    private async void TestRecognitionClick(object sender, RoutedEventArgs e)
    {
        if (SelectedWindow is not { } target)
        {
            SetStatus("請先選取遊戲視窗", "辨識與點擊只會作用在清單中選取的遊戲視窗。", "#E8C78B");
            return;
        }
        if (_recognizer is null)
        {
            SetStatus("繁體中文辨識尚未就緒", _recognitionUnavailableReason ?? "Windows OCR 正在初始化，請稍後再試。", "#E8C78B");
            return;
        }

        _testingRecognition = true;
        UpdateRecognitionUi();
        try
        {
            if (!GameWindowService.Focus(target.Handle))
                throw new InvalidOperationException("無法切換至選取的遊戲視窗，請確認它沒有最小化。");

            var inputAtTestStart = _activityMonitor.LastUserInputMilliseconds;
            var lines = await OpenLifeSkillsGuideAsync(target, CancellationToken.None,
                () => HasUserActedSince(inputAtTestStart));
            if (lines is null)
                throw new InvalidOperationException("測試期間偵測到鍵盤或滑鼠操作，已停止辨識。");

            var frame = await Task.Run(() => GameWindowService.CaptureClient(target.Handle));
            var frameLines = await _recognizer.RecognizeAsync(frame, CancellationToken.None);
            var recognized = RecognitionRules.CountRecognizedSkills(frameLines);
            var buttonCount = GameWindowService.FindProceedButtons(frame, frameLines).Count(point => point.HasValue);
            PreviewHelpText.Text = "辨識成功：已在遊戲視窗開啟「生活力指南」。預覽畫面僅供查看。";
            var detail = frame.PixelHeight > frame.PixelWidth
                ? $"已確認直式指南，這一頁找到 {buttonCount} 個可操作項目。自動生活會拖動列表尋找所選技能。"
                : $"已確認指南，文字辨識到 {recognized}/8 種技能，找到 {buttonCount}/8 個卡片按鈕。";
            SetStatus("辨識測試完成", detail, "#A6E4C1");
        }
        catch (Exception ex)
        {
            PreviewHelpText.Text = "辨識未通過，沒有選取任何生活技能。";
            SetErrorStatus("辨識測試未通過", BuildErrorDetail(ex));
        }
        finally
        {
            _testingRecognition = false;
            UpdateRecognitionUi();
        }
    }

    private async void RecognizeLifePowerClick(object sender, RoutedEventArgs e)
    {
        if (!TryBeginSingleRecognition(out var target))
            return;

        _testingRecognition = true;
        ClearRecognitionMarkers();
        UpdateRecognitionUi();
        try
        {
            if (!GameWindowService.Focus(target.Handle))
                throw new InvalidOperationException("無法切換至選取的遊戲視窗，請確認它沒有最小化。");

            var inputAtTestStart = _activityMonitor.LastUserInputMilliseconds;
            var lines = await ReadTargetWindowAsync(target, CancellationToken.None);
            var clientSize = GameWindowService.GetClientSize(target.Handle);
            var lifePowerLine = RecognitionRules.FindLifePowerCardLine(lines, clientSize.Width, clientSize.Height);
            if (lifePowerLine is null)
            {
                GameWindowService.PressC(target.Handle);
                await Task.Delay(2000);
                if (HasUserActedSince(inputAtTestStart))
                    throw new InvalidOperationException("偵測到你的鍵盤或滑鼠操作，已停止辨識。");

                lines = await ReadTargetWindowAsync(target, CancellationToken.None);
                clientSize = GameWindowService.GetClientSize(target.Handle);
                lifePowerLine = RecognitionRules.FindLifePowerCardLine(lines, clientSize.Width, clientSize.Height);
            }

            if (lifePowerLine is null)
                throw new InvalidOperationException("找不到指定區域的「生活力」卡片，請確認角色面板已開啟。");

            SetRecognitionMarkers(new[]
            {
                new RecognitionMarker("生活力", CreateLifePowerMarker(lifePowerLine, clientSize.Width, clientSize.Height), "#A6E4C1")
            });
            PreviewHelpText.Text = "辨識成功：已在預覽畫面框出「生活力」卡片。";
            SetStatus("生活力辨識成功", "綠色框線標記的是指定遊戲視窗中的生活力卡片。", "#A6E4C1");
            await RefreshPreviewAsync();
        }
        catch (Exception ex)
        {
            ClearRecognitionMarkers();
            PreviewHelpText.Text = "生活力辨識未通過，沒有進行其他操作。";
            SetErrorStatus("生活力辨識未通過", BuildErrorDetail(ex));
        }
        finally
        {
            _testingRecognition = false;
            UpdateRecognitionUi();
        }
    }

    private async void RecognizeSkillClick(object sender, RoutedEventArgs e)
    {
        if (!TryBeginSingleRecognition(out var target))
            return;

        _testingRecognition = true;
        ClearRecognitionMarkers();
        UpdateRecognitionUi();
        try
        {
            if (!GameWindowService.Focus(target.Handle))
                throw new InvalidOperationException("無法切換至選取的遊戲視窗，請確認它沒有最小化。");

            var inputAtTestStart = _activityMonitor.LastUserInputMilliseconds;
            var lines = await OpenLifeSkillsGuideAsync(target, CancellationToken.None,
                () => HasUserActedSince(inputAtTestStart));
            if (lines is null)
                throw new InvalidOperationException("偵測到你的鍵盤或滑鼠操作，已停止辨識。");

            var frame = await Task.Run(() => GameWindowService.CaptureClient(target.Handle));
            var frameLines = await _recognizer!.RecognizeAsync(frame, CancellationToken.None);
            var boxes = GameWindowService.FindSkillCardBounds(frame, frameLines);
            var markers = boxes.Select((box, index) => box is { } value
                ? new RecognitionMarker(SkillNames[index], value, index == _selectedSkillIndex ? "#A6E4C1" : "#78B9FF")
                : null)
                .Where(marker => marker is not null)
                .Cast<RecognitionMarker>()
                .ToArray();
            var portrait = frame.PixelHeight > frame.PixelWidth;
            if (portrait ? markers.Length == 0 : markers.Length != SkillNames.Length)
                throw new InvalidOperationException($"生活力指南已確認，但只找到 {markers.Length}/8 個採集項目；已停止，沒有選取技能。");

            SetRecognitionMarkers(markers);
            PreviewHelpText.Text = "已在預覽畫面框出可操作的採集項目。綠色框是目前選取項目。";
            SetStatus("採集項目辨識成功", $"已框出目前畫面可操作的 {markers.Length} 個採集項目。", "#A6E4C1");
            await RefreshPreviewAsync();
        }
        catch (Exception ex)
        {
            ClearRecognitionMarkers();
            PreviewHelpText.Text = "採集項目辨識未通過，沒有選取任何技能。";
            SetErrorStatus("採集項目辨識未通過", BuildErrorDetail(ex));
        }
        finally
        {
            _testingRecognition = false;
            UpdateRecognitionUi();
        }
    }

    private bool TryBeginSingleRecognition(out WindowChoice target)
    {
        target = null!;
        if (SelectedWindow is not { } selected)
        {
            SetStatus("請先選取遊戲視窗", "辨識只會作用在清單中選取的遊戲視窗。", "#E8C78B");
            return false;
        }
        if (_recognizer is null)
        {
            SetStatus("繁體中文辨識尚未就緒", _recognitionUnavailableReason ?? "辨識元件正在初始化，請稍後再試。", "#E8C78B");
            return false;
        }

        target = selected;
        return true;
    }

    private async Task<IReadOnlyList<RecognizedLine>?> OpenLifeSkillsGuideAsync(
        WindowChoice target,
        CancellationToken cancellationToken,
        Func<bool>? shouldStop)
    {
        var lines = await ReadTargetWindowAsync(target, cancellationToken);
        if (await IsLifeSkillsGuideAsync(target, lines, cancellationToken))
            return shouldStop?.Invoke() == true ? null : lines;

        var clientSize = GameWindowService.GetClientSize(target.Handle);
        var lifePowerLine = RecognitionRules.FindLifePowerCardLine(lines, clientSize.Width, clientSize.Height);
        if (lifePowerLine is null)
        {
            // Full-frame OCR can miss the relatively small left-side stat
            // card. Run a second pass on an enlarged crop before pressing C;
            // this also avoids toggling an already-open character panel.
            var enlargedLines = await ReadLifePowerRegionAsync(target, cancellationToken);
            lifePowerLine = RecognitionRules.FindLifePowerCardLine(enlargedLines, clientSize.Width, clientSize.Height);
        }

        if (lifePowerLine is null)
        {
            if (shouldStop?.Invoke() == true)
                return null;
            GameWindowService.PressC(target.Handle);
            await Task.Delay(2000, cancellationToken);

            // The panel animation and PrintWindow capture can settle at
            // slightly different times. Retry full OCR and the enlarged crop
            // several times instead of failing on one intermediate frame.
            for (var attempt = 0; attempt < 3 && lifePowerLine is null; attempt++)
            {
                if (attempt > 0)
                    await Task.Delay(650, cancellationToken);
                if (shouldStop?.Invoke() == true)
                    return null;

                lines = await ReadTargetWindowAsync(target, cancellationToken);
                if (await IsLifeSkillsGuideAsync(target, lines, cancellationToken))
                    return shouldStop?.Invoke() == true ? null : lines;

                clientSize = GameWindowService.GetClientSize(target.Handle);
                lifePowerLine = RecognitionRules.FindLifePowerCardLine(lines, clientSize.Width, clientSize.Height);
                if (lifePowerLine is null)
                {
                    var enlargedLines = await ReadLifePowerRegionAsync(target, cancellationToken);
                    lifePowerLine = RecognitionRules.FindLifePowerCardLine(enlargedLines, clientSize.Width, clientSize.Height);
                }
            }
        }

        if (lifePowerLine is null)
        {
            throw new InvalidOperationException(
                $"在選取的遊戲視窗無法把「生活力」文字與相鄰數值確認為卡片；已停止，沒有猜測點擊位置。" +
                $" 最後擷取尺寸：{clientSize.Width}×{clientSize.Height}，OCR 文字數：{lines.Count}。" +
                $" 可見文字摘要：{RecognitionRules.BuildRecognitionSummary(lines)}");
        }
        if (shouldStop?.Invoke() == true)
            return null;

        var clickPoint = new System.Windows.Point(lifePowerLine.Bounds.X + lifePowerLine.Bounds.Width / 2,
            lifePowerLine.Bounds.Y + lifePowerLine.Bounds.Height / 2);
        GameWindowService.Click(target.Handle, clickPoint);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await Task.Delay(attempt == 0 ? 850 : 500, cancellationToken);
            if (shouldStop?.Invoke() == true)
                return null;

            lines = await ReadTargetWindowAsync(target, cancellationToken);
            if (await IsLifeSkillsGuideAsync(target, lines, cancellationToken))
                return lines;
        }

        throw new InvalidOperationException("點選生活力卡片後，畫面沒有通過生活力指南與技能名稱驗證；已停止，沒有選取技能。");
    }

    private async Task<IReadOnlyList<RecognizedLine>> ReadTargetWindowAsync(WindowChoice target, CancellationToken cancellationToken)
    {
        if (_recognizer is null)
            throw new InvalidOperationException(_recognitionUnavailableReason ?? "繁體中文辨識元件尚未就緒。");
        if (!GameWindowService.IsUsable(target.Handle))
            throw new InvalidOperationException("選取的遊戲視窗已關閉或最小化。");

        var bitmap = await Task.Run(() => GameWindowService.CaptureClient(target.Handle), cancellationToken);
        return await _recognizer.RecognizeAsync(bitmap, cancellationToken);
    }

    private async Task<IReadOnlyList<RecognizedLine>> ReadLifePowerRegionAsync(
        WindowChoice target,
        CancellationToken cancellationToken)
    {
        if (_recognizer is null)
            throw new InvalidOperationException(_recognitionUnavailableReason ?? "繁體中文辨識元件尚未就緒。");

        var frame = await Task.Run(() => GameWindowService.CaptureClient(target.Handle), cancellationToken);
        var cropLeft = Math.Clamp((int)Math.Round(frame.PixelWidth * 0.03), 0, Math.Max(0, frame.PixelWidth - 1));
        var portrait = frame.PixelHeight > frame.PixelWidth;
        var cropTop = Math.Clamp((int)Math.Round(frame.PixelHeight * (portrait ? 0.62 : 0.10)), 0, Math.Max(0, frame.PixelHeight - 1));
        var cropWidth = Math.Clamp((int)Math.Round(frame.PixelWidth * 0.55), 1, frame.PixelWidth - cropLeft);
        var cropHeight = Math.Clamp((int)Math.Round(frame.PixelHeight * (portrait ? 0.30 : 0.55)), 1, frame.PixelHeight - cropTop);
        var crop = new CroppedBitmap(frame, new Int32Rect(cropLeft, cropTop, cropWidth, cropHeight));
        crop.Freeze();
        var scaled = new TransformedBitmap(crop, new ScaleTransform(2, 2));
        scaled.Freeze();

        var regionLines = await _recognizer.RecognizeAsync(scaled, cancellationToken);
        return regionLines.Select(line => line with
        {
            Bounds = new System.Windows.Rect(
                cropLeft + line.Bounds.X / 2,
                cropTop + line.Bounds.Y / 2,
                line.Bounds.Width / 2,
                line.Bounds.Height / 2)
        }).ToArray();
    }

    private async Task<bool> IsLifeSkillsGuideAsync(
        WindowChoice target,
        IReadOnlyList<RecognizedLine> lines,
        CancellationToken cancellationToken)
    {
        var size = GameWindowService.GetClientSize(target.Handle);
        if (size.Height > size.Width)
            return PortraitLifeGuide.IsVisible(lines, (int)size.Width, (int)size.Height);

        if (RecognitionRules.IsLifeSkillsGuide(lines))
            return true;

        // If the guide title is missed, confirm all supported skill labels against
        // their own buttons in one fresh frame, including guides with extra rows.
        if (_recognizer is null)
            return false;
        var frame = await Task.Run(() => GameWindowService.CaptureClient(target.Handle), cancellationToken);
        var frameLines = await _recognizer.RecognizeAsync(frame, cancellationToken);
        return GameWindowService.FindProceedButtons(frame, frameLines).Count(point => point.HasValue) == SkillNames.Length;
    }

    private void SkillSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (sender is WpfRadioButton { IsChecked: true, Tag: string tag } && int.TryParse(tag, out var index))
        {
            _selectedSkillIndex = index;
            _settings.SelectedSkillIndex = index;
            SaveSettings();
            UpdateRecognitionUi();
        }
    }

    private void EditStartHotkeyClick(object sender, RoutedEventArgs e) => BeginHotkeyCapture(HotkeyCaptureTarget.Start);

    private void EditStopHotkeyClick(object sender, RoutedEventArgs e) => BeginHotkeyCapture(HotkeyCaptureTarget.Stop);

    private void BeginHotkeyCapture(HotkeyCaptureTarget target)
    {
        if (IsRunning)
            return;

        _hotkeyCaptureTarget = target;
        var name = target == HotkeyCaptureTarget.Start ? "開始" : "關閉";
        UpdateRecognitionUi();
        SetStatus("等待設定快捷鍵", $"請按下新的{name}按鍵；按 Esc 可取消設定。", "#E8C78B");
        Focus();
    }

    private void WindowPreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (_hotkeyCaptureTarget == HotkeyCaptureTarget.None)
            return;

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            CancelHotkeyCapture();
            return;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (!IsUsableHotkey(virtualKey))
        {
            SetStatus("按鍵無法使用", "請選擇一般鍵盤按鍵；Esc 保留作為緊急暫停。", "#E8C78B");
            return;
        }

        var otherHotkey = _hotkeyCaptureTarget == HotkeyCaptureTarget.Start
            ? _settings.StopHotkeyVirtualKey
            : _settings.StartHotkeyVirtualKey;
        if (virtualKey == otherHotkey)
        {
            var otherName = _hotkeyCaptureTarget == HotkeyCaptureTarget.Start ? "關閉" : "開始";
            SetStatus("按鍵已被使用", $"這個按鍵目前是「{otherName}」快捷鍵，請換一個按鍵。", "#E8C78B");
            return;
        }

        if (_hotkeyCaptureTarget == HotkeyCaptureTarget.Start)
            _settings.StartHotkeyVirtualKey = virtualKey;
        else
            _settings.StopHotkeyVirtualKey = virtualKey;

        _activityMonitor.ConfigureHotkeys(_settings.StartHotkeyVirtualKey, _settings.StopHotkeyVirtualKey);
        SaveSettings();
        var name = _hotkeyCaptureTarget == HotkeyCaptureTarget.Start ? "開始" : "關閉";
        _hotkeyCaptureTarget = HotkeyCaptureTarget.None;
        UpdateHotkeyLabels();
        UpdateRecognitionUi();
        SetStatus("快捷鍵已更新", $"「{name}」快捷鍵設為 {FormatHotkey(virtualKey)}。", "#A6E4C1");
    }

    private void CancelHotkeyCapture()
    {
        _hotkeyCaptureTarget = HotkeyCaptureTarget.None;
        UpdateRecognitionUi();
        SetStatus("已取消設定", "快捷鍵維持原設定。", "#92A198");
    }

    private void UserHotkeyPressed(uint virtualKey)
    {
        if (_closing)
            return;

        _ = Dispatcher.BeginInvoke(() =>
        {
            if (_hotkeyCaptureTarget != HotkeyCaptureTarget.None)
                return;

            if (virtualKey == (uint)_settings.StopHotkeyVirtualKey)
            {
                if (IsRunning)
                    PauseAutomation();
                return;
            }

            if (virtualKey == (uint)_settings.StartHotkeyVirtualKey && !IsRunning)
            {
                if (CanStart())
                    StartClick(StartButton, new RoutedEventArgs());
                else
                    SetStatus("尚未準備完成", "請先選取遊戲視窗並等待辨識元件就緒。", "#E8C78B");
            }
        });
    }

    private void UpdateHotkeyLabels()
    {
        if (StartHotkeyButton is null || StopHotkeyButton is null || SettingsStartHotkeyButton is null || SettingsStopHotkeyButton is null)
            return;
        StartHotkeyButton.Content = FormatHotkey(_settings.StartHotkeyVirtualKey);
        StopHotkeyButton.Content = FormatHotkey(_settings.StopHotkeyVirtualKey);
        SettingsStartHotkeyButton.Content = FormatHotkey(_settings.StartHotkeyVirtualKey);
        SettingsStopHotkeyButton.Content = FormatHotkey(_settings.StopHotkeyVirtualKey);
    }

    private static bool IsUsableHotkey(int virtualKey) => AutomationSettingsStore.IsUsableHotkey(virtualKey);

    private static string FormatHotkey(int virtualKey) => virtualKey switch
    {
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x20 => "Space",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x2D => "Insert",
        0x2E => "Delete",
        >= 0x30 and <= 0x39 => ((char)virtualKey).ToString(),
        >= 0x41 and <= 0x5A => ((char)virtualKey).ToString(),
        >= 0x70 and <= 0x7B => $"F{virtualKey - 0x6F}",
        _ => KeyInterop.KeyFromVirtualKey(virtualKey).ToString()
    };

    private async void StartClick(object sender, RoutedEventArgs e)
    {
        if (!CanStart())
            return;

        SaveSettings();
        _lastDebugDetails = null;
        CopyDebugButton.IsEnabled = false;
        var cts = new CancellationTokenSource();
        _runCancellation = cts;
        _activeHistoryEntry = ActivityHistoryEntry.Start(
            "life",
            "自動生活",
            SkillNames[_selectedSkillIndex],
            SelectedWindow?.Title ?? "未指定視窗");
        _automationStage = "初始化自動流程";
        SetRunningUi(true);
        SetStatus("閒置中", $"鍵鼠停止操作 {AutomationOrchestrator.InputStabilitySeconds} 秒且指南針穩定後，執行「{SkillNames[_selectedSkillIndex]}」。", "#A6E4C1");

        var runFailed = false;
        string? stopReason = null;
        try
        {
            stopReason = await RunAutomationAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Pause is a normal end to the loop.
        }
        catch (Exception ex)
        {
            runFailed = true;
            SetErrorStatus("自動操作發生問題", BuildAutomationErrorDetail(ex));
        }
        finally
        {
            if (ReferenceEquals(_runCancellation, cts))
            {
                _runCancellation = null;
                SetRunningUi(false);
                if (!_closing && !runFailed && stopReason is null)
                    SetStatus("已暫停", "按「開始自動生活」即可再次啟動。按 Esc 也能緊急暫停。", "#92A198");
            }
            CompleteActiveHistory(
                runFailed ? "失敗" : stopReason is null ? "已暫停" : "缺少道具",
                runFailed ? _automationStage : stopReason ?? "使用者停止或暫停流程。");
            cts.Dispose();
        }
    }

    private Task<string> RunAutomationAsync(CancellationToken cancellationToken)
    {
        var target = SelectedWindow ?? throw new InvalidOperationException("請先選取遊戲視窗。");
        if (_recognizer is null)
            throw new InvalidOperationException(_recognitionUnavailableReason ?? "繁體中文辨識元件尚未就緒。");

        var orchestrator = new AutomationOrchestrator(
            target,
            _selectedSkillIndex,
            () => _activityMonitor.LastUserInputMilliseconds,
            OpenLifeSkillsGuideAsync,
            HasUserActedSince,
            stage => _automationStage = stage,
            SetRunState,
            exception => SetErrorStatus("無法切換至遊戲視窗", BuildAutomationErrorDetail(exception)),
            _recognizer.RecognizeAsync,
            onSkillChanged: nextSkillIndex =>
            {
                var nextSkill = SkillNames[nextSkillIndex];
                CompleteActiveHistory("缺少道具", $"切換至「{nextSkill}」。");
                _activeHistoryEntry = ActivityHistoryEntry.Start("life", "自動生活", nextSkill, target.Title);
            },
            shouldContinueAfterMissingItems: () => _settings.AutoContinueWork,
            shouldCleanBackpack: () => _settings.AutoCleanBackpack);

        return orchestrator.RunAsync(cancellationToken);
    }

    private string BuildAutomationErrorDetail(Exception exception)
    {
        var skill = _activeHistoryEntry?.SkillName ?? (_selectedSkillIndex >= 0 && _selectedSkillIndex < SkillNames.Length
            ? SkillNames[_selectedSkillIndex]
            : "未指定");
        var window = SelectedWindow?.Title ?? "未指定";
        var cause = exception.Message.Trim();
        var suggestion = _automationStage switch
        {
            "搜尋遊戲畫面中的指南針或工作圖案" => "請確認遊戲視窗仍可見、沒有最小化，且指南針或工作圖案沒有被其他視窗遮住。",
            "辨識生活力指南" => "請確認遊戲畫面已穩定，並重新選取遊戲視窗後再試。",
            "定位所選採集項目" => "請確認生活力指南仍顯示八個採集項目，且遊戲視窗比例沒有在執行中改變。",
            "拖動直式採集列表" => "請確認生活力指南顯示的是採集列表，並讓遊戲視窗完整顯示在螢幕內。",
            "等待遊戲確認視窗" => "請確認點擊進行後確實出現確認視窗；若版面改變，請重新辨識採集項目。",
            "確認十次採集" => "請確認確認按鈕仍在畫面中，並重新開始自動流程。",
            "取消缺少道具提示" => "請關閉缺少道具提示，再重新開始自動流程。",
            "清理背包" => "請查看遊戲的背包重量與整理狀態後再繼續。",
            "切換至指定遊戲視窗" => "請將遊戲視窗恢復、保持可見，並重新選取指定視窗。",
            _ => "請重新選取遊戲視窗後再試；若再次發生，保留這段錯誤訊息。"
        };

        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "未知";
        var handle = SelectedWindow is { } selected ? $"0x{selected.Handle.ToInt64():X}" : "未指定";
        return $"時間：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}\n" +
               $"助手版本：{version}\n" +
               $"階段：{_automationStage}\n技能：{skill}\n" +
               $"指定視窗：{window}\n視窗 Handle：{handle}\n" +
               $"原因：{cause}\n建議：{suggestion}\n\n" +
               $"例外完整堆疊：\n{exception}";
    }

    private string BuildErrorDetail(Exception exception)
    {
        var window = SelectedWindow;
        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "未知";
        var handle = window is null ? "未指定" : $"0x{window.Handle.ToInt64():X}";
        return $"時間：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}\n" +
               $"助手版本：{version}\n" +
               $"階段：{_automationStage}\n" +
               $"指定視窗：{window?.Title ?? "未指定"}\n" +
               $"視窗 Handle：{handle}\n" +
               $"原因：{exception.Message.Trim()}\n\n" +
               $"例外完整堆疊：\n{exception}";
    }

    private void SetErrorStatus(string title, string detail)
    {
        _lastDebugDetails = $"【{title}】\n{detail}";
        CopyDebugButton.IsEnabled = true;
        SetStatus(title, detail, "#E8C78B");
    }

    private void CompleteActiveHistory(string outcome, string detail)
    {
        if (_activeHistoryEntry is not { } entry)
            return;

        entry.Complete(outcome, detail);
        _ = _historyStore.Append(entry);
        _activeHistoryEntry = null;
        if (HistoryPanel.Visibility == Visibility.Visible)
            RefreshHistoryView();
    }

    private void CopyDebugClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_lastDebugDetails))
            return;

        try
        {
            System.Windows.Clipboard.SetText(_lastDebugDetails);
            RunDetailText.Text = "完整診斷資訊已複製到剪貼簿，可直接貼到訊息中。";
        }
        catch (Exception exception)
        {
            RunDetailText.Text = $"複製診斷失敗：{exception.Message}";
        }
    }

    private void KoFiClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://ko-fi.com/kai1120")
            {
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            SetErrorStatus("無法開啟 Ko-fi", BuildErrorDetail(exception));
        }
    }

    private bool HasUserActedSince(long timestamp) => _activityMonitor.LastUserInputMilliseconds > timestamp + 5;

    private void PauseClick(object sender, RoutedEventArgs e) => PauseAutomation();

    private void PauseAutomation()
    {
        if (_runCancellation is null)
            return;
        StopButton.IsEnabled = false;
        SetRunState("正在暫停…", "停止後不會再送出新的遊戲操作。", "#92A198");
        _runCancellation.Cancel();
    }

    private void OnEmergencyStop()
    {
        if (_closing || !Dispatcher.CheckAccess())
        {
            if (!_closing)
                Dispatcher.BeginInvoke(PauseAutomation);
            return;
        }
        PauseAutomation();
    }

    private void SetRunningUi(bool running)
    {
        StopButton.IsEnabled = running;
        UpdateRecognitionUi();
    }

    private void UpdateRecognitionUi()
    {
        var busy = IsRunning || _testingRecognition || _resizingGameWindow;
        var editingHotkey = _hotkeyCaptureTarget != HotkeyCaptureTarget.None;
        RecognitionStatusText.Text = _recognizer is not null
            ? SelectedWindow is null ? "辨識就緒 · 等待自動偵測遊戲視窗" : "辨識就緒 · 預覽僅供查看"
            : _recognitionUnavailableReason ?? "正在載入繁體中文辨識…";
        SkillTargetHelpText.Text = _recognizer is not null
            ? "先確認指南，再找該卡片的綠色「進行」按鈕"
            : "需要 Windows 繁體中文 OCR 元件";
        SettingsStoragePathText.Text = $"設定檔：{AutomationSettingsStore.DefaultPath}";
        UpdateOcrAccelerationStatus();
        TestRecognitionButton.IsEnabled = !busy && SelectedWindow is not null && _recognizer is not null;
        RecognizeLifePowerButton.IsEnabled = !busy && SelectedWindow is not null && _recognizer is not null;
        RecognizeSkillButton.IsEnabled = !busy && SelectedWindow is not null && _recognizer is not null;
        StartHotkeyButton.IsEnabled = !busy && !editingHotkey;
        StopHotkeyButton.IsEnabled = !busy && !editingHotkey;
        SettingsStartHotkeyButton.IsEnabled = !busy && !editingHotkey;
        SettingsStopHotkeyButton.IsEnabled = !busy && !editingHotkey;
        StartButton.IsEnabled = !busy && CanStart();
        StartButton.ToolTip = IsRunning ? "生活助手執行中。"
            : _testingRecognition ? "請等待目前的辨識完成。"
            : _resizingGameWindow ? "請等待遊戲視窗尺寸調整完成。"
            : SelectedWindow is null ? "等待自動偵測遊戲視窗，也可手動選取。"
            : !GameWindowService.IsUsable(SelectedWindow.Handle) ? "請還原遊戲視窗，確認遊戲未關閉或最小化。"
            : _recognizer is null ? _recognitionUnavailableReason ?? "正在載入辨識元件，請稍候。"
            : "開始執行所選的生活技能。";
        ToolTipService.SetShowOnDisabled(StartButton, true);
        WindowComboBox.IsEnabled = !busy;
        WindowSizePresets.IsEnabled = !busy && SelectedWindow is { } target && WindowSelectionPolicy.IsGameWindow(target);
        RefreshWindowsButton.IsEnabled = !busy;
        foreach (var item in GetSkillButtons())
            item.IsEnabled = !busy;
        UpdateHomeSessionSummary();
    }

    private void OcrAccelerationSettingChanged(object sender, RoutedEventArgs e)
    {
        _settings.EnableOcrHardwareAcceleration = OcrHardwareAccelerationCheckBox.IsChecked == true;
        SaveSettings();
        UpdateOcrAccelerationStatus();
    }

    private void UpdateOcrAccelerationStatus()
    {
        var current = _recognizer switch
        {
            { UsingGpu: true } => "目前使用 GPU 加速",
            { GpuRequested: true } => "GPU 加速不可用，目前使用 CPU",
            not null => "目前使用 CPU",
            _ when _recognitionUnavailableReason is not null => "文字辨識元件無法載入",
            _ => "正在載入文字辨識"
        };
        OcrAccelerationStatusText.Text = _settings.EnableOcrHardwareAcceleration == _useGpuAtStartup
            ? current
            : $"{current}。重新開啟助手後套用新設定。";
    }

    private bool CanStart() => !_resizingGameWindow && SelectedWindow is { } target
                               && GameWindowService.IsUsable(target.Handle)
                               && _recognizer is not null;

    private void SetStatus(string title, string detail, string colorHex)
    {
        SetRunState(title, detail, colorHex);
    }

    private void SetRunState(string title, string detail, string colorHex)
    {
        HeaderStatusText.Text = title;
        RunStatusText.Text = title;
        RunDetailText.Text = detail;
        HomeStatusTitle.Text = title;
        HomeStatusDetail.Text = detail;
        UpdateHomeSessionSummary();
        var color = (WpfColor)System.Windows.Media.ColorConverter.ConvertFromString(colorHex);
        var accent = new SolidColorBrush(color);
        var softAccent = new SolidColorBrush(WpfColor.FromArgb(42, color.R, color.G, color.B));
        var borderAccent = new SolidColorBrush(WpfColor.FromArgb(150, color.R, color.G, color.B));
        RunStateCard.BorderBrush = borderAccent;
        RunStateCard.Background = softAccent;
        RunStateIconFrame.Background = softAccent;
        RunStateIconFrame.BorderBrush = borderAccent;
        RunStateIcon.Foreground = accent;
        RunStatusText.Foreground = accent;
        StatusDot.Fill = accent;
        RunStateIcon.Text = title.Contains("工作", StringComparison.Ordinal)
            ? "●"
            : title.Contains("閒置", StringComparison.Ordinal) || title.Contains("準備", StringComparison.Ordinal)
                ? "○"
                : title.Contains("暫停", StringComparison.Ordinal)
                    ? "Ⅱ"
                    : title.Contains("確認", StringComparison.Ordinal) || title.Contains("等待", StringComparison.Ordinal)
                        ? "◌"
                        : "•";
    }

    private void UpdateHomeSessionSummary()
    {
        if (HomeSessionText is null)
            return;

        var session = SelectedWindow;
        HomeSessionText.Text = session is null ? "等待偵測遊戲視窗" : session.DisplayName;
        HomeSessionText.ToolTip = session?.Title ?? "等待偵測遊戲視窗";
    }

    private void SaveSettings()
    {
        _ = AutomationSettingsStore.Save(_settings, _selectedSkillIndex);
    }

    private IEnumerable<WpfRadioButton> GetSkillButtons() => Enumerable.Range(0, SkillNames.Length)
        .Select(i => (WpfRadioButton)FindName($"Skill{i}")!);

    private void WindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        _windowScanTimer.Stop();
        GuideWebView.Dispose();
        _runCancellation?.Cancel();
        CompleteActiveHistory("已關閉", "程式關閉時結束活動。");
        _previewTimer.Stop();
        _activityMonitor.HotkeyPressed -= UserHotkeyPressed;
        _activityMonitor.Dispose();
        _recognizer?.Dispose();
        SaveSettings();
    }

    private void ApplyDarkTitleBar()
    {
        var handle = new WindowInteropHelper(this).Handle;
        uint captionColor = 0x00141711;
        uint textColor = 0x00F1F5F1;
        uint borderColor = 0x0032392C;
        var darkMode = 1;
        if (DwmSetWindowAttribute(handle, 35, ref captionColor, sizeof(uint)) < 0)
            _ = DwmSetWindowAttribute(handle, 20, ref darkMode, sizeof(int));
        _ = DwmSetWindowAttribute(handle, 36, ref textColor, sizeof(uint));
        _ = DwmSetWindowAttribute(handle, 34, ref borderColor, sizeof(uint));
    }

    private sealed record RecognitionMarker(string Label, System.Windows.Rect Bounds, string ColorHex);

    private enum HotkeyCaptureTarget
    {
        None,
        Start,
        Stop
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, uint attribute, ref uint value, uint valueSize);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, uint attribute, ref int value, uint valueSize);

}
