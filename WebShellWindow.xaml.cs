using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using HeroTweaker.Core.Models;
using Microsoft.Web.WebView2.Core;
using HeroTweaker.ViewModels;
using HeroTweaker.Core.Services;
using MessageBox = HeroTweaker.Core.Services.HeroDialog;

namespace HeroTweaker;

public partial class WebShellWindow : Window
{
    private const string VirtualHost = "herotweaker.local";
    private readonly MainViewModel _viewModel;
    private IReadOnlyList<BenchmarkRunningProcess> _benchmarkProcesses = Array.Empty<BenchmarkRunningProcess>();
    private int? _selectedBenchmarkProcessId;
    private readonly List<BenchmarkTelemetrySample> _benchmarkLiveSamples = new();
    private IReadOnlyList<UwpPackageModel> _uwpPackages = Array.Empty<UwpPackageModel>();
    private IReadOnlyList<UwpPackageService.StoreCandidate> _storeCandidates = Array.Empty<UwpPackageService.StoreCandidate>();
    private IReadOnlyList<UwpResidueModel> _uwpResidues = Array.Empty<UwpResidueModel>();
    private string? _uwpResiduePackageName;
    private UwpPackageModel? _uwpResidueSource;
    private BitLockerStatusModel? _bitLockerStatus;
    private bool _bitLockerBusy;
    private bool _bitLockerRefreshing;
    private bool _bitLockerMonitoringStarted;
    private DateTime _bitLockerMonitoringStartedAt;
    private bool _safeModeBusy;
    private IReadOnlyList<ExperimentalMouseControllerModel> _experimentalMouseControllers = Array.Empty<ExperimentalMouseControllerModel>();
    private string? _selectedExperimentalMouseId;
    private bool _experimentalMouseBusy;
    private bool _storeSearchBusy;
    private bool _storeInstallBusy;
    private bool _uwpBusy;
    private int _toastSequence;
    private CancellationTokenSource? _benchmarkAutoTrackCts;
    private CancellationTokenSource? _benchmarkCaptureCts;
    private volatile bool _benchmarkAutoFocusLost;
    private bool _benchmarkAutoTracking;
    private bool _benchmarkSelectingForeground;
    private string _benchmarkAutoStatus = "Автослежение выключено.";
    private bool _webViewInitialized;
    private bool _initializationStarted;
    private bool _webViewEventsAttached;
    private bool _webContentReady;
    private bool _webViewLoadFailed;
    private bool _revealPending;
    private bool _webViewInitializing;
    private CoreWebView2Environment? _webViewEnvironment;
    private ulong _mainNavigationId;
    private System.Windows.Threading.DispatcherTimer? _bootstrapFallbackTimer;
    private bool _updatePatchQueued;

    public WebShellWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        _viewModel.NotificationRaised += (message, kind) => Dispatcher.BeginInvoke(new Action(() => SendToast(message, kind)));
        _viewModel.DriverStateChanged += () => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(SendDriversPatch));
        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(MainViewModel.IsTweakApplying)
                or nameof(MainViewModel.TweakApplyStatus)
                or nameof(MainViewModel.TweakApplyTone)
                or nameof(MainViewModel.TweakApplyProgress)
                or nameof(MainViewModel.TweakApplyDone)
                or nameof(MainViewModel.TweakApplyTotal)
                or nameof(MainViewModel.IsGlobalBusy)
                or nameof(MainViewModel.StatusMessage)
                or nameof(MainViewModel.ProgressValue)
                or nameof(MainViewModel.IsProgressIndeterminate))
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(SendApplyProgress));
            }
            if (args.PropertyName == nameof(MainViewModel.IsGlobalBusy))
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(SendSnapshot));
            }
            if (args.PropertyName is nameof(MainViewModel.IsDiskScanning)
                or nameof(MainViewModel.DiskCacheFormatted)
                or nameof(MainViewModel.IsDiskCacheEnabled)
                or nameof(MainViewModel.IsScanningCleanable)
                or nameof(MainViewModel.CleanupOperationText)
                or nameof(MainViewModel.RegistryReport)
                or nameof(MainViewModel.IsRegistryScanning)
                or nameof(MainViewModel.IsRegistryCleaning)
                or nameof(MainViewModel.RegistryOperationText)
                or nameof(MainViewModel.RegistryStatus)
                or nameof(MainViewModel.RegistrySelectedCount))
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(SendSnapshot));
            }
            if (args.PropertyName is nameof(MainViewModel.BenchmarkSpikeDiagnosis)
                or nameof(MainViewModel.IsSpikeDiagnosisRunning)
                or nameof(MainViewModel.SpikeDiagnosisStatus))
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(SendSnapshot));
            }
            if (args.PropertyName is nameof(MainViewModel.IsAppsRefreshing)
                or nameof(MainViewModel.SelectedUninstallCount)
                or nameof(MainViewModel.SelectedLeftoverCount)
                or nameof(MainViewModel.HasAppLeftovers)
                or nameof(MainViewModel.RecentlyRemovedAppCount)
                or nameof(MainViewModel.RecentlyRemovedAppNames))
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(SendSnapshot));
            }
            if (args.PropertyName is nameof(MainViewModel.UpdateStatus)
                or nameof(MainViewModel.UpdateProgress)
                or nameof(MainViewModel.UpdateActionText)
                or nameof(MainViewModel.IsUpdateChecking)
                or nameof(MainViewModel.IsUpdateInstalling)
                or nameof(MainViewModel.HasUpdateAvailable)
                or nameof(MainViewModel.CanInstallUpdate)
                or nameof(MainViewModel.ReleaseNotes)
                or nameof(MainViewModel.SkippedVersionTag)
                or nameof(MainViewModel.IsPreviousReleaseChecking)
                or nameof(MainViewModel.PreviousVersionStatus)
                or nameof(MainViewModel.PreviousVersionTag)
                or nameof(MainViewModel.PreviousVersionNotes)
                or nameof(MainViewModel.CanInstallPreviousUpdate)
                or nameof(MainViewModel.ReleaseHistoryStatus)
                or nameof(MainViewModel.IsReleaseHistoryLoading)
                or nameof(MainViewModel.ReleaseHistory))
            {
                QueueUpdateStatePatch();
            }
        };
        Title = $"HeroTweaker v{_viewModel.AppVersionDisplay}";
        DataContext = _viewModel;
        Loaded += async (_, _) =>
        {
            await InitializeWebViewAsync();
            var updateError = SelfUpdateService.TakePendingUpdateError();
            if (!string.IsNullOrWhiteSpace(updateError))
                MessageBox.Show(updateError, "Обновление не завершено", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        Closed += (_, _) =>
        {
            _benchmarkAutoTrackCts?.Cancel();
            _benchmarkCaptureCts?.Cancel();
            _bootstrapFallbackTimer?.Stop();
            _webViewInitialized = false;
            AppWebView.Dispose();
        };
    }

    private string UiDirectory
    {
        get
        {
            var alternative = Path.Combine(AppContext.BaseDirectory, "ui-v2");
            if (File.Exists(Path.Combine(alternative, "index.html"))) return alternative;
            return Path.Combine(AppContext.BaseDirectory, "ui-dist");
        }
    }

    private async Task InitializeWebViewAsync()
    {
        if (_webViewInitializing) return;
        _webViewInitializing = true;
        try
        {
            await InitializeWebViewCoreAsync();
        }
        finally
        {
            _webViewInitializing = false;
        }
    }

    private async Task InitializeWebViewCoreAsync()
    {
        _bootstrapFallbackTimer?.Stop();
        _webContentReady = false;
        _webViewLoadFailed = false;
        _revealPending = false;
        BootstrapPanel.Visibility = Visibility.Visible;
        BootstrapPanel.Opacity = 1;
        BootstrapCard.Opacity = 0;
        BootstrapCardTransform.Y = 10;
        BootstrapPulseTransform.X = -132;
        StartBootstrapAnimations();
        WebViewFailurePanel.Visibility = Visibility.Collapsed;
        AppWebView.Visibility = Visibility.Hidden;
        try
        {
            var indexFile = Path.Combine(UiDirectory, "index.html");
            var assetsDirectory = Path.Combine(UiDirectory, "assets");
            if (!Directory.Exists(assetsDirectory) || !File.Exists(indexFile))
                throw new DirectoryNotFoundException($"Не найдены файлы интерфейса: {UiDirectory}");

            var referencedAssets = System.Text.RegularExpressions.Regex.Matches(
                File.ReadAllText(indexFile),
                "(?:src|href)=\"(?<path>(?:\\./|/)?assets/[^\"]+)\"");
            if (referencedAssets.Count == 0 || referencedAssets.Cast<System.Text.RegularExpressions.Match>().Any(match =>
            {
                var relative = match.Groups["path"].Value.TrimStart('/');
                if (relative.StartsWith("./", StringComparison.Ordinal)) relative = relative.Substring(2);
                return !File.Exists(Path.Combine(UiDirectory, relative.Replace('/', Path.DirectorySeparatorChar)));
            }))
                throw new DirectoryNotFoundException($"Файлы интерфейса неполные: {UiDirectory}");

            if (!WebView2RuntimeInstaller.TryGetInstalledVersion(out var runtimeVersion))
            {
                BootstrapStatus.Text = "Microsoft Edge WebView2 Runtime не найден. Он нужен для работы интерфейса.";
                var answer = MessageBox.Show(
                    "Для запуска нового интерфейса требуется Microsoft Edge WebView2 Runtime.\n\n" +
                    "Установить официальный Evergreen Runtime от Microsoft сейчас? Будет загружен небольшой установщик, проверена его подпись Microsoft и запущена тихая установка.",
                    "Требуется WebView2 Runtime",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information,
                    MessageBoxResult.No);

                if (answer != MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/") { UseShellExecute = true });
                    Close();
                    return;
                }

                var progress = new Progress<string>(text => BootstrapStatus.Text = text);
                await WebView2RuntimeInstaller.InstallEvergreenRuntimeAsync(progress);
                BootstrapStatus.Text = "WebView2 Runtime установлен. Запускаю интерфейс…";
            }
            else
            {
                BootstrapStatus.Text = $"WebView2 Runtime {runtimeVersion} найден. Запускаю интерфейс…";
            }

            var userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "WebView2");
            Directory.CreateDirectory(userData);

            CoreWebView2? core = AppWebView.CoreWebView2;
            if (core == null)
            {
                _webViewEnvironment ??= await CoreWebView2Environment.CreateAsync(userDataFolder: userData);
                try
                {
                    await AppWebView.EnsureCoreWebView2Async(_webViewEnvironment);
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("already initialized", StringComparison.OrdinalIgnoreCase))
                {
                    // A retry must reuse the already initialized WebView2 instead of
                    // trying to attach a second CoreWebView2Environment.
                    core = AppWebView.CoreWebView2;
                    if (core == null) throw;
                }
                core ??= AppWebView.CoreWebView2;
            }
            if (core == null) throw new InvalidOperationException("WebView2 не инициализирован.");

            core.SetVirtualHostNameToFolderMapping(VirtualHost, UiDirectory, CoreWebView2HostResourceAccessKind.DenyCors);
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
#if !DEBUG
            core.Settings.AreDevToolsEnabled = false;
#endif
            if (!_webViewEventsAttached)
            {
                core.NavigationStarting += OnNavigationStarting;
                core.NavigationCompleted += OnNavigationCompleted;
                core.WebMessageReceived += OnWebMessageReceived;
                _webViewEventsAttached = true;
            }
            _webViewInitialized = true;
            try { await core.CallDevToolsProtocolMethodAsync("Network.clearBrowserCache", "{}"); } catch { }
            var cacheKey = Uri.EscapeDataString(_viewModel.AppVersionDisplay ?? string.Empty);
            AppWebView.Visibility = Visibility.Hidden;
            core.Navigate($"https://{VirtualHost}/index.html?v={cacheKey}");

            if (!_initializationStarted)
            {
                _initializationStarted = true;
                _ = _viewModel.StartInitializationAsync();
            }
        }
        catch (Exception ex)
        {
            _bootstrapFallbackTimer?.Stop();
            StopBootstrapAnimations();
            _webContentReady = false;
            _webViewLoadFailed = true;
            AppWebView.Visibility = Visibility.Collapsed;
            BootstrapPanel.Visibility = Visibility.Collapsed;
            WebViewFailureMessage.Text = ex.Message + Environment.NewLine + Environment.NewLine +
                "Повтори запуск. Если ошибка сохраняется, проверь установку Microsoft Edge WebView2 Runtime или перезапусти HeroTweaker.";
            WebViewFailurePanel.Visibility = Visibility.Visible;
        }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Host, VirtualHost, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            return;
        }
        _mainNavigationId = e.NavigationId;
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.NavigationId != _mainNavigationId) return;
        if (!e.IsSuccess)
        {
            if (_webContentReady) return;
            _webViewLoadFailed = true;
            _bootstrapFallbackTimer?.Stop();
            StopBootstrapAnimations();
            AppWebView.Visibility = Visibility.Collapsed;
            BootstrapPanel.Visibility = Visibility.Collapsed;
            WebViewFailureMessage.Text = $"Не удалось загрузить интерфейс HeroTweaker (код WebView2: {e.WebErrorStatus}). Повтори запуск или проверь файлы ui-dist.";
            WebViewFailurePanel.Visibility = Visibility.Visible;
            return;
        }

        // Keep the loading overlay until the WebView2 compositor actually paints
        // the interface. React's "ready" message fires before first paint in WebView2.
        _bootstrapFallbackTimer?.Stop();
        _bootstrapFallbackTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(900)
        };
        _bootstrapFallbackTimer.Tick += (_, _) =>
        {
            _bootstrapFallbackTimer?.Stop();
            _ = RevealWebInterfaceWhenReadyAsync();
        };
        _bootstrapFallbackTimer.Start();
    }

    private async Task RevealWebInterfaceWhenReadyAsync()
    {
        if (_webContentReady || _revealPending || !_webViewInitialized || _webViewLoadFailed) return;
        _revealPending = true;
        _bootstrapFallbackTimer?.Stop();
        var captureFailures = 0;
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!_webContentReady && !_webViewLoadFailed && _webViewInitialized && DateTime.UtcNow < deadline)
            {
                var hasVisibleContent = false;
                try
                {
                    using var stream = new MemoryStream();
                    await AppWebView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
                    stream.Position = 0;
                    hasVisibleContent = HasVisibleWebContent(stream);
                    captureFailures = 0;
                }
                catch
                {
                    captureFailures++;
                    if (captureFailures >= 3) break;
                }

                if (hasVisibleContent) break;
                await Task.Delay(90);
            }
        }
        finally
        {
            _revealPending = false;
            if (!_webViewLoadFailed) RevealWebInterface();
        }
    }

    private static bool HasVisibleWebContent(Stream pngStream)
    {
        try
        {
            pngStream.Position = 0;
            var decoder = new System.Windows.Media.Imaging.PngBitmapDecoder(
                pngStream,
                System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return false;

            var frame = decoder.Frames[0];
            var width = frame.PixelWidth;
            var height = frame.PixelHeight;
            if (width <= 0 || height <= 0) return false;

            var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(
                frame,
                System.Windows.Media.PixelFormats.Bgra32,
                null,
                0);
            var stride = width * 4;
            var pixels = new byte[stride * height];
            converted.CopyPixels(pixels, stride, 0);

            var brightSamples = 0;
            var stepX = Math.Max(4, width / 120);
            var stepY = Math.Max(4, height / 80);
            for (var y = 0; y < height; y += stepY)
            {
                var row = y * stride;
                for (var x = 0; x < width; x += stepX)
                {
                    var index = row + x * 4;
                    var blue = pixels[index];
                    var green = pixels[index + 1];
                    var red = pixels[index + 2];
                    var alpha = pixels[index + 3];
                    if (alpha < 200) continue;
                    if (red + green + blue > 300) brightSamples++;
                }
            }

            return brightSamples >= 8;
        }
        catch
        {
            return false;
        }
    }

    private void RevealWebInterface()
    {
        _bootstrapFallbackTimer?.Stop();
        if (!_webViewInitialized || _webViewLoadFailed || _webContentReady) return;
        _webContentReady = true;
        _ = RevealWebInterfaceAnimatedAsync();
    }

    private async Task RevealWebInterfaceAnimatedAsync()
    {
        try
        {
            StopBootstrapStoryboard("BootstrapProgressStoryboard");
            StopBootstrapStoryboard("BootstrapEntranceStoryboard");
            BeginBootstrapStoryboard("BootstrapExitStoryboard");
            await Task.Delay(200);
        }
        catch { }
        if (_webViewLoadFailed) return;
        BootstrapPanel.Visibility = Visibility.Collapsed;
        BootstrapPanel.Opacity = 1;
        BootstrapCard.Opacity = 1;
        BootstrapCardTransform.Y = 0;
        AppWebView.Visibility = Visibility.Visible;
    }

    private void StartBootstrapAnimations()
    {
        try
        {
            StopBootstrapAnimations();
            BeginBootstrapStoryboard("BootstrapEntranceStoryboard");
            BeginBootstrapStoryboard("BootstrapProgressStoryboard");
        }
        catch { }
    }

    private void StopBootstrapAnimations()
    {
        StopBootstrapStoryboard("BootstrapProgressStoryboard");
        StopBootstrapStoryboard("BootstrapEntranceStoryboard");
        StopBootstrapStoryboard("BootstrapExitStoryboard");
    }

    private void BeginBootstrapStoryboard(string key)
    {
        try
        {
            if (FindResource(key) is Storyboard storyboard)
                storyboard.Begin(this, isControllable: true);
        }
        catch { }
    }

    private void StopBootstrapStoryboard(string key)
    {
        try
        {
            if (FindResource(key) is Storyboard storyboard)
                storyboard.Stop(this);
        }
        catch { }
    }

    private async void RetryWebView_Click(object sender, RoutedEventArgs e) => await InitializeWebViewAsync();

    private void DownloadWebView2_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/") { UseShellExecute = true });

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var root = message.RootElement;
            var type = ReadString(root, "type");
            switch (type)
            {
                case "ready":
                    _ = RevealWebInterfaceWhenReadyAsync();
                    SendSnapshot();
                    break;
                case "snapshot":
                    SendSnapshot();
                    break;
                case "navigate":
                    var category = ReadString(root, "category");
                    if (IsKnownCategory(category))
                    {
                        _viewModel.SelectedCategory = category;
                        if (category == "Экспериментальное")
                        {
                            _experimentalMouseBusy = true;
                            SendSnapshot();
                            try
                            {
                                await Task.WhenAll(RefreshExperimentalMouseControllersAsync(), RefreshBitLockerStatusAsync());
                            }
                            finally
                            {
                                _experimentalMouseBusy = false;
                                if (_viewModel.SelectedCategory == category) SendSnapshot();
                            }
                            break;
                        }

                        SendSnapshot();
            if (category == "Бенчмарк")
                await RefreshBenchmarkProcessesAsync();
            else if (category == "Приложения" && _viewModel.AppsSubTabIndex == 3)
                await RefreshUwpPackagesAsync(markBusy: true);
            else if (category == "Приложения" && _viewModel.AppsSubTabIndex == 1 && _viewModel.InstalledPrograms.Count == 0)
                await _viewModel.RefreshInstalledProgramsAsync();
            else if (_viewModel.IsGpuAuditVisible)
                            await _viewModel.RefreshGpuAuditAsync();
                        if (_viewModel.SelectedCategory == category) SendSnapshot();
                    }
                    break;
                case "window":
                    HandleWindowAction(ReadString(root, "action"));
                    break;
                case "windowDrag":
                    BeginNativeWindowDrag();
                    break;
                case "action":
                    RunAction(ReadString(root, "command"));
                    break;
                case "bitlockerRefresh":
                    await RefreshBitLockerStatusAsync();
                    SendSnapshot();
                    break;
                case "bitlockerAction":
                    await RunBitLockerActionAsync(ReadString(root, "action"));
                    break;
                case "selectDrive":
                    await SelectDriveAsync(ReadString(root, "path"));
                    break;
                case "diskDrill":
                    DrillDisk(ReadString(root, "path"));
                    break;
                case "diskNavigate":
                    NavigateDisk(ReadString(root, "path"));
                    break;
                case "diskUp":
                    Execute(_viewModel.GoUpDiskCommand);
                    break;
                case "diskRefresh":
                    Execute(_viewModel.RefreshDiskCommand);
                    break;
                case "diskAction":
                    RunDiskItemAction(ReadString(root, "action"), ReadString(root, "path"));
                    break;
                case "diskTab":
                    _viewModel.DiskSubTabIndex = Math.Clamp((int)ReadDouble(root, "index"), 0, 1);
                    SendSnapshot();
                    break;
                case "diskCacheToggle":
                    _viewModel.IsDiskCacheEnabled = ReadBool(root, "enabled");
                    SendSnapshot();
                    break;
                case "cleanupTarget":
                    SetCleanupTarget(ReadString(root, "id"), ReadBool(root, "value"));
                    break;
                case "gpuControl":
                    SetGpuControl(ReadString(root, "control"), ReadDouble(root, "value"));
                    break;
                case "gpuAction":
                    await RunGpuActionAsync(ReadString(root, "command"));
                    break;
                case "gpuProfileRemove":
                    RemoveGpuProfile(ReadString(root, "path"));
                    break;
                case "gpuToggle":
                    await RunGpuToggleAsync(ReadString(root, "id"), ReadBool(root, "disabled"));
                    break;
                case "gpuSystemSetting":
                    var setting = ReadString(root, "target");
                    if (_viewModel.OpenGpuSystemSettingsCommand.CanExecute(setting))
                        _viewModel.OpenGpuSystemSettingsCommand.Execute(setting);
                    break;
                case "tweakSearch":
                    _viewModel.SearchText = ReadString(root, "value");
                    SendSnapshot();
                    break;
                case "tweakTarget":
                    SetTweakTarget(ReadString(root, "id"), ReadBool(root, "value"));
                    break;
                case "tweakExpand":
                    ToggleTweakExpansion(ReadString(root, "id"));
                    break;
                case "tweakAction":
                    RunTweakAction(ReadString(root, "command"));
                    break;
                case "driverTarget":
                    SetDriverTarget(ReadString(root, "id"), ReadBool(root, "value"));
                    break;
                case "driverSelectAll":
                    _viewModel.SetAllDriverUpdatesSelected(ReadBool(root, "value"));
                    SendSnapshot();
                    break;
                case "driverCancel":
                    _viewModel.CancelDriverInstall();
                    break;
                case "experimentalMouseSelect":
                    if (!_experimentalMouseBusy)
                    {
                        var mouseId = ReadString(root, "mouseId");
                        if (_experimentalMouseControllers.Any(item => item.MouseInstanceId.Equals(mouseId, StringComparison.OrdinalIgnoreCase)))
                            _selectedExperimentalMouseId = mouseId;
                    }
                    SendSnapshot();
                    break;
                case "experimentalMouseRefresh":
                    if (!_experimentalMouseBusy)
                    {
                        await RefreshExperimentalMouseControllersAsync();
                        SendSnapshot();
                    }
                    break;
                case "experimentalMouseToggle":
                    await ToggleExperimentalMousePriorityAsync(ReadBool(root, "enabled"));
                    break;
                case "selectAdapter":
                    SelectAdapter(ReadString(root, "id"));
                    break;
                case "applyDns":
                    ApplyDns(ReadString(root, "id"));
                    break;
                case "networkAction":
                    RunNetworkAction(ReadString(root, "command"));
                    break;
                case "benchmarkCapture":
                    await CaptureBenchmarkAsync(ReadString(root, "kind"), (int)ReadDouble(root, "processId"));
                    break;
                case "benchmarkRefreshProcesses":
                    await RefreshBenchmarkProcessesAsync();
                    SendSnapshot();
                    break;
                case "benchmarkSelectProcess":
                    var processId = (int)ReadDouble(root, "processId");
                    _selectedBenchmarkProcessId = _benchmarkProcesses.Any(process => process.ProcessId == processId) ? processId : null;
                    SendSnapshot();
                    break;
                case "benchmarkAutoSelect":
                    await SelectForegroundBenchmarkProcessAsync();
                    break;
                case "benchmarkAutoTrack":
                    ToggleBenchmarkAutoTrack();
                    break;
                case "benchmarkDuration":
                    _viewModel.BenchmarkDurationSeconds = (int)Math.Clamp(ReadDouble(root, "value"), 15, 600);
                    SendSnapshot();
                    break;
                case "benchmarkRuns":
                    _viewModel.BenchmarkRunCount = (int)Math.Clamp(ReadDouble(root, "value"), 1, 3);
                    SendSnapshot();
                    break;
                case "benchmarkCancel":
                    CancelBenchmarkCapture();
                    break;
                case "benchmarkOverheadTest":
                    await RunBenchmarkOverheadTestAsync();
                    break;
                case "benchmarkImport":
                    var importKind = ReadString(root, "kind");
                    if (importKind is "baseline" or "after")
                        _viewModel.ImportBenchmarkCsvCommand.Execute(importKind);
                    break;
                case "appsTab":
                    _viewModel.AppsSubTabIndex = Math.Clamp((int)ReadDouble(root, "index"), 0, 3);
                    if (_viewModel.AppsSubTabIndex == 1 && _viewModel.InstalledPrograms.Count == 0)
                        await _viewModel.RefreshInstalledProgramsAsync();
                    else if (_viewModel.AppsSubTabIndex == 3)
                        await RefreshUwpPackagesAsync(markBusy: true);
                    SendSnapshot();
                    break;
                case "appsSearch":
                    _viewModel.AppsSearchText = ReadString(root, "value");
                    SendSnapshot();
                    break;
                case "appTarget":
                    SetAppTarget(ReadString(root, "kind"), ReadString(root, "id"), ReadBool(root, "value"));
                    break;
                case "uwpAction":
                    await RunUwpActionAsync(ReadString(root, "packageName"), ReadString(root, "action"));
                    break;
                case "uwpCleanupScan":
                    await ScanUwpResidualsAsync(ReadString(root, "packageName"));
                    break;
                case "uwpCleanupApply":
                    await CleanUwpResidualsAsync(ReadString(root, "packageName"), ReadStringArray(root, "ids"));
                    break;
                case "uwpRefresh":
                    await RefreshUwpPackagesAsync(markBusy: true);
                    SendSnapshot();
                    break;
                case "uwpStoreSearch":
                    await SearchUwpStoreAsync(ReadString(root, "packageName"));
                    SendSnapshot();
                    break;
                case "uwpStoreInstall":
                    await InstallUwpStoreAsync(ReadString(root, "productId"));
                    SendSnapshot();
                    break;
                case "repairApply":
                    await _viewModel.ApplyCompatibilityRepairAsync(ReadString(root, "profileId"));
                    SendSnapshot();
                    break;
                case "storeRestore":
                    await RunStoreRestoreAsync();
                    SendSnapshot();
                    break;
                case "storeCacheReset":
                    UwpPackageService.ResetMicrosoftStoreCache();
                    SendToast("Запущен штатный сброс кэша Microsoft Store. Дождись, пока Store откроется.", "success");
                    break;
                case "startupTarget":
                    SetStartupTarget(ReadString(root, "id"), ReadBool(root, "value"));
                    break;
                case "themeSelect":
                    SelectTheme(ReadString(root, "id"));
                    break;
                case "profileApply":
                    await _viewModel.ApplyProfileAsync(ReadString(root, "id"));
                    SendSnapshot();
                    break;
                case "profileSaveCurrent":
                    _viewModel.SaveCurrentAsCustomProfile(ReadString(root, "name"));
                    SendSnapshot();
                    break;
                case "profileDelete":
                    _viewModel.DeleteCustomProfile(ReadString(root, "id"));
                    SendSnapshot();
                    break;
                case "settingsExport":
                    await _viewModel.ExportSettingsAsync();
                    SendSnapshot();
                    break;
                case "settingsImport":
                    await _viewModel.ImportSettingsAsync();
                    SendSnapshot();
                    break;
                case "exportJournal":
                    await _viewModel.ExportJournalAsync();
                    SendSnapshot();
                    break;
                case "exportDrift":
                    await _viewModel.ExportDriftReportAsync();
                    SendSnapshot();
                    break;
                case "exportBenchmark":
                    await _viewModel.ExportBenchmarkReportAsync();
                    SendSnapshot();
                    break;
                case "checkDrift":
                    await _viewModel.CheckDriftAsync(manual: true);
                    SendSnapshot();
                    break;
                case "restoreDrift":
                    await _viewModel.RestoreDriftedTweaksAsync();
                    SendSnapshot();
                    break;
            case "inspectInput":
                _viewModel.InspectCommandInput = ReadString(root, "value");
                SendSnapshot();
                break;
            case "registryScan":
                await _viewModel.ScanRegistryAsync();
                SendSnapshot();
                break;
            case "registryTarget":
                _viewModel.SetRegistryFindingSelected(ReadString(root, "id"), ReadBool(root, "selected"));
                SendSnapshot();
                break;
            case "registrySelectSafe":
                _viewModel.SelectSafeRegistryFindings();
                SendSnapshot();
                break;
            case "registrySelectAll":
                _viewModel.SelectAllRegistryFindings();
                SendSnapshot();
                break;
            case "registryClean":
                await _viewModel.CleanRegistrySelectedAsync();
                SendSnapshot();
                break;
            case "registryRestoreBackup":
                await _viewModel.RestoreRegistryBackupAsync();
                SendSnapshot();
                break;
            case "moduleAction":
                    RunModuleAction(ReadString(root, "command"), ReadString(root, "id"));
                    break;
                default:
                    Debug.WriteLine($"[HeroTweaker] Unknown WebView message type: {type}");
                    break;
            }
        }
        catch (JsonException ex)
        {
            Debug.WriteLine($"[HeroTweaker] Invalid WebView message JSON: {ex.Message}");
        }
        catch (Exception ex) { SendToast($"Действие не выполнено: {ex.Message}"); }
    }

    private void QueueUpdateStatePatch()
    {
        if (!_webViewInitialized || _updatePatchQueued) return;
        _updatePatchQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            _updatePatchQueued = false;
            SendUpdateStatePatch();
        }));
    }

    private void SendUpdateStatePatch()
    {
        if (!_webViewInitialized || AppWebView.CoreWebView2 == null) return;
        var patch = new
        {
            type = "settingsPatch",
            payload = new
            {
                updateStatus = _viewModel.UpdateStatus,
                updateActionText = _viewModel.UpdateActionText,
                updateProgress = _viewModel.UpdateProgress,
                isUpdateChecking = _viewModel.IsUpdateChecking,
                isUpdateInstalling = _viewModel.IsUpdateInstalling,
                hasUpdateAvailable = _viewModel.HasUpdateAvailable,
                canInstallUpdate = _viewModel.CanInstallUpdate,
                releaseNotes = _viewModel.ReleaseNotes,
                skippedVersion = _viewModel.SkippedVersionTag,
                hasSkippedVersion = !string.IsNullOrEmpty(_viewModel.SkippedVersionTag),
                sameAsSkipped = !string.IsNullOrEmpty(_viewModel.LatestVersionTag) && string.Equals(_viewModel.LatestVersionTag, _viewModel.SkippedVersionTag, StringComparison.OrdinalIgnoreCase),
                isPreviousChecking = _viewModel.IsPreviousReleaseChecking,
                previousVersionStatus = _viewModel.PreviousVersionStatus,
                previousVersionTag = _viewModel.PreviousVersionTag,
                previousVersionNotes = _viewModel.PreviousVersionNotes,
                canInstallPrevious = _viewModel.CanInstallPreviousUpdate,
                isReleaseHistoryLoading = _viewModel.IsReleaseHistoryLoading,
                releaseHistoryStatus = _viewModel.ReleaseHistoryStatus,
                releaseHistory = _viewModel.ReleaseHistory.Select(item => new
                {
                    tag = item.Tag,
                    name = item.Name,
                    url = item.ReleaseUrl,
                    notes = item.Notes,
                    publishedAt = item.PublishedAt,
                }).ToArray(),
            },
        };
        AppWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(patch));
    }

    private void SendSnapshot()
    {
        if (!_webViewInitialized) return;
        // Во время захвата в свёрнутом окне не шлём снапшоты: UI-опрос и живые графики остановлены.
        if (_viewModel.IsBenchmarkCapturing && WindowState == WindowState.Minimized) return;
        var info = _viewModel.SysInfo;
        var adapter = _viewModel.GpuAdapters.FirstOrDefault();
        var systemDriveRoot = Path.GetPathRoot(Environment.SystemDirectory);
        var systemDrive = _viewModel.AvailableDrives.FirstOrDefault(d =>
            string.Equals(d.RootPath, systemDriveRoot, StringComparison.OrdinalIgnoreCase));
        var snapshot = new
        {
            version = _viewModel.AppVersionDisplay,
            selectedCategory = _viewModel.SelectedCategory,
            categorySubtitle = _viewModel.CategorySubtitle,
            health = _viewModel.SystemHealthScore,
            healthText = _viewModel.SystemHealthStatusText,
            cpu = _viewModel.RealTimeCpuUsage,
            ram = _viewModel.RealTimeRamUsage,
            ramDetails = _viewModel.RamDetailsFormatted,
            cpuHistory = _viewModel.CpuHistory,
            ramHistory = _viewModel.RamHistory,
            cpuName = info?.CpuName ?? "Определяется…",
            osName = info?.OsName ?? "Windows",
            osBuild = info?.OsBuild ?? string.Empty,
            osArchitecture = info?.OsArchitecture ?? (Environment.Is64BitOperatingSystem ? "x64" : "x86"),
            threads = info?.CpuThreads ?? 0,
            totalRam = info?.TotalRamFormatted ?? "RAM —",
            systemManufacturer = info?.SystemManufacturer ?? "Производитель не определён",
            systemModel = info?.SystemModel ?? "Модель не определена",
            motherboard = info?.Motherboard ?? "Материнская плата не определена",
            biosVersion = info?.BiosVersion ?? "BIOS не определён",
            gpuName = adapter?.Name ?? info?.GpuName ?? "Адаптер не определён",
            gpuVendor = adapter?.VendorName ?? (_viewModel.HasAmdGpu ? "AMD" : _viewModel.HasNvidiaGpu ? "NVIDIA" : string.Empty),
            gpuType = adapter?.AdapterKind ?? "Тип не определён",
            gpuMemory = adapter?.DedicatedMemoryFormatted ?? "VRAM не определена",
            gpuDriverVersion = adapter?.DriverVersion ?? "Драйвер не определён",
            systemDrive = systemDrive == null ? null : new
            {
                name = systemDrive.DisplayName,
                rootPath = systemDrive.RootPath,
                total = systemDrive.TotalSize,
                free = systemDrive.AvailableFreeSpace,
            },
            activeTweaks = _viewModel.ActiveTweaksCount,
            disabledServices = _viewModel.DisabledServicesCount,
            healthRecommendations = _viewModel.SystemRecommendations.Select(r => new
            {
                id = r.Id,
                title = r.Title,
                description = r.Description,
                why = r.Why,
                category = r.Category,
            }).ToArray(),
            drives = _viewModel.AvailableDrives.Select(d => new
            {
                rootPath = d.RootPath,
                displayName = d.DisplayName,
                totalSize = d.TotalSize,
                availableFreeSpace = d.AvailableFreeSpace,
                usedPercentage = d.UsedPercentage,
            }).ToArray(),
            registry = _viewModel.SelectedCategory == "Реестр" ? BuildRegistryState() : null,
            disk = _viewModel.SelectedCategory == "Диск" ? new
            {
                path = _viewModel.CurrentDiskPath,
                tab = _viewModel.DiskSubTabIndex,
                title = _viewModel.CurrentDiskFolderName,
                total = _viewModel.CurrentDiskTotalFormatted,
                isScanning = _viewModel.IsDiskScanning,
                canGoUp = _viewModel.CanGoUpDisk,
                slices = _viewModel.AllSunburstSlices.Select(item => new
                {
                    name = item.Name,
                    path = item.FullPath,
                    size = item.FormattedSize,
                    bytes = item.SizeBytes,
                    isFolder = item.IsFolder,
                    level = item.Level,
                    color = item.ColorHex,
                    startAngle = item.StartAngle,
                    sweepAngle = item.SweepAngle,
                    percent = item.Percentage,
                }).ToArray(),
                items = _viewModel.Level1ListItems.Select(item => new
                {
                    name = item.Name,
                    path = item.FullPath,
                    size = item.FormattedSize,
                    bytes = item.SizeBytes,
                    isFolder = item.IsFolder,
                    isSynthetic = item.IsSynthetic,
                    percent = item.Percentage,
                }).ToArray(),
                breadcrumbs = _viewModel.Breadcrumbs.Select(item => new { name = item.Title, path = item.FullPath }).ToArray(),
                cleanup = new
                {
                    isScanning = _viewModel.IsScanningCleanable,
                    operationText = _viewModel.CleanupOperationText,
                    total = _viewModel.TotalCleanableFormatted,
                    categories = _viewModel.CleanupCategories.Select(item => new
                    {
                        id = item.Id,
                        title = item.Title,
                        description = item.Description,
                        risk = item.Risk.ToString(),
                        size = item.FormattedSize,
                        bytes = item.SizeBytes,
                        files = item.FilesCount,
                        isSelected = item.IsSelected,
                    }).ToArray(),
                },
            } : null,
            gpu = _viewModel.IsGpuAuditVisible ? new
            {
                status = _viewModel.GpuAuditStatus,
                adapters = _viewModel.GpuAdapters.Select(item => new
                {
                    name = item.Name,
                    vendor = item.VendorName,
                    driver = item.DriverVersion,
                    driverDate = item.DriverDate,
                    memory = item.DedicatedMemoryFormatted,
                    type = item.AdapterKind,
                    telemetry = item.RuntimeTelemetry == null ? null : new
                    {
                        apiStatus = item.RuntimeTelemetry.ApiStatus,
                        driverVersion = item.RuntimeTelemetry.DriverVersion,
                        totalMemoryBytes = item.RuntimeTelemetry.TotalMemoryBytes,
                        usedMemoryBytes = item.RuntimeTelemetry.UsedMemoryBytes,
                        gpuUtilizationPercent = item.RuntimeTelemetry.GpuUtilizationPercent,
                        memoryUtilizationPercent = item.RuntimeTelemetry.MemoryUtilizationPercent,
                        temperatureC = item.RuntimeTelemetry.TemperatureC,
                        powerWatts = item.RuntimeTelemetry.PowerWatts,
                        graphicsClockMhz = item.RuntimeTelemetry.GraphicsClockMhz,
                        memoryClockMhz = item.RuntimeTelemetry.MemoryClockMhz,
                        fanPercent = item.RuntimeTelemetry.FanPercent,
                    },
                }).ToArray(),
                apiStatus = _viewModel.GpuNvidiaApiStatus,
                checks = _viewModel.GpuAuditChecks.Concat(_viewModel.GpuWindowsChecks).Select(item => new
                {
                    title = item.Title,
                    value = item.Value,
                    details = item.Details,
                    severity = item.Severity.ToString(),
                }).ToArray(),
                tuningAvailable = _viewModel.IsAmdGpuTuningAvailable,
                tuningBusy = _viewModel.IsAmdGpuTuningBusy,
                tuningStatus = _viewModel.AmdGpuTuningStatus,
                minFrequency = _viewModel.AmdGpuMinFrequency,
                maxFrequency = _viewModel.AmdGpuMaxFrequency,
                minFrequencyLimit = _viewModel.AmdGpuMinFrequencyLimit,
                maxFrequencyLimit = _viewModel.AmdGpuMaxFrequencyLimit,
                powerLimitAvailable = _viewModel.IsAmdPowerLimitAvailable,
                powerLimit = _viewModel.AmdPowerLimit,
                powerLimitMin = _viewModel.AmdPowerLimitMin,
                powerLimitMax = _viewModel.AmdPowerLimitMax,
                powerStatus = _viewModel.AmdPowerLimitStatus,
                vramFrequencyAvailable = _viewModel.IsAmdVramFrequencyAvailable,
                vramFrequency = _viewModel.AmdVramFrequency,
                vramFrequencyMin = _viewModel.AmdVramFrequencyMin,
                vramFrequencyMax = _viewModel.AmdVramFrequencyMax,
                vramStatus = _viewModel.AmdVramStatus,
                profiles = _viewModel.GpuGameProfiles.Select(item => new { path = item.ExecutablePath, name = item.ExecutableName, preference = item.PreferenceText }).ToArray(),
                tweaks = new
                {
                    busy = _viewModel.IsGpuTweaksBusy,
                    mpoDisabled = _viewModel.GpuTweaksState.MpoDisabled,
                    pcieAspmDisabled = _viewModel.GpuTweaksState.PcieAspmDisabled,
                    pcieAspmSummary = _viewModel.GpuTweaksState.PcieAspmSummary,
                    hasNvidiaTelemetry = _viewModel.GpuTweaksState.HasNvidiaTelemetry,
                    nvidiaTelemetryDisabled = _viewModel.GpuTweaksState.NvidiaTelemetryDisabled,
                    nvidiaTelemetryItems = _viewModel.GpuTweaksState.NvidiaTelemetryItems.Select(item => new
                    {
                        kind = item.Kind,
                        path = item.Path,
                        name = item.Name,
                        active = item.Active,
                        stateText = item.StateText,
                    }).ToArray(),
                    hasAmdTelemetry = _viewModel.GpuTweaksState.HasAmdTelemetry,
                    amdTelemetryDisabled = _viewModel.GpuTweaksState.AmdTelemetryDisabled,
                    amdTelemetryItems = _viewModel.GpuTweaksState.AmdTelemetryItems.Select(item => new
                    {
                        kind = item.Kind,
                        path = item.Path,
                        name = item.Name,
                        active = item.Active,
                        stateText = item.StateText,
                    }).ToArray(),
                },
            } : null,
            tweaks = (_viewModel.IsTweaksVisible || _viewModel.IsExperimentalVisible) ? _viewModel.FilteredTweaks.Cast<TweakViewModel>().Select(item => (object)new
            {
                id = item.Id,
                name = item.Name,
                description = item.Description,
                category = item.Category,
                currentState = item.CurrentState,
                targetState = item.TargetState,
                hasPending = item.HasPendingChange,
                risk = item.RiskText,
                unsupportedOnHome = item.IsUnsupportedOnHome,
                isAvailable = item.IsAvailable,
                userWhy = item.UserWhy,
                technicalDetails = item.TechDetails,
                whenNotToUse = item.WhenNotToUse,
                reboot = item.RebootText,
                expanded = item.IsExpanded,
            }).ToArray() : Array.Empty<object>(),
            bitlocker = _viewModel.SelectedCategory == "Экспериментальное" ? new
            {
                isBusy = _bitLockerBusy,
                isLoading = _bitLockerStatus == null && !_bitLockerBusy,
                error = _bitLockerStatus?.Error ?? string.Empty,
                mountPoint = _bitLockerStatus?.MountPoint ?? string.Empty,
                volumeStatus = _bitLockerStatus?.VolumeStatus ?? string.Empty,
                protectionStatus = _bitLockerStatus?.ProtectionStatus ?? string.Empty,
                encryptionMethod = _bitLockerStatus?.EncryptionMethod ?? string.Empty,
                encryptionPercentage = _bitLockerStatus?.EncryptionPercentage ?? 0,
                isEncrypted = _bitLockerStatus?.IsEncrypted ?? false,
                isProtectionOn = _bitLockerStatus?.IsProtectionOn ?? false,
                isDecryptionInProgress = (_bitLockerStatus?.HasDecryptionInProgress ?? false) || _bitLockerMonitoringStarted,
                moduleAvailable = _bitLockerStatus?.ModuleAvailable ?? false,
                featureState = _bitLockerStatus?.FeatureState ?? string.Empty,
                isFeatureRemoved = _bitLockerStatus?.IsFeatureRemoved ?? false,
                isRemovalPending = _bitLockerStatus?.IsRemovalPending ?? false,
                hasEncryptedVolumes = _bitLockerStatus?.HasEncryptedVolumes ?? false,
                hasDecryptionInProgress = _bitLockerStatus?.HasDecryptionInProgress ?? false,
                hasUnsupportedProtectedVolumes = _bitLockerStatus?.HasUnsupportedProtectedVolumes ?? false,
                isRemoving = _bitLockerMonitoringStarted,
                volumes = _bitLockerStatus == null ? Array.Empty<object>() : _bitLockerStatus.Volumes.Select(volume => (object)new
                {
                    mountPoint = volume.MountPoint,
                    volumeType = volume.VolumeType,
                    volumeStatus = volume.VolumeStatus,
                    protectionStatus = volume.ProtectionStatus,
                    encryptionMethod = volume.EncryptionMethod,
                    encryptionPercentage = volume.EncryptionPercentage,
                    isEncrypted = volume.IsEncrypted,
                    isProtectionOn = volume.IsProtectionOn,
                    isDecryptionInProgress = volume.IsDecryptionInProgress,
                    isFixedVolume = volume.IsFixedVolume,
                    hasProtectionOrEncryption = volume.HasProtectionOrEncryption,
                }).ToArray(),
            } : null,
            applications = _viewModel.SelectedCategory == "Приложения" ? new
            {
                tab = _viewModel.AppsSubTabIndex,
                search = _viewModel.AppsSearchText,
                isRefreshing = _viewModel.IsAppsRefreshing,
                recentlyRemovedCount = _viewModel.RecentlyRemovedAppCount,
                recentlyRemovedNames = _viewModel.RecentlyRemovedAppNames,
                catalog = _viewModel.CatalogApps.Select(item => new
                {
                    id = item.WingetId,
                    name = item.Name,
                    description = item.Description,
                    category = item.Category,
                    iconUrl = item.IconUrl,
                    isInstalling = item.IsInstalling,
                }).ToArray(),
                installed = _viewModel.FilteredInstalledPrograms.Cast<InstalledProgramModel>().Select(item => new
                {
                    id = item.RegistryKeyPath,
                    name = item.DisplayName,
                    version = item.DisplayVersion,
                    publisher = item.Publisher,
                    installDate = item.InstallDate,
                    size = item.EstimatedSize,
                    isSelected = item.IsSelected,
                    removalStatus = item.RemovalStatus,
                    supportsQuietUninstall = item.SupportsQuietUninstall,
                }).ToArray(),
                leftovers = _viewModel.AppLeftovers.Select(item => new
                {
                    id = item.Path,
                    program = item.ProgramName,
                    path = item.Path,
                    kind = item.Kind,
                    isSelected = item.IsSelected,
                }).ToArray(),
                selectedUninstallCount = _viewModel.SelectedUninstallCount,
                selectedLeftoverCount = _viewModel.SelectedLeftoverCount,
                hasLeftovers = _viewModel.HasAppLeftovers,
                uwp = _uwpPackages.Select(item => new
                {
                    name = item.Name,
                    packageFullName = item.PackageFullName,
                    publisher = item.Publisher,
                    version = item.Version,
                    status = item.Status,
                    isInstalled = item.IsInstalledForCurrentUser,
                    isProvisioned = item.IsProvisioned,
                    isSystemComponent = item.IsSystemComponent,
                    canInstall = item.CanInstall,
                    canRemove = item.CanRemove,
                    canSearchStore = item.CanSearchStore,
                }).ToArray(),
                uwpResiduePackageName = _uwpResiduePackageName,
                uwpResidues = _uwpResidues.Select(item => new { id = item.Id, packageName = item.PackageName, path = item.Path, kind = item.Kind, description = item.Description }).ToArray(),
                storeCandidates = _storeCandidates.Select(item => new { name = item.Name, id = item.Id, version = item.Version }).ToArray(),
                storeSearchBusy = _storeSearchBusy,
                storeInstallBusy = _storeInstallBusy,
                uwpBusy = _uwpBusy,
            } : null,
            repair = _viewModel.SelectedCategory == "Починка" ? new
            {
                profiles = _viewModel.GetCompatibilityRepairProfiles().Select(item => new
                {
                    id = item.Id,
                    name = item.Name,
                    description = item.Description,
                    requiresRestart = item.RequiresRestart,
                    changes = item.Changes.Select(change => new
                    {
                        id = change.Id,
                        name = change.Name,
                        currentState = change.CurrentState,
                        targetState = change.TargetState,
                        reboot = change.Reboot,
                        reason = change.Reason,
                    }).ToArray(),
                }).ToArray(),
                isBusy = _viewModel.IsGlobalBusy,
            } : null,
            experimental = _viewModel.SelectedCategory == "Экспериментальное" ? new
            {
                isBusy = _experimentalMouseBusy,
                selectedMouseId = _selectedExperimentalMouseId,
                mice = _experimentalMouseControllers.Select(item => new
                {
                    mouseId = item.MouseInstanceId,
                    mouseName = item.MouseName,
                    controllerId = item.ControllerInstanceId,
                    controllerName = item.ControllerName,
                    msiSupported = item.MsiSupported,
                    msiStatus = item.MsiSupported switch { 1 => "MSI включён", 0 => "MSI выключен", _ => "MSI не задан" },
                    devicePriority = item.DevicePriority,
                    priorityText = HardwareLatencyService.FormatPriority(item.DevicePriority),
                    rollbackTransactionId = item.RollbackTransactionId,
                    isHighPriority = item.DevicePriority == 3,
                    canToggle = item.DevicePriority != 3 || !string.IsNullOrWhiteSpace(item.RollbackTransactionId),
                }).ToArray(),
            } : null,
            startup = _viewModel.SelectedCategory == "Автозагрузка" ? new
            {
                isScanning = _viewModel.IsStartupScanning,
                count = _viewModel.StartupCount,
                highImpactCount = _viewModel.HighImpactStartupCount,
                items = _viewModel.StartupItems.Select(item => new
                {
                    id = item.Id,
                    name = item.Name,
                    command = item.Command,
                    publisher = item.Publisher,
                    location = item.Location,
                    isEnabled = item.IsEnabled,
                    impact = item.ImpactText,
                }).ToArray(),
            } : null,
            drivers = _viewModel.SelectedCategory == "Драйверы" ? BuildDriversState() : null,
            developer = _viewModel.SelectedCategory == "Developer" ? new
            {
                isScanning = _viewModel.IsDevScanning,
                brokenPaths = _viewModel.DevBrokenPathsCount,
                components = _viewModel.DevComponents.Select(item => new
                {
                    id = item.Id,
                    name = item.Name,
                    version = item.Version,
                    path = item.ExecutablePath,
                    details = item.Details,
                    status = item.StatusText,
                    statusCode = item.Status.ToString(),
                }).ToArray(),
                paths = _viewModel.PathEntries.Select(item => new
                {
                    path = item.Path,
                    scope = item.TypeText,
                    exists = item.ExistsOnDisk,
                    duplicate = item.IsDuplicate,
                    status = item.StatusText,
                }).ToArray(),
                inspectInput = _viewModel.InspectCommandInput,
                inspectResult = _viewModel.InspectResult == null ? null : new
                {
                    command = _viewModel.InspectResult.Command,
                    found = _viewModel.InspectResult.Found,
                    path = _viewModel.InspectResult.ResolvedExecutablePath,
                    version = _viewModel.InspectResult.VersionOutput,
                    matches = _viewModel.InspectResult.AllMatchingPaths,
                },
            } : null,
            theme = BuildThemeState(),
            settings = _viewModel.SelectedCategory == "Настройки" ? new
            {
                selectedThemeId = _viewModel.SelectedThemeId,
                themes = _viewModel.AvailableThemes.Select(item => new
                {
                    id = item.Id,
                    name = item.Name,
                    description = item.Description,
                    color = $"#{item.AccentColor.R:X2}{item.AccentColor.G:X2}{item.AccentColor.B:X2}",
                    glowColor = $"#{item.GlowColor.R:X2}{item.GlowColor.G:X2}{item.GlowColor.B:X2}",
                    windowBgColor = $"#{item.WindowBgColor.R:X2}{item.WindowBgColor.G:X2}{item.WindowBgColor.B:X2}",
                    sidebarBgColor = $"#{item.SidebarBgColor.R:X2}{item.SidebarBgColor.G:X2}{item.SidebarBgColor.B:X2}",
                    cardBgColor = $"#{item.CardBgColor.R:X2}{item.CardBgColor.G:X2}{item.CardBgColor.B:X2}",
                    cardHoverColor = $"#{item.CardHoverColor.R:X2}{item.CardHoverColor.G:X2}{item.CardHoverColor.B:X2}",
                    borderColor = $"#{item.BorderColor.R:X2}{item.BorderColor.G:X2}{item.BorderColor.B:X2}",
                }).ToArray(),
                updateStatus = _viewModel.UpdateStatus,
                updateActionText = _viewModel.UpdateActionText,
                updateProgress = _viewModel.UpdateProgress,
                isUpdateChecking = _viewModel.IsUpdateChecking,
                isUpdateInstalling = _viewModel.IsUpdateInstalling,
                hasUpdateAvailable = _viewModel.HasUpdateAvailable,
                canInstallUpdate = _viewModel.CanInstallUpdate,
                releaseNotes = _viewModel.ReleaseNotes,
                skippedVersion = _viewModel.SkippedVersionTag,
                hasSkippedVersion = !string.IsNullOrEmpty(_viewModel.SkippedVersionTag),
                sameAsSkipped = !string.IsNullOrEmpty(_viewModel.LatestVersionTag) && string.Equals(_viewModel.LatestVersionTag, _viewModel.SkippedVersionTag, StringComparison.OrdinalIgnoreCase),
                isPreviousChecking = _viewModel.IsPreviousReleaseChecking,
                previousVersionStatus = _viewModel.PreviousVersionStatus,
                previousVersionTag = _viewModel.PreviousVersionTag,
                previousVersionNotes = _viewModel.PreviousVersionNotes,
                canInstallPrevious = _viewModel.CanInstallPreviousUpdate,
                isReleaseHistoryLoading = _viewModel.IsReleaseHistoryLoading,
                releaseHistoryStatus = _viewModel.ReleaseHistoryStatus,
                releaseHistory = _viewModel.ReleaseHistory.Select(item => new
                {
                    tag = item.Tag,
                    name = item.Name,
                    url = item.ReleaseUrl,
                    notes = item.Notes,
                    publishedAt = item.PublishedAt,
                }).ToArray(),
                history = _viewModel.AuditHistory.Select(item => new
                {
                    id = item.Id,
                    time = item.Timestamp.ToLocalTime().ToString("dd.MM.yyyy HH:mm"),
                    name = item.TweakName,
                    category = item.Category,
                    details = item.Details,
                    isApplied = item.IsApplied,
                    isRolledBack = item.IsRolledBack,
                }).ToArray(),
                diskCache = _viewModel.DiskCacheFormatted,
                diskCacheEnabled = _viewModel.IsDiskCacheEnabled,
            } : null,
            pendingCount = _viewModel.PendingCount,
            hasPendingChanges = _viewModel.HasPendingChanges,
            isGlobalBusy = _viewModel.IsGlobalBusy,
            isWindowsHome = _viewModel.IsWindowsHomeEdition,
            profiles = _viewModel.SelectedCategory == "Профили" ? BuildProfilesState() : null,
            tweakApply = BuildTweakApplyState(),
            globalProgress = BuildGlobalProgressState(),
            searchText = _viewModel.SearchText,
            network = _viewModel.SelectedCategory == "Сеть & Пинг" ? new
            {
                adapters = _viewModel.AvailableAdapters.Select(item => new
                {
                    id = item.Id,
                    name = item.Name,
                    description = item.Description,
                    ip = item.IpAddress,
                    dns = item.CurrentDns,
                    isUp = item.IsUp,
                    isDefault = item.IsDefaultRoute,
                }).ToArray(),
                selectedAdapterId = _viewModel.SelectedAdapter?.Id,
                selectedAdapterName = _viewModel.SelectedAdapter?.Name,
                isBenchmarking = _viewModel.IsDnsBenchmarking,
                isNagleEnabled = _viewModel.IsNagleEnabled,
                dnsServers = _viewModel.DnsServers.Select(item => new
                {
                    id = item.Id,
                    name = item.Name,
                    address = item.PrimaryIp,
                    secondaryAddress = item.SecondaryIp,
                    description = item.Description,
                    ping = item.PingMs,
                    pingText = item.PingText,
                    isCurrent = item.IsCurrent,
                    isFastest = item.IsFastest,
                }).ToArray(),
            } : null,
            benchmark = _viewModel.SelectedCategory == "Бенчмарк" ? new
            {
                status = _benchmarkAutoTracking && !_viewModel.IsBenchmarkCapturing ? _benchmarkAutoStatus : _viewModel.BenchmarkStatus,
                isCapturing = _viewModel.IsBenchmarkCapturing,
                isAutoTracking = _benchmarkAutoTracking,
                isSelectingForeground = _benchmarkSelectingForeground,
                autoStatus = _benchmarkAutoStatus,
                autoResult = _viewModel.BenchmarkAutoResult,
                duration = _viewModel.BenchmarkDurationSeconds,
                runs = _viewModel.BenchmarkRunCount,
                hasComparison = _viewModel.HasBenchmarkComparison,
                averageDelta = _viewModel.BenchmarkAverageFpsDelta,
                telemetryComparison = _viewModel.BenchmarkTelemetryComparisonText,
                comparisonWarnings = _viewModel.BenchmarkComparisonWarnings,
                baseline = _viewModel.BenchmarkBaseline,
                after = _viewModel.BenchmarkAfter,
            overheadTest = _viewModel.BenchmarkOverheadTest,
            spikeDiagnosis = _viewModel.BenchmarkSpikeDiagnosis,
            isSpikeDiagnosing = _viewModel.IsSpikeDiagnosisRunning,
            spikeStatus = _viewModel.SpikeDiagnosisStatus,
            processes = _benchmarkProcesses.Select(item => new
                {
                    processId = item.ProcessId,
                    name = item.Name,
                    executablePath = item.ExecutablePath,
                    windowTitle = item.WindowTitle,
                    workingSetMb = item.WorkingSetMb,
                }).ToArray(),
                selectedProcessId = _selectedBenchmarkProcessId,
                liveSamples = _benchmarkLiveSamples.TakeLast(90).Select(item => new
                {
                    timestamp = item.TimestampLocal,
                    gameCpu = item.GameCpuPercent,
                    gameRam = item.GameWorkingSetMb,
                    systemCpu = item.SystemCpuPercent,
                    systemRam = item.SystemUsedMemoryGb,
                    systemMemoryPercent = item.SystemMemoryPercent,
                    gameGpu = item.GameGpuEnginePercent,
                    gpuTemperature = item.GpuTemperatureC,
                    gpuSensorStatus = item.GpuSensorStatus,
                }).ToArray(),
                liveSampleCount = _benchmarkLiveSamples.Count,
                gpuSensorStatus = _benchmarkLiveSamples.LastOrDefault()?.GpuSensorStatus ?? "Ожидание первого среза датчиков.",
            } : null,
            driveStatus = _viewModel.DriveInventoryStatus,
            status = _viewModel.StatusMessage,
            systemReady = !_viewModel.IsAppLoading,
        };
        AppWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "snapshot", payload = snapshot }));
    }

    private void SendDiskProgress()
    {
        if (!_webViewInitialized) return;
        var patch = new
        {
            type = "diskProgress",
            payload = new
            {
                disk = new
                {
                    path = _viewModel.CurrentDiskPath,
                    tab = _viewModel.DiskSubTabIndex,
                    title = _viewModel.CurrentDiskFolderName,
                    total = _viewModel.CurrentDiskTotalFormatted,
                    isScanning = _viewModel.IsDiskScanning,
                    canGoUp = _viewModel.CanGoUpDisk,
                    slices = Array.Empty<object>(),
                    items = Array.Empty<object>(),
                    breadcrumbs = _viewModel.Breadcrumbs.Select(item => new { name = item.Title, path = item.FullPath }).ToArray(),
                }
            }
        };
        AppWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(patch));
    }

    private object BuildProfilesState()
    {
        _viewModel.EnsureDriftStateLoaded();
        var presets = _viewModel.GetBuiltInPresets();
        return new
        {
            presets = presets.Select(preset => new
            {
                id = preset.Id,
                name = preset.Name,
                description = preset.Description,
                tweakCount = preset.TweakIds.Count,
                categories = preset.Categories,
                tweaks = preset.TweakNames,
            }).ToArray(),
            customProfiles = _viewModel.CustomProfiles.Select(profile => new
            {
                id = profile.Id,
                name = profile.Name,
                tweakCount = profile.TweakIds.Count,
                tweakNames = profile.TweakIds.Select(id => _viewModel.ResolveTweakName(id)).ToArray(),
                createdAt = profile.CreatedAt.ToString("dd.MM.yyyy HH:mm"),
            }).ToArray(),
            enabledCount = _viewModel.EnabledTweakCount,
            drift = new
            {
                isChecking = _viewModel.IsDriftChecking,
                isRestoring = _viewModel.IsDriftRestoring,
                lastCheck = _viewModel.LastDriftCheckText,
                driftedCount = _viewModel.DriftedTweaks.Count,
                baselineCount = _viewModel.DriftBaselineCount,
                drifted = _viewModel.DriftedTweaks.Select(item => new
                {
                    id = item.Id,
                    name = item.Name,
                    category = item.Category,
                }).ToArray(),
                sessions = _viewModel.DriftSessions.Select(session => new
                {
                    id = session.Id,
                    time = session.Timestamp.ToString("dd.MM.yyyy HH:mm:ss"),
                    foundCount = session.FoundCount,
                    restoredCount = session.RestoredCount,
                    status = session.Status,
                    tweakNames = session.TweakNames,
                }).ToArray(),
            }
        };
    }

    private void SendToast(string message, string kind = "info")
    {
        if (_webViewInitialized)
            AppWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "toast", id = Interlocked.Increment(ref _toastSequence), message, kind, duration = 5000 }));
    }

    private object BuildTweakApplyState() => new
    {
        active = _viewModel.IsTweakApplying,
        tone = _viewModel.TweakApplyTone,
        status = _viewModel.TweakApplyStatus,
        progress = _viewModel.TweakApplyProgress,
        done = _viewModel.TweakApplyDone,
        total = _viewModel.TweakApplyTotal,
    };

    private object BuildGlobalProgressState() => new
    {
        active = _viewModel.IsGlobalBusy,
        status = _viewModel.StatusMessage,
        progress = _viewModel.ProgressValue,
        indeterminate = _viewModel.IsProgressIndeterminate || !_viewModel.IsTweakApplying,
    };

    private object BuildThemeState() => new
    {
        selectedThemeId = _viewModel.SelectedThemeId,
        themes = _viewModel.AvailableThemes.Select(item => new
        {
            id = item.Id,
            name = item.Name,
            description = item.Description,
            color = $"#{item.AccentColor.R:X2}{item.AccentColor.G:X2}{item.AccentColor.B:X2}",
            glowColor = $"#{item.GlowColor.R:X2}{item.GlowColor.G:X2}{item.GlowColor.B:X2}",
            windowBgColor = $"#{item.WindowBgColor.R:X2}{item.WindowBgColor.G:X2}{item.WindowBgColor.B:X2}",
            sidebarBgColor = $"#{item.SidebarBgColor.R:X2}{item.SidebarBgColor.G:X2}{item.SidebarBgColor.B:X2}",
            cardBgColor = $"#{item.CardBgColor.R:X2}{item.CardBgColor.G:X2}{item.CardBgColor.B:X2}",
            cardHoverColor = $"#{item.CardHoverColor.R:X2}{item.CardHoverColor.G:X2}{item.CardHoverColor.B:X2}",
            borderColor = $"#{item.BorderColor.R:X2}{item.BorderColor.G:X2}{item.BorderColor.B:X2}",
        }).ToArray(),
    };

    private object BuildRegistryState()
    {
        var report = _viewModel.RegistryReport;
        return new
        {
            isScanning = _viewModel.IsRegistryScanning,
            isCleaning = _viewModel.IsRegistryCleaning,
            operationText = _viewModel.RegistryOperationText,
            status = _viewModel.RegistryStatus,
            selectedCount = _viewModel.RegistrySelectedCount,
            lastBackupDirectory = report?.LastBackupDirectory ?? string.Empty,
            scannedAt = report == null ? string.Empty : report.ScannedAtLocal.ToString("dd.MM.yyyy HH:mm"),
            summary = report?.Summary ?? "Нажмите «Сканировать», чтобы проверить журналы Windows, отчёты WER и реестр.",
            days = report?.Days ?? 90,
            eventsAnalyzed = report?.EventsAnalyzed ?? 0,
            werReportsAnalyzed = report?.WerReportsAnalyzed ?? 0,
            notes = report?.Notes ?? new List<string>(),
            findings = report?.Findings.Select(finding => new
            {
                id = finding.Id,
                group = finding.Group,
                title = finding.Title,
                description = finding.Description,
                issueType = finding.IssueType,
                risk = finding.Risk,
                confidence = finding.Confidence,
                hive = finding.Hive,
                keyPath = finding.KeyPath,
                valueName = finding.ValueName,
                suggestedAction = finding.SuggestedAction,
                actionLabel = finding.ActionLabel,
                autoFixAllowed = finding.AutoFixAllowed,
                isSelected = finding.IsSelected,
                isResolved = finding.IsResolved,
                evidence = finding.Evidence.Select(evidence => new
                {
                    source = evidence.Source,
                    timestamp = evidence.Timestamp == default ? string.Empty : evidence.Timestamp.ToString("dd.MM.yyyy HH:mm"),
                    eventId = evidence.EventId,
                    summary = evidence.Summary,
                    details = evidence.Details,
                }).ToArray(),
            }).ToArray() ?? Array.Empty<object>(),
        };
    }

    private void SendApplyProgress()
    {
        if (!_webViewInitialized) return;
        var patch = new
        {
            type = "applyProgress",
            payload = new
            {
                tweakApply = BuildTweakApplyState(),
                globalProgress = BuildGlobalProgressState(),
                isGlobalBusy = _viewModel.IsGlobalBusy,
            }
        };
        AppWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(patch));
    }

    private object BuildDriversState() => new
    {
        isRunning = _viewModel.IsConsoleRunning,
        isInstalling = _viewModel.IsDriverInstalling,
        phase = _viewModel.DriverInstallPhaseName,
        message = _viewModel.DriverInstallMessage,
        progress = _viewModel.DriverProgress,
        hasUpdates = _viewModel.HasDriverUpdates,
        status = _viewModel.FoundDriversStatusText,
        rebootRequired = _viewModel.DriverRebootRequired,
        canCancel = _viewModel.CanCancelDriverInstall,
        selectedCount = _viewModel.SelectedDriverUpdateCount,
        updates = _viewModel.FoundDriverUpdates.Select(item => new
        {
            id = item.Id,
            title = item.Title,
            description = item.Description,
            size = item.SizeText,
            sizeBytes = item.SizeBytes,
            isSelected = item.IsSelected,
            statusText = item.StatusText,
            statusKind = item.StatusKind,
            progress = item.Progress,
        }).ToArray(),
        logs = _viewModel.ConsoleLogs.TakeLast(120).Select(item => new
        {
            time = item.FormattedTime,
            prefix = item.Prefix,
            message = item.Message,
            level = item.Level.ToString(),
        }).ToArray(),
    };

    private void SendDriversPatch()
    {
        if (!_webViewInitialized) return;
        if (_viewModel.SelectedCategory != "Драйверы") return;
        var patch = new { type = "driversPatch", payload = new { drivers = BuildDriversState() } };
        AppWebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(patch));
    }

    private void SetDriverTarget(string id, bool value)
    {
        _viewModel.SetDriverUpdateSelection(id, value);
        SendSnapshot();
    }

    private void RunAction(string command)
    {
        switch (command)
        {
            case "analyzeSystem": _ = RunAnalyzeSystemAsync(); break;
            case "applyRecommendations": Execute(_viewModel.ApplyAllRecommendationsCommand); break;
            case "createRestorePoint": Execute(_viewModel.CreateRestorePointCommand); break;
            case "rebootSafeMode": _ = RestartIntoSafeModeAsync(); break;
            case "cleanTemp": Execute(_viewModel.CleanTempCommand); break;
            case "cleanTempAndRam": Execute(_viewModel.CleanTempAndRamCommand); break;
            case "sfcScan": Execute(_viewModel.RunSfcScanCommand); break;
            case "dismRepair": Execute(_viewModel.RunDismRestoreCommand); break;
            case "help": SendToast("Выбери раздел слева или нажми Ctrl+K для поиска."); break;
        }
    }

    private async Task RunAnalyzeSystemAsync()
    {
        if (_viewModel.IsGlobalBusy) return;
        _viewModel.IsGlobalBusy = true;
        _viewModel.IsProgressIndeterminate = true;
        _viewModel.ProgressValue = 0;
        _viewModel.StatusMessage = "Пересчёт состояния системы...";
        try
        {
            await _viewModel.RecalculateHealthScoreAsync();
        }
        catch (Exception ex)
        {
            SendToast($"Не удалось пересчитать состояние: {ex.Message}", "error");
        }
        finally
        {
            _viewModel.IsGlobalBusy = false;
            _viewModel.IsProgressIndeterminate = false;
            _viewModel.ProgressValue = 0;
            _viewModel.StatusMessage = string.Empty;
        }
    }

    private async Task RestartIntoSafeModeAsync()
    {
        if (_safeModeBusy) return;
        _safeModeBusy = true;
        var globalBusy = false;
        try
        {
            var answer = MessageBox.Show(
                "HeroTweaker настроит одноразовую загрузку в безопасном режиме без сети. Следующий запуск вернётся в обычный режим.\n\nВ безопасном режиме может потребоваться пароль Windows вместо PIN. Если включено шифрование BitLocker/устройства, заранее проверь доступность ключа восстановления: изменение конфигурации загрузки иногда вызывает его запрос. Сохрани открытые документы перед перезагрузкой.",
                "Перезагрузка в безопасный режим", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;

            globalBusy = true;
            _viewModel.IsGlobalBusy = true;
            _viewModel.IsProgressIndeterminate = true;
            _viewModel.ProgressValue = 0;
            _viewModel.StatusMessage = "Настройка загрузки в безопасный режим...";
            SendToast("Настраиваю одноразовую загрузку в безопасный режим…", "progress");
            try
            {
                await SafeModeBootService.RestartIntoSafeModeAsync();
            }
            catch (Exception ex)
            {
                SendToast($"Не удалось запланировать безопасный режим: {ex.Message}", "error");
                MessageBox.Show(ex.Message, "Не удалось включить безопасный режим", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            if (globalBusy)
            {
                _viewModel.IsGlobalBusy = false;
                _viewModel.IsProgressIndeterminate = false;
                _viewModel.ProgressValue = 0;
                _viewModel.StatusMessage = string.Empty;
            }
            _safeModeBusy = false;
        }
    }

    private async Task RefreshBitLockerStatusAsync()
    {
        if (_bitLockerRefreshing) return;
        _bitLockerRefreshing = true;
        try
        {
            try { _bitLockerStatus = await BitLockerService.GetOsVolumeStatusAsync(); }
            catch (Exception ex) { _bitLockerStatus = new BitLockerStatusModel { Error = ex.Message }; }
            if (_bitLockerMonitoringStarted && _bitLockerStatus is { } status)
            {
                bool completed = BitLockerService.IsRemovalCompleted();
                if (status.IsFeatureRemoved || status.IsRemovalPending || completed)
                {
                    _bitLockerMonitoringStarted = false;
                    if (completed) BitLockerService.ClearRemovalCompletion();
                }
                else if (DateTime.UtcNow - _bitLockerMonitoringStartedAt > TimeSpan.FromHours(2))
                {
                    _bitLockerMonitoringStarted = false;
                }
            }
        }
        finally
        {
            _bitLockerRefreshing = false;
        }
    }

    private async Task RunBitLockerActionAsync(string action)
    {
        if (_bitLockerBusy || action != "fullRemove") return;

        await RefreshBitLockerStatusAsync();
        var status = _bitLockerStatus;
        if (status == null)
        {
            SendToast("Не удалось получить состояние BitLocker.", "error");
            SendSnapshot();
            return;
        }
        if (!string.IsNullOrWhiteSpace(status.Error))
        {
            SendToast($"BitLocker недоступен: {status.Error}", "error");
            SendSnapshot();
            return;
        }
        if (status.IsFeatureRemoved)
        {
            SendToast("Компонент BitLocker уже удалён из Windows.", "info");
            SendSnapshot();
            return;
        }
        if (status.IsRemovalPending)
        {
            SendToast("Удаление компонента BitLocker уже запланировано. Перезагрузите Windows.", "warning");
            SendSnapshot();
            return;
        }
        if (!status.ModuleAvailable)
        {
            SendToast("Компонент BitLocker не установлен или недоступен в этой редакции Windows.", "warning");
            SendSnapshot();
            return;
        }
        if (status.HasUnsupportedProtectedVolumes)
        {
            var blocked = string.Join(", ", status.Volumes
                .Where(volume => !volume.IsFixedVolume && volume.HasProtectionOrEncryption)
                .Select(volume => $"{volume.MountPoint} ({volume.VolumeType})"));
            SendToast($"Удаление BitLocker остановлено: защищённые тома других типов — {blocked}. Расшифруйте их вручную и отключите съёмные диски.", "warning");
            SendSnapshot();
            return;
        }
        if (status.HasDecryptionInProgress || _bitLockerMonitoringStarted)
        {
            SendToast("Расшифровка или удаление BitLocker уже выполняются. Дождитесь завершения в окне PowerShell.", "info");
            SendSnapshot();
            return;
        }

        var fixedVolumes = status.Volumes
            .Where(volume => volume.IsFixedVolume)
            .Select(volume => volume.MountPoint)
            .Where(mountPoint => !string.IsNullOrWhiteSpace(mountPoint))
            .ToArray();
        var volumesLabel = fixedVolumes.Length > 0 ? string.Join(", ", fixedVolumes) : "все фиксированные тома";
        var answer = MessageBox.Show(
            $"Расшифровать тома и удалить BitLocker из Windows?\n\nБудут расшифрованы все фиксированные тома ({volumesLabel}), затем приложение попытается удалить компонент BitLocker из Windows. На новых сборках Windows компонент может быть защищённым системным компонентом и не удаляться через DISM — тогда тома останутся расшифрованными, а защита BitLocker будет снята. Это может занять много времени; подключите ПК к питанию и не выключайте его. После расшифровки данные останутся без защиты BitLocker и будут доступны при физическом доступе к компьютеру.\n\nTPM, загрузчик и пользовательские файлы не изменяются. Если Windows запланирует удаление компонента, потребуется перезагрузка. Ход выполнения откроется в отдельном окне PowerShell.",
            "Удаление BitLocker", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        _bitLockerBusy = true;
        SendSnapshot();
        try
        {
            await BitLockerService.LaunchFullRemovalConsoleAsync();
            _bitLockerMonitoringStarted = true;
            _bitLockerMonitoringStartedAt = DateTime.UtcNow;
            await RefreshBitLockerStatusAsync();
            SendToast("Окно PowerShell открыто. Там выполняется расшифровка фиксированных томов и попытка удаления компонента BitLocker (если поддерживается Windows).", "progress");
        }
        catch (Exception ex)
        {
            await RefreshBitLockerStatusAsync();
            SendToast($"Не удалось запустить полное удаление BitLocker: {ex.Message}", "error");
        }
        finally
        {
            _bitLockerBusy = false;
            SendSnapshot();
        }
    }

    private async Task SelectDriveAsync(string path)
    {
        var drive = _viewModel.AvailableDrives.FirstOrDefault(d => string.Equals(d.RootPath, path, StringComparison.OrdinalIgnoreCase));
        if (drive == null) return;

        _viewModel.SelectedCategory = "Диск";
        _viewModel.DiskSubTabIndex = 0;
        var navigation = _viewModel.NavigateDiskToPathAsync(drive.RootPath);
        SendDiskProgress();
        await navigation;
        SendSnapshot();
    }

    private async void DrillDisk(string path)
    {
        var item = _viewModel.Level1ListItems.FirstOrDefault(d => string.Equals(d.FullPath, path, StringComparison.OrdinalIgnoreCase));
        if (item == null || !item.IsFolder || string.IsNullOrWhiteSpace(item.FullPath)) return;

        try
        {
            var navigation = _viewModel.NavigateDiskToPathAsync(item.FullPath);
            SendDiskProgress();
            await navigation;
            SendSnapshot();
        }
        catch (Exception ex) { SendToast($"Не удалось открыть папку: {ex.Message}"); }
    }

    private void RunDiskItemAction(string action, string path)
    {
        var item = _viewModel.Level1ListItems.FirstOrDefault(entry => string.Equals(entry.FullPath, path, StringComparison.OrdinalIgnoreCase));
        if (item == null) return;

        var command = action switch
        {
            "open" => _viewModel.OpenItemInExplorerCommand,
            "copy" => _viewModel.CopyPathCommand,
            "delete" => _viewModel.DeleteDiskItemCommand,
            _ => null,
        };
        if (command?.CanExecute(item) == true)
            command.Execute(item);
    }

    private void SetCleanupTarget(string id, bool value)
    {
        var category = _viewModel.CleanupCategories.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.Ordinal));
        if (category != null && !_viewModel.IsScanningCleanable)
        {
            category.IsSelected = value;
            SendSnapshot();
        }
    }

    private async void NavigateDisk(string path)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            if (!_viewModel.Breadcrumbs.Any(b => string.Equals(b.FullPath, fullPath, StringComparison.OrdinalIgnoreCase))) return;

            var navigation = _viewModel.NavigateDiskToPathAsync(fullPath);
            SendDiskProgress();
            await navigation;
            SendSnapshot();
        }
        catch (Exception ex) { SendToast($"Не удалось открыть папку: {ex.Message}"); }
    }

    private void SetGpuControl(string control, double value)
    {
        if (!double.IsFinite(value)) return;
        switch (control)
        {
            case "minFrequency": _viewModel.AmdGpuMinFrequency = Math.Clamp(value, _viewModel.AmdGpuMinFrequencyLimit, _viewModel.AmdGpuMaxFrequencyLimit); break;
            case "maxFrequency": _viewModel.AmdGpuMaxFrequency = Math.Clamp(value, _viewModel.AmdGpuMinFrequencyLimit, _viewModel.AmdGpuMaxFrequencyLimit); break;
            case "powerLimit": _viewModel.AmdPowerLimit = Math.Clamp(value, _viewModel.AmdPowerLimitMin, _viewModel.AmdPowerLimitMax); break;
            case "vramFrequency": _viewModel.AmdVramFrequency = Math.Clamp(value, _viewModel.AmdVramFrequencyMin, _viewModel.AmdVramFrequencyMax); break;
        }
    }

    private void RunGpuAction(string command)
    {
        switch (command)
        {
            case "refreshAudit": Execute(_viewModel.RefreshGpuAuditCommand); break;
            case "applyCore": Execute(_viewModel.ApplyAmdGpuTuningCommand); break;
            case "applyPower": Execute(_viewModel.ApplyAmdPowerLimitCommand); break;
            case "applyVram": Execute(_viewModel.ApplyAmdVramFrequencyCommand); break;
            case "reset": Execute(_viewModel.ResetAmdGpuTuningCommand); break;
            case "addProfile": Execute(_viewModel.AddHighPerformanceGameProfileCommand); break;
        }
    }

    private async Task RunGpuActionAsync(string command)
    {
        if (command == "refreshAudit")
        {
            var auditTask = _viewModel.RefreshGpuAuditAsync();
            SendSnapshot();
            await auditTask;
            SendSnapshot();
            return;
        }

        if (command == "refreshTuning")
        {
            var refreshTask = _viewModel.RefreshAmdGpuTuningAsync();
            SendSnapshot();
            await refreshTask;
            SendSnapshot();
            return;
        }

        RunGpuAction(command);
        SendSnapshot();
    }

    private async Task RunGpuToggleAsync(string id, bool disabled)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        SendSnapshot();
        var result = await _viewModel.SetGpuToggleAsync(id, disabled);
        SendToast(result.Message, result.Success ? "success" : "error");
        SendSnapshot();
    }

    private void RemoveGpuProfile(string path)
    {
        var profile = _viewModel.GpuGameProfiles.FirstOrDefault(item => string.Equals(item.ExecutablePath, path, StringComparison.OrdinalIgnoreCase));
        if (profile != null && _viewModel.RemoveGpuGameProfileCommand.CanExecute(profile))
            _viewModel.RemoveGpuGameProfileCommand.Execute(profile);
        SendSnapshot();
    }

    private void SetTweakTarget(string id, bool value)
    {
        var tweak = _viewModel.FilteredTweaks.Cast<TweakViewModel>().FirstOrDefault(item => item.Id == id);
        if (tweak != null && !_viewModel.IsGlobalBusy && (tweak.IsAvailable || !value))
        {
            var previousTarget = tweak.TargetState;
            tweak.TargetState = value;
            if (previousTarget != value)
                SendToast($"{tweak.Name}: изменение добавлено в очередь. Нажми «Применить», чтобы записать его в Windows.", "progress");
            SendSnapshot();
        }
    }

    private void SetAppTarget(string kind, string id, bool value)
    {
        if (kind == "installed")
        {
            var program = _viewModel.InstalledPrograms.FirstOrDefault(item => string.Equals(item.RegistryKeyPath, id, StringComparison.OrdinalIgnoreCase));
            if (program != null) program.IsSelected = value;
        }
        else if (kind == "leftover")
        {
            var leftover = _viewModel.AppLeftovers.FirstOrDefault(item => string.Equals(item.Path, id, StringComparison.OrdinalIgnoreCase));
            if (leftover != null) leftover.IsSelected = value;
        }

        SendSnapshot();
    }

    private void SetStartupTarget(string id, bool value)
    {
        var item = _viewModel.StartupItems.FirstOrDefault(entry => string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase));
        if (item == null || _viewModel.IsStartupScanning) return;
        item.IsEnabled = value;
        if (_viewModel.ToggleStartupItemCommand.CanExecute(item))
            _viewModel.ToggleStartupItemCommand.Execute(item);
        SendSnapshot();
    }

    private void SelectTheme(string id)
    {
        if (_viewModel.AvailableThemes.Any(theme => string.Equals(theme.Id, id, StringComparison.Ordinal)))
            _viewModel.SelectedThemeId = id;
        SendSnapshot();
    }

    private void RunModuleAction(string command, string id)
    {
        switch (command)
        {
            case "refreshApps": Execute(_viewModel.RefreshInstalledProgramsCommand); break;
            case "installCatalogApp":
                var app = _viewModel.CatalogApps.FirstOrDefault(item => item.WingetId == id);
                if (app != null && _viewModel.InstallCatalogAppCommand.CanExecute(app)) _viewModel.InstallCatalogAppCommand.Execute(app);
                break;
            case "uninstallApps": Execute(_viewModel.UninstallSelectedProgramsCommand); break;
            case "scanLeftovers": Execute(_viewModel.ScanAppLeftoversCommand); break;
            case "removeLeftovers": Execute(_viewModel.RemoveSelectedLeftoversCommand); break;
            case "restoreStore": Execute(_viewModel.RestoreStoreCommand); break;
            case "restoreUwp": Execute(_viewModel.RestoreAllUwpCommand); break;
            case "scanStartup": Execute(_viewModel.ScanStartupCommand); break;
            case "scanCleanup": Execute(_viewModel.ScanCleanupCategoriesCommand); break;
            case "cleanSelectedCategories": Execute(_viewModel.ExecuteCleanDiskCategoriesCommand); break;
            case "chooseDiskFolder": Execute(_viewModel.ChooseDiskFolderCommand); break;
            case "driverSearch": Execute(_viewModel.SearchDriverUpdatesCommand); break;
            case "driverBackup": Execute(_viewModel.BackupDriversCommand); break;
            case "driverRestore": Execute(_viewModel.RestoreDriversCommand); break;
            case "installVCRuntimes": Execute(_viewModel.InstallVCRuntimesCommand); break;
            case "rescanPnp": Execute(_viewModel.RescanPnpDevicesCommand); break;
            case "installDriverFolder": Execute(_viewModel.InstallDriverFromFolderCommand); break;
            case "scanDeveloper": Execute(_viewModel.ScanDeveloperDoctorCommand); break;
            case "cleanBrokenPaths": Execute(_viewModel.CleanBrokenPathsCommand); break;
            case "inspectCommand": Execute(_viewModel.InspectCommandOwnerCommand); break;
            case "checkUpdates": Execute(_viewModel.CheckForUpdatesCommand); break;
            case "installUpdate": Execute(_viewModel.InstallUpdateCommand); break;
            case "openRelease": Execute(_viewModel.OpenUpdateUrlCommand); break;
            case "skipUpdateVersion": Execute(_viewModel.SkipUpdateVersionCommand); break;
            case "clearSkippedVersion": Execute(_viewModel.ClearSkippedVersionCommand); break;
            case "refreshReleaseHistory": _ = _viewModel.RefreshReleaseHistoryAsync(force: true); break;
            case "checkPreviousRelease": Execute(_viewModel.CheckPreviousReleaseCommand); break;
            case "installPreviousVersion": Execute(_viewModel.InstallPreviousVersionCommand); break;
            case "installDriverUpdates": Execute(_viewModel.InstallDriverUpdatesCommand); break;
            case "restorePoint": Execute(_viewModel.CreateRestorePointCommand); break;
            case "cleanDiskCache": Execute(_viewModel.ClearDiskCacheCommand); break;
            case "rollback":
                if (Guid.TryParse(id, out var transactionId)) _viewModel.RollbackTransactionCommand.Execute(transactionId);
                break;
        }
    }

    private void ToggleTweakExpansion(string id)
    {
        var tweak = _viewModel.FilteredTweaks.Cast<TweakViewModel>().FirstOrDefault(item => item.Id == id);
        if (tweak != null)
        {
            tweak.IsExpanded = !tweak.IsExpanded;
            SendSnapshot();
        }
    }

    private void RunTweakAction(string command)
    {
        switch (command)
        {
            case "apply": Execute(_viewModel.ApplyAllPendingCommand); break;
            case "discard": Execute(_viewModel.DiscardAllPendingCommand); break;
        }
    }

    private void SelectAdapter(string id)
    {
        _viewModel.SelectedAdapter = _viewModel.AvailableAdapters.FirstOrDefault(adapter => adapter.Id == id);
        SendSnapshot();
    }

    private void ApplyDns(string id)
    {
        var dns = _viewModel.DnsServers.FirstOrDefault(server => server.Id == id);
        if (dns != null && _viewModel.ApplyDnsServerCommand.CanExecute(dns))
            _viewModel.ApplyDnsServerCommand.Execute(dns);
    }

    private void RunNetworkAction(string command)
    {
        switch (command)
        {
            case "refreshAdapters": Execute(_viewModel.RefreshAdaptersCommand); break;
            case "dnsBenchmark": Execute(_viewModel.RunDnsBenchmarkCommand); break;
            case "resetDns": Execute(_viewModel.ResetDnsToDhcpCommand); break;
            case "flushDns": Execute(_viewModel.FlushDnsCacheCommand); break;
            case "resetWinsock": Execute(_viewModel.ResetWinsockCommand); break;
            case "toggleNagle": Execute(_viewModel.ToggleNagleCommand); break;
            case "hardResetStack": Execute(_viewModel.HardResetNetworkStackCommand); break;
            case "rescanPnp": Execute(_viewModel.RescanPnpDevicesCommand); break;
            case "installDriverFolder": Execute(_viewModel.InstallDriverFromFolderCommand); break;
            case "installLoopback": Execute(_viewModel.InstallLoopbackAdapterCommand); break;
            case "rndisHelp": Execute(_viewModel.ShowRndisHelpCommand); break;
        }
    }

    private async Task RunBenchmarkOverheadTestAsync()
    {
        if (_viewModel.IsBenchmarkCapturing || _benchmarkAutoTracking) return;
        if (!_selectedBenchmarkProcessId.HasValue || _selectedBenchmarkProcessId.Value <= 0)
        {
            SendToast("Выберите запущенное приложение в списке и повторите проверку нагрузки.", "warning");
            return;
        }

        var restoreState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
        _benchmarkLiveSamples.Clear();
        var progress = new Progress<BenchmarkTelemetrySample>(sample =>
        {
            _benchmarkLiveSamples.Add(sample);
            if (_benchmarkLiveSamples.Count > 120) _benchmarkLiveSamples.RemoveAt(0);
            if (WindowState != WindowState.Minimized) SendSnapshot();
        });
        _benchmarkCaptureCts = new CancellationTokenSource();
        Func<string, Task> onPhase = phase => Dispatcher.InvokeAsync(() =>
        {
            if (phase is "minimized" or "presentmon")
            {
                WindowState = WindowState.Minimized;
            }
            else if (phase is "normal")
            {
                SendSnapshot();
            }
            else if (phase is "restore")
            {
                WindowState = restoreState;
                Activate();
                SendSnapshot();
            }
        }).Task;
        try
        {
            SendSnapshot();
            await _viewModel.RunBenchmarkOverheadTestAsync(_selectedBenchmarkProcessId.Value, onPhase, progress, _benchmarkCaptureCts.Token);
        }
        finally
        {
            _benchmarkCaptureCts?.Dispose();
            _benchmarkCaptureCts = null;
            if (WindowState == WindowState.Minimized) WindowState = restoreState;
            SendSnapshot();
        }
    }

    private async Task CaptureBenchmarkAsync(string kind, int processId)
    {
        if (kind is not ("baseline" or "after") || processId <= 0 || _viewModel.IsBenchmarkCapturing || _benchmarkAutoTracking) return;
        _benchmarkLiveSamples.Clear();
        var progress = new Progress<BenchmarkTelemetrySample>(sample =>
        {
            _benchmarkLiveSamples.Add(sample);
            if (_benchmarkLiveSamples.Count > 120) _benchmarkLiveSamples.RemoveAt(0);
            SendSnapshot();
        });
        _benchmarkCaptureCts = new CancellationTokenSource();
        try
        {
            var captureTask = _viewModel.CaptureBenchmarkAsync(new BenchmarkCaptureRequest(kind, processId), progress, _benchmarkCaptureCts.Token);
            SendSnapshot();
            await captureTask;
        }
        finally
        {
            _benchmarkCaptureCts?.Dispose();
            _benchmarkCaptureCts = null;
            SendSnapshot();
        }
    }

    private void CancelBenchmarkCapture()
    {
        if (_benchmarkAutoTracking) return;
        _benchmarkCaptureCts?.Cancel();
        SendSnapshot();
    }

    private void ToggleBenchmarkAutoTrack()
    {
        if (_benchmarkAutoTrackCts != null)
        {
            _benchmarkAutoTrackCts.Cancel();
            _benchmarkAutoStatus = "Останавливаю запись и монитор…";
            SendSnapshot();
            return;
        }

        _benchmarkAutoTrackCts = new CancellationTokenSource();
        _benchmarkAutoTracking = true;
        _benchmarkAutoStatus = "Переключитесь в игру. Автомонитор начнёт захват активного окна и не зависит от папки установки игры.";
        SendSnapshot();
        _ = MonitorForegroundGamesAsync(_benchmarkAutoTrackCts);
    }

    private async Task SelectForegroundBenchmarkProcessAsync()
    {
        if (_benchmarkSelectingForeground || _benchmarkAutoTracking || _viewModel.IsBenchmarkCapturing) return;
        _benchmarkSelectingForeground = true;
        SendToast("Переключись в игру в течение 20 секунд — я подхвачу активное окно.", "progress");
        SendSnapshot();
        try
        {
            for (var attempt = 0; attempt < 40; attempt++)
            {
                await Task.Delay(500);
                var processId = await Task.Run(FrameTimeBenchmarkService.GetForegroundProcessId);
                if (!processId.HasValue) continue;
                var process = await Task.Run(() => FrameTimeBenchmarkService.GetRunningProcess(processId.Value));
                if (process == null || !IsAutoTrackCandidate(process)) continue;
                _selectedBenchmarkProcessId = process.ProcessId;
                AddBenchmarkProcess(process);
                SendToast($"Цель захвата выбрана: {process.Name} · PID {process.ProcessId}.", "success");
                SendSnapshot();
                return;
            }
            SendToast("Активное окно не обнаружено. Запусти игру и повтори выбор.", "warning");
        }
        finally
        {
            _benchmarkSelectingForeground = false;
            SendSnapshot();
        }
    }

    private async Task MonitorForegroundGamesAsync(CancellationTokenSource source)
    {
        var token = source.Token;
        int? candidatePid = null;
        var stablePolls = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var processId = await Task.Run(FrameTimeBenchmarkService.GetForegroundProcessId, token);
                var game = processId.HasValue
                    ? await Task.Run(() => FrameTimeBenchmarkService.GetRunningProcess(processId.Value), token)
                    : null;
                if (game == null || !IsAutoTrackCandidate(game))
                {
                    candidatePid = null;
                    stablePolls = 0;
                    _benchmarkAutoStatus = "Ожидаю активное окно игры. Поддерживаются любые папки и лаунчеры; переключись из HeroTweaker в игру.";
                    SendSnapshot();
                    await Task.Delay(1200, token);
                    continue;
                }

                if (candidatePid != game.ProcessId)
                {
                    candidatePid = game.ProcessId;
                    stablePolls = 1;
                    _benchmarkAutoStatus = $"Обнаружено активное окно {game.Name}. Проверяю, что фокус стабилен…";
                    SendSnapshot();
                    await Task.Delay(1200, token);
                    continue;
                }
                stablePolls++;
                if (stablePolls < 4)
                {
                    _benchmarkAutoStatus = $"Обнаружено активное окно {game.Name}. Проверяю, что фокус стабилен ({stablePolls} из 4)…";
                    SendSnapshot();
                    await Task.Delay(1200, token);
                    continue;
                }

                AddBenchmarkProcess(game);
                _selectedBenchmarkProcessId = game.ProcessId;
                _benchmarkLiveSamples.Clear();
                _benchmarkAutoStatus = $"Захват активного окна: {game.Name} · PID {game.ProcessId}. Графики обновляются раз в секунду.";
                SendSnapshot();
                var progress = CreateBenchmarkProgress(clearSamples: false);
                _benchmarkAutoFocusLost = false;
                using (var captureCts = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    var focusMonitor = MonitorFocusDuringCaptureAsync(game.ProcessId, captureCts);
                    try
                    {
                        await _viewModel.CaptureBenchmarkAsync(new BenchmarkCaptureRequest("auto", game.ProcessId), progress, captureCts.Token);
                    }
                    finally
                    {
                        captureCts.Cancel();
                        try { await focusMonitor; } catch (OperationCanceledException) { }
                    }
                }
                if (_benchmarkAutoFocusLost)
                {
                    _benchmarkAutoStatus = "Захват остановлен: окно игры потеряло фокус. Вернитесь в игру для продолжения.";
                    SendSnapshot();
                    break;
                }
                if (_viewModel.BenchmarkStatus.Contains("ETW-захват", StringComparison.OrdinalIgnoreCase) ||
                    _viewModel.BenchmarkStatus.Contains("Performance Log Users", StringComparison.OrdinalIgnoreCase))
                {
                    _benchmarkAutoStatus = _viewModel.BenchmarkStatus;
                    break;
                }
                if (_viewModel.BenchmarkStatus.StartsWith("Захват не выполнен:", StringComparison.OrdinalIgnoreCase))
                {
                    _benchmarkAutoStatus = _viewModel.BenchmarkStatus;
                    SendSnapshot();
                    break;
                }
                SendSnapshot();
                if (!token.IsCancellationRequested)
                {
                    _benchmarkAutoStatus = _viewModel.BenchmarkStatus;
                    SendSnapshot();
                    candidatePid = null;
                    stablePolls = 0;
                    await Task.Delay(1400, token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _benchmarkAutoStatus = $"Автоотслеживание прервано: {ex.Message}";
            MessageBox.Show(ex.Message, "Автоотслеживание игры", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _benchmarkAutoTracking = false;
            _benchmarkAutoTrackCts = null;
            source.Dispose();
            if (string.IsNullOrEmpty(_benchmarkAutoStatus) || _benchmarkAutoStatus.StartsWith("Останавливаю", StringComparison.Ordinal))
                _benchmarkAutoStatus = "Автоотслеживание остановлено.";
            SendSnapshot();
        }
    }

    private IProgress<BenchmarkTelemetrySample> CreateBenchmarkProgress(bool clearSamples)
    {
        if (clearSamples) _benchmarkLiveSamples.Clear();
        return new Progress<BenchmarkTelemetrySample>(sample =>
        {
            _benchmarkLiveSamples.Add(sample);
            if (_benchmarkLiveSamples.Count > 120) _benchmarkLiveSamples.RemoveAt(0);
            SendSnapshot();
        });
    }

    private async Task MonitorFocusDuringCaptureAsync(int targetProcessId, CancellationTokenSource captureCts)
    {
        int missedPolls = 0;
        try
        {
            while (!captureCts.IsCancellationRequested)
            {
                await Task.Delay(500, captureCts.Token);
                int? foregroundPid = await Task.Run(FrameTimeBenchmarkService.GetForegroundProcessId, captureCts.Token);
                if (foregroundPid == targetProcessId)
                {
                    missedPolls = 0;
                    continue;
                }
                missedPolls++;
                if (missedPolls >= 3)
                {
                    _benchmarkAutoFocusLost = true;
                    captureCts.Cancel();
                    return;
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private static bool IsAutoTrackCandidate(BenchmarkRunningProcess process)
    {
        string[] excluded =
        [
            "herotweaker", "explorer", "searchhost", "startmenuexperiencehost", "shellexperiencehost",
            "applicationframehost", "textinputhost", "lockapp", "dwm",
            "chrome", "msedge", "firefox", "opera", "brave", "vivaldi", "yandex", "browser",
            "discord", "telegram", "steam", "steamwebhelper", "epicgameslauncher", "battle.net",
            "riotclientservices", "origin", "eaapp", "ea", "updater", "windowsterminal", "cmd",
            "powershell", "code", "devenv", "notepad"
        ];
        return !excluded.Contains(process.Name, StringComparer.OrdinalIgnoreCase) &&
               !string.IsNullOrWhiteSpace(process.ExecutablePath) && process.ProcessId > 4;
    }

    private void AddBenchmarkProcess(BenchmarkRunningProcess process)
    {
        _benchmarkProcesses = _benchmarkProcesses.Where(item => item.ProcessId != process.ProcessId)
            .OrderByDescending(item => item.WorkingSetMb).Take(79).Append(process)
            .OrderByDescending(item => item.WorkingSetMb).ToArray();
    }

    private async Task RefreshUwpPackagesAsync(bool markBusy = false)
    {
        bool previousBusy = _uwpBusy;
        if (markBusy)
        {
            _uwpBusy = true;
            SendSnapshot();
        }
        try
        {
            _uwpPackages = await UwpPackageService.GetPackagesAsync();
        }
        catch (Exception ex)
        {
            SendToast($"Не удалось получить список UWP: {ex.Message}", "error");
        }
        finally
        {
            if (markBusy) _uwpBusy = previousBusy;
        }
    }

    private async Task RunUwpActionAsync(string packageName, string action)
    {
        if (_uwpBusy || _storeInstallBusy) return;
        var package = _uwpPackages.FirstOrDefault(item => string.Equals(item.Name, packageName, StringComparison.OrdinalIgnoreCase));
        if (package == null || action is not ("install" or "remove")) return;
        var install = action == "install";
        _uwpBusy = true;
        SendSnapshot();
        try
        {
            await UwpPackageService.ApplyAsync(package, install);
            if (!install)
            {
                _uwpResidueSource = package;
                _uwpResiduePackageName = package.Name;
                _uwpResidues = await UwpPackageService.FindResidualsAsync(package);
            }
            await RefreshUwpPackagesAsync();
            SendToast(install ? $"Установлено: {package.Name}" : _uwpResidues.Count > 0 ? $"Пакет удалён. Найдено остатков: {_uwpResidues.Count}; проверь список перед очисткой." : $"Пакет удалён; связанных остатков не найдено: {package.Name}", "success");
        }
        catch (Exception ex)
        {
            if (!install)
            {
                await RefreshUwpPackagesAsync();
                var stillInstalled = _uwpPackages.Any(item =>
                    item.Name.Equals(package.Name, StringComparison.OrdinalIgnoreCase) && item.IsInstalledForCurrentUser);
                if (!stillInstalled)
                {
                    _uwpResidueSource = package;
                    _uwpResiduePackageName = package.Name;
                    try { _uwpResidues = await UwpPackageService.FindResidualsAsync(package); }
                    catch { _uwpResidues = Array.Empty<UwpResidueModel>(); }
                    SendToast($"Пакет удалён не полностью: {ex.Message} Проверь список и найденные остатки.", "warning");
                }
                else
                {
                    SendToast($"Не удалось удалить UWP: {ex.Message}", "error");
                }
            }
            else
            {
                await RefreshUwpPackagesAsync();
                SendToast($"Не удалось установить UWP: {ex.Message}", "error");
            }
        }
        finally
        {
            _uwpBusy = false;
            SendSnapshot();
        }
    }

    private async Task ScanUwpResidualsAsync(string packageName)
    {
        if (_uwpBusy || _storeInstallBusy) return;
        var package = _uwpResidueSource?.Name.Equals(packageName, StringComparison.OrdinalIgnoreCase) == true
            ? _uwpResidueSource
            : _uwpPackages.FirstOrDefault(item => string.Equals(item.Name, packageName, StringComparison.OrdinalIgnoreCase));
        if (package == null) { SendToast("Пакет не найден в текущем списке.", "warning"); return; }
        _uwpBusy = true;
        SendSnapshot();
        try
        {
            _uwpResidueSource = package;
            _uwpResiduePackageName = package.Name;
            _uwpResidues = await UwpPackageService.FindResidualsAsync(package);
            SendToast(_uwpResidues.Count == 0 ? "Точных остатков приложения не найдено." : $"Найдено точных остатков: {_uwpResidues.Count}. Проверь список перед очисткой.", _uwpResidues.Count == 0 ? "success" : "progress");
        }
        catch (Exception ex)
        {
            SendToast($"Не удалось просканировать остатки UWP: {ex.Message}", "error");
        }
        finally
        {
            _uwpBusy = false;
            SendSnapshot();
        }
    }

    private async Task CleanUwpResidualsAsync(string packageName, IReadOnlyList<string> ids)
    {
        if (_uwpBusy || _storeInstallBusy) return;
        var package = _uwpResidueSource?.Name.Equals(packageName, StringComparison.OrdinalIgnoreCase) == true ? _uwpResidueSource : null;
        if (package == null || !string.Equals(_uwpResiduePackageName, packageName, StringComparison.OrdinalIgnoreCase) || ids.Count == 0) return;
        _uwpBusy = true;
        SendSnapshot();
        try
        {
            var result = await UwpPackageService.RemoveResidualsAsync(package, ids);
            string? scanError = null;
            try { _uwpResidues = await UwpPackageService.FindResidualsAsync(package); }
            catch (Exception ex) { scanError = ex.Message; }
            var backupNote = string.IsNullOrWhiteSpace(result.BackupDirectory) ? string.Empty : $" Резервная копия реестра: {result.BackupDirectory}.";
            if (scanError != null)
            {
                SendToast($"Удалено объектов: {result.Removed}, но обновить список остатков не удалось: {scanError}{backupNote}", "warning");
            }
            else if (result.Errors.Count == 0)
            {
                SendToast($"Очищено объектов: {result.Removed}. Осталось: {_uwpResidues.Count}.{backupNote}", "success");
            }
            else if (result.Removed > 0)
            {
                SendToast($"Очищено объектов: {result.Removed}. Осталось: {_uwpResidues.Count}. Не удалось удалить: {result.Errors[0]}{backupNote}", "warning");
            }
            else
            {
                SendToast($"Не удалось удалить выбранные остатки: {result.Errors[0]}", "error");
            }
        }
        catch (Exception ex) { SendToast($"Не удалось удалить остатки: {ex.Message}", "error"); }
        finally
        {
            _uwpBusy = false;
            SendSnapshot();
        }
    }

    private async Task SearchUwpStoreAsync(string packageName)
    {
        if (_storeSearchBusy || _storeInstallBusy || _uwpBusy) return;
        var package = _uwpPackages.FirstOrDefault(item => string.Equals(item.Name, packageName, StringComparison.OrdinalIgnoreCase));
        if (package is { CanSearchStore: false }) return;
        _storeSearchBusy = true;
        _storeCandidates = Array.Empty<UwpPackageService.StoreCandidate>();
        var query = package != null
            ? package.Name.Replace("Microsoft.", "", StringComparison.OrdinalIgnoreCase).Replace('.', ' ')
            : packageName.Trim();
        if (string.IsNullOrWhiteSpace(query)) { _storeSearchBusy = false; return; }
        SendSnapshot();
        SendToast($"Ищу «{query}» в официальном каталоге Microsoft Store…", "progress");
        try
        {
            _storeCandidates = await UwpPackageService.SearchMicrosoftStoreAsync(query);
            SendToast(_storeCandidates.Count == 0 ? "В официальном Microsoft Store совпадений не найдено." : $"Найдено вариантов Microsoft Store: {_storeCandidates.Count}. Выбери точное приложение.", _storeCandidates.Count == 0 ? "warning" : "success");
        }
        catch (Exception ex) { SendToast($"Поиск в Microsoft Store недоступен: {ex.Message}", "error"); }
        finally { _storeSearchBusy = false; }
    }

    private async Task InstallUwpStoreAsync(string productId)
    {
        if (_storeInstallBusy || _uwpBusy) return;
        var candidate = _storeCandidates.FirstOrDefault(item => string.Equals(item.Id, productId, StringComparison.OrdinalIgnoreCase));
        if (candidate == null) return;
        _storeInstallBusy = true;
        SendSnapshot();
        SendToast($"Устанавливаю {candidate.Name} из Microsoft Store…", "progress");
        try
        {
            await UwpPackageService.InstallFromMicrosoftStoreAsync(candidate.Id);
            await RefreshUwpPackagesAsync();
            SendToast($"Запрос на установку {candidate.Name} через Microsoft Store завершён.", "success");
        }
        catch (Exception ex) { SendToast($"Не удалось установить из Store: {ex.Message}", "error"); }
        finally
        {
            _storeInstallBusy = false;
            SendSnapshot();
        }
    }

    private async Task RunStoreRestoreAsync()
    {
        SendToast("Перерегистрирую Microsoft Store из локального пакета Windows…", "progress");
        try
        {
            await UwpPackageService.RestoreMicrosoftStoreRegistrationAsync();
            SendToast("Microsoft Store перерегистрирован для текущей учётной записи.", "success");
        }
        catch (Exception ex) { SendToast($"Не удалось восстановить Store: {ex.Message}", "error"); }
    }

    private async Task RefreshExperimentalMouseControllersAsync()
    {
        try
        {
            var previousMouseId = _selectedExperimentalMouseId;
            _experimentalMouseControllers = await HardwareLatencyService.GetUsbMouseControllerPairsAsync();
            _selectedExperimentalMouseId = previousMouseId != null &&
                _experimentalMouseControllers.Any(item => item.MouseInstanceId.Equals(previousMouseId, StringComparison.OrdinalIgnoreCase))
                    ? previousMouseId
                    : _experimentalMouseControllers.FirstOrDefault()?.MouseInstanceId;
        }
        catch (Exception ex)
        {
            _experimentalMouseControllers = Array.Empty<ExperimentalMouseControllerModel>();
            _selectedExperimentalMouseId = null;
            SendToast($"Не удалось определить мышь и её USB-контроллер: {ex.Message}", "error");
        }
    }

    private async Task ToggleExperimentalMousePriorityAsync(bool enabled)
    {
        if (_experimentalMouseBusy) return;
        var mouse = _experimentalMouseControllers.FirstOrDefault(item =>
            item.MouseInstanceId.Equals(_selectedExperimentalMouseId, StringComparison.OrdinalIgnoreCase));
        if (mouse == null)
        {
            SendToast("Не найдена мышь с PCI USB-контроллером.", "warning");
            return;
        }

        _experimentalMouseBusy = true;
        SendSnapshot();
        try
        {
            if (enabled)
            {
                await HardwareLatencyService.SetUsbHostControllerHighPriorityAsync(mouse.ControllerInstanceId, mouse.MouseInstanceId);
                _viewModel.RefreshAuditHistory();
                SendToast("Высокий IRQ-приоритет записан для USB-контроллера мыши. Перезагрузи ПК для применения.", "warning");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(mouse.RollbackTransactionId))
                {
                    SendToast("Исходное значение не сохранено HeroTweaker — откат не выполнен.", "error");
                    return;
                }

                var result = await HardwareLatencyService.RestoreUsbPriorityAsync(mouse.RollbackTransactionId);
                _viewModel.RefreshAuditHistory();
                SendToast(result.Success
                    ? "Исходный приоритет USB-контроллера восстановлен. Перезагрузи ПК для применения."
                    : result.Message, result.Success ? "success" : "error");
            }

            await RefreshExperimentalMouseControllersAsync();
        }
        catch (Exception ex) { SendToast($"Не удалось изменить IRQ-приоритет: {ex.Message}", "error"); }
        finally
        {
            _experimentalMouseBusy = false;
            SendSnapshot();
        }
    }

    private async Task RefreshBenchmarkProcessesAsync()
    {
        var previousSelection = _selectedBenchmarkProcessId;
        _benchmarkProcesses = await Task.Run(FrameTimeBenchmarkService.GetRunningProcesses);
        _selectedBenchmarkProcessId = previousSelection.HasValue && _benchmarkProcesses.Any(process => process.ProcessId == previousSelection.Value)
            ? previousSelection
            : null;
    }

    private static void Execute(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }

    private void HandleWindowAction(string action)
    {
        switch (action)
        {
            case "minimize": WindowState = WindowState.Minimized; break;
            case "maximize": WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; break;
            case "close": Close(); break;
        }
    }

    private void BeginNativeWindowDrag()
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        ReleaseCapture();
        SendMessage(handle, WmNcLButtonDown, HtCaption, IntPtr.Zero);
    }

    private const int WmNcLButtonDown = 0x00A1;
    private static readonly IntPtr HtCaption = new(2);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private static bool IsKnownCategory(string category) => category is
        "Информация" or "Диск" or "Драйверы" or "AMD GPU" or "NVIDIA GPU" or "Приложения" or
        "Developer" or "Автозагрузка" or "Сеть & Пинг" or "Приватность" or "Производительность" or
        "Службы" or "Интерфейс" or "Обновления" or "Реестр" or "Настройки" or "Профили" or "Бенчмарк" or "Починка" or "Экспериментальное";

    private static string ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static double ReadDouble(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.TryGetDouble(out var result) ? result : double.NaN;

    private static bool ReadBool(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.True;

    private static IReadOnlyList<string> ReadStringArray(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString() ?? string.Empty).Where(item => item.Length > 0).ToArray()
            : Array.Empty<string>();
}
