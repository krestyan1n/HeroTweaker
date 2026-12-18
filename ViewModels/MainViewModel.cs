using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using HeroTweaker.Core.Interfaces;
using HeroTweaker.Core.Models;
using HeroTweaker.Core.Models.Transactions;
using HeroTweaker.Core.Services;
using MessageBox = HeroTweaker.Core.Services.HeroDialog;
using HeroTweaker.ViewModels.Base;

namespace HeroTweaker.ViewModels;

public class DriveSelectModel
{
    public string RootPath { get; set; } = string.Empty;
    public string VolumeLabel { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string TotalSize { get; set; } = string.Empty;
    public string AvailableFreeSpace { get; set; } = string.Empty;
    public double UsedPercentage { get; set; }

    public double UsedRatio => Math.Clamp(UsedPercentage / 100.0, 0.005, 1.0);

    public DriveSelectModel() { }

    public DriveSelectModel(string rootPath, string volumeLabel, string displayName, string totalSize, string availableFreeSpace, double usedPercentage)
    {
        RootPath = rootPath;
        VolumeLabel = volumeLabel;
        DisplayName = displayName;
        TotalSize = totalSize;
        AvailableFreeSpace = availableFreeSpace;
        UsedPercentage = usedPercentage;
    }
}

public record HealthPenaltyItem(string Title, string ImpactText, string Category, Action FixAction);

public class MainViewModel : ObservableObject
{
    public event Action<string, string>? NotificationRaised;
    public void NotifyUser(string message, string kind = "info") => NotificationRaised?.Invoke(message, kind);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
        public MEMORYSTATUSEX() => dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out System.Runtime.InteropServices.ComTypes.FILETIME lpIdleTime, out System.Runtime.InteropServices.ComTypes.FILETIME lpKernelTime, out System.Runtime.InteropServices.ComTypes.FILETIME lpUserTime);

    private static ulong FileTimeToUInt64(System.Runtime.InteropServices.ComTypes.FILETIME ft) =>
        ((ulong)ft.dwHighDateTime << 32) | (uint)ft.dwLowDateTime;

    private ulong _prevIdleTime;
    private ulong _prevKernelTime;
    private ulong _prevUserTime;

    [DllImport("psapi.dll")]
    private static extern int EmptyWorkingSet(IntPtr hwProc);

    private readonly ObservableCollection<TweakViewModel> _allTweaks = new();
    public ICollectionView FilteredTweaks { get; }
    public ObservableCollection<TweakViewModel> DashboardTweaks { get; } = new();

    private CancellationTokenSource? _diskScanCts;
    private DispatcherTimer? _telemetryTimer;

    // === ПРОФИЛИ, ЭКСПОРТ И ЗАЩИТА ОТ СБРОСА ===
    private readonly List<CustomTweakProfile> _customProfiles = new();
    public IReadOnlyList<CustomTweakProfile> CustomProfiles => _customProfiles;
    private readonly List<DriftedTweakInfo> _driftedTweaks = new();
    public IReadOnlyList<DriftedTweakInfo> DriftedTweaks => _driftedTweaks;
    public ObservableCollection<DriftSessionRecord> DriftSessions { get; } = new();
    private DriftState _driftState = new();
    private bool _driftStateInitialized;
    private DispatcherTimer? _driftTimer;
    private bool _isDriftChecking;
    public bool IsDriftChecking { get => _isDriftChecking; private set { if (SetField(ref _isDriftChecking, value)) CommandManager.InvalidateRequerySuggested(); } }
    private bool _isDriftRestoring;
    public bool IsDriftRestoring { get => _isDriftRestoring; private set { if (SetField(ref _isDriftRestoring, value)) CommandManager.InvalidateRequerySuggested(); } }
    private string _lastDriftCheckText = "Проверка ещё не выполнялась.";
    public string LastDriftCheckText { get => _lastDriftCheckText; private set => SetField(ref _lastDriftCheckText, value); }
    private string _lastDriftSignature = string.Empty;
    public int EnabledTweakCount => _allTweaks.Count(t => t.CurrentState);
    public int DriftBaselineCount => _driftState.ExpectedTweakIds.Count;

    // === ОБНОВЛЕНИЯ GITHUB ===
    private bool _hasUpdateAvailable;
    public bool HasUpdateAvailable
    {
        get => _hasUpdateAvailable;
        set => SetField(ref _hasUpdateAvailable, value);
    }

    private string _latestVersionTag = string.Empty;
    public string LatestVersionTag
    {
        get => _latestVersionTag;
        set => SetField(ref _latestVersionTag, value);
    }

    private string _releaseUrl = string.Empty;
    public string ReleaseUrl
    {
        get => _releaseUrl;
        set => SetField(ref _releaseUrl, value);
    }

    private string _updateStatus = $"Текущая версия {UpdateCheckerService.CurrentVersion}.";
    public string UpdateStatus { get => _updateStatus; private set => SetField(ref _updateStatus, value); }
    public string AppVersionDisplay => UpdateCheckerService.CurrentVersion;
    public string AppWindowTitle => $"HeroTweaker v{AppVersionDisplay}";
    private double _updateProgress;
    public double UpdateProgress { get => _updateProgress; private set => SetField(ref _updateProgress, value); }
    private bool _isUpdateChecking;
    public bool IsUpdateChecking
    {
        get => _isUpdateChecking;
        private set
        {
            if (SetField(ref _isUpdateChecking, value))
            {
                OnPropertyChanged(nameof(UpdateActionText));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }
    private bool _isUpdateInstalling;
    public bool IsUpdateInstalling
    {
        get => _isUpdateInstalling;
        private set
        {
            if (SetField(ref _isUpdateInstalling, value))
            {
                OnPropertyChanged(nameof(UpdateActionText));
                OnPropertyChanged(nameof(CanInstallUpdate));
                OnPropertyChanged(nameof(CanInstallPreviousUpdate));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }
    public string UpdateActionText => IsUpdateChecking ? "Проверяю..." : IsUpdateInstalling ? "Установка..." : "Проверить обновления";
    private UpdateCheckResult? _availableUpdate;
    private UpdateCheckResult? _previousUpdate;
    public bool CanInstallUpdate => _availableUpdate?.CanInstall == true && HasUpdateAvailable && !IsUpdateInstalling;

    private string _releaseNotes = string.Empty;
    public string ReleaseNotes { get => _releaseNotes; private set => SetField(ref _releaseNotes, value); }

    private string _skippedVersionTag = string.Empty;
    public string SkippedVersionTag { get => _skippedVersionTag; private set => SetField(ref _skippedVersionTag, value); }

    private bool _isPreviousReleaseChecking;
    public bool IsPreviousReleaseChecking
    {
        get => _isPreviousReleaseChecking;
        private set
        {
            if (SetField(ref _isPreviousReleaseChecking, value))
            {
                OnPropertyChanged(nameof(CanInstallPreviousUpdate));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    private string _previousVersionStatus = "Предыдущая версия ещё не проверялась.";
    public string PreviousVersionStatus { get => _previousVersionStatus; private set => SetField(ref _previousVersionStatus, value); }

    private string _previousVersionTag = string.Empty;
    public string PreviousVersionTag { get => _previousVersionTag; private set => SetField(ref _previousVersionTag, value); }

    private string _previousVersionNotes = string.Empty;
    public string PreviousVersionNotes { get => _previousVersionNotes; private set => SetField(ref _previousVersionNotes, value); }

    public bool CanInstallPreviousUpdate => _previousUpdate?.CanInstall == true && !IsUpdateInstalling && !IsPreviousReleaseChecking;

    public ObservableCollection<ReleaseHistoryItem> ReleaseHistory { get; } = new();

    private bool _isReleaseHistoryLoading;
    public bool IsReleaseHistoryLoading
    {
        get => _isReleaseHistoryLoading;
        private set
        {
            if (SetField(ref _isReleaseHistoryLoading, value))
                OnPropertyChanged(nameof(ReleaseHistoryStatus));
        }
    }

    private string _releaseHistoryStatus = "История релизов загрузится при открытии настроек.";
    public string ReleaseHistoryStatus { get => _releaseHistoryStatus; private set => SetField(ref _releaseHistoryStatus, value); }

    public ICommand OpenUpdateUrlCommand { get; }
    public ICommand DismissUpdateCommand { get; }
    public ICommand CheckForUpdatesCommand { get; }
    public ICommand InstallUpdateCommand { get; }
    public ICommand SkipUpdateVersionCommand { get; }
    public ICommand ClearSkippedVersionCommand { get; }
    public ICommand CheckPreviousReleaseCommand { get; }
    public ICommand InstallPreviousVersionCommand { get; }

    // === СОСТОЯНИЕ ЗАГРУЗКИ (SPLASH SCREEN) ===
    private bool _isAppLoading = true;
    public bool IsAppLoading { get => _isAppLoading; set => SetField(ref _isAppLoading, value); }

    private string _splashStatus = "Инициализация модулей Hero Engineering...";
    public string SplashStatus { get => _splashStatus; set => SetField(ref _splashStatus, value); }

    private double _splashProgress = 15;
    public double SplashProgress { get => _splashProgress; set => SetField(ref _splashProgress, value); }

    private SystemInfoModel? _sysInfo;
    public SystemInfoModel? SysInfo { get => _sysInfo; set => SetField(ref _sysInfo, value); }

    // === ВИДИМОСТЬ ВКЛАДОК ===
    public bool IsDashboardVisible => SelectedCategory == "Информация";
    public bool IsDiskVisible => SelectedCategory == "Диск";
    public bool IsDriversVisible => SelectedCategory == "Драйверы";
    public bool IsAppsVisible => SelectedCategory == "Приложения";
    public bool IsDeveloperVisible => SelectedCategory == "Developer";
    public bool IsStartupVisible => SelectedCategory == "Автозагрузка";
    public bool IsNetworkVisible => SelectedCategory == "Сеть & Пинг";
    public bool IsAmdGpuVisible => SelectedCategory == "AMD GPU";
    public bool IsNvidiaGpuVisible => SelectedCategory == "NVIDIA GPU";
    public bool IsGpuAuditVisible => IsAmdGpuVisible || IsNvidiaGpuVisible;
    private int _gpuModuleTabIndex;
    public int GpuModuleTabIndex
    {
        get => _gpuModuleTabIndex;
        set
        {
            if (!SetField(ref _gpuModuleTabIndex, value)) return;
            OnPropertyChanged(nameof(IsGpuOverviewVisible));
            OnPropertyChanged(nameof(IsGpuProfilesVisible));
            OnPropertyChanged(nameof(IsGpuDiagnosticsVisible));
            OnPropertyChanged(nameof(IsGpuDriverVisible));
        }
    }
    public bool IsGpuOverviewVisible => GpuModuleTabIndex == 0;
    public bool IsGpuProfilesVisible => GpuModuleTabIndex == 1;
    public bool IsGpuDiagnosticsVisible => GpuModuleTabIndex == 2;
    public bool IsGpuDriverVisible => GpuModuleTabIndex == 3;
    public bool IsBenchmarkVisible => SelectedCategory == "Бенчмарк";
    public bool IsSettingsVisible => SelectedCategory == "Настройки";
    public bool IsProfilesVisible => SelectedCategory == "Профили";
    public bool IsCompatibilityRepairVisible => SelectedCategory == "Починка";
    public bool IsExperimentalVisible => SelectedCategory == "Экспериментальное";
    public bool IsTweaksVisible => !IsDashboardVisible && !IsDiskVisible && !IsRegistryVisible && !IsDriversVisible && !IsAppsVisible && !IsSettingsVisible && !IsProfilesVisible && !IsDeveloperVisible && !IsStartupVisible && !IsNetworkVisible && !IsGpuAuditVisible && !IsBenchmarkVisible && !IsCompatibilityRepairVisible && !IsExperimentalVisible;
    public bool IsSearchVisible => IsTweaksVisible;

    public string CategorySubtitle => SelectedCategory switch
    {
        "Информация" => "Общее состояние операционной системы, телеметрия в реальном времени и быстрые твики",
        "Диск" => "Интерактивный анализ накопителей DiskTree и глубокая очистка системных кэшей",
        "Реестр" => "Диагностика реестра по журналам Windows, отчётам WER и состоянию служб и драйверов",
        "Драйверы" => "Поиск обновлений Windows Update, экспорт INF-пакетов и пакетная установка Visual C++",
        "Приложения" => "Каталог проверенного софта Winget, умный деинсталлятор и восстановление UWP Store",
        "Developer" => "Аудит окружения разработки: компиляторы, разрешение бинарников и чистка дубликатов PATH",
        "Автозагрузка" => "Оптимизация времени холодного старта ПК и управление фоновыми автозапускаемыми службами",
        "Сеть & Пинг" => "Выбор адаптера, сетевой реаниматор, DNS бенчмарк и сверхнизкая задержка Nagle",
        "AMD GPU" => "Аудит AMD-адаптера: конфигурация Windows, память видеокарты и готовность к диагностике производительности",
        "NVIDIA GPU" => "Аудит NVIDIA-адаптера: конфигурация Windows, память видеокарты и готовность к диагностике производительности",
        "Бенчмарк" => "Захват выбранной запущенной игры: PresentMon, нагрузка CPU/RAM/GPU и доступные датчики",
        "Починка" => "Возврат системных параметров, которые могли повлиять на запуск игр и приложений",
        "Экспериментальное" => "Экспериментальные твики, ручные аппаратные параметры и удаление BitLocker",
        "Настройки" => "Выбор цветовой палитры интерфейса, управление снимками реестра и кэшем",
        "Профили" => "Пресеты, пользовательские профили, экспорт/импорт и защита настроек от сброса после обновлений",
        _ => "Управление и глубокая оптимизация параметров операционной системы"
    };

    // === ТЕЛЕМЕТРИЯ, SPARKLINE И СХЕМА ПИТАНИЯ ===
    private double _realTimeCpuUsage = 14.0;
    public double RealTimeCpuUsage { get => _realTimeCpuUsage; set => SetField(ref _realTimeCpuUsage, value); }

    private double _realTimeRamUsage = 38.0;
    public double RealTimeRamUsage { get => _realTimeRamUsage; set => SetField(ref _realTimeRamUsage, value); }

    private string _ramDetailsFormatted = "0 ГБ / 0 ГБ";
    public string RamDetailsFormatted { get => _ramDetailsFormatted; set => SetField(ref _ramDetailsFormatted, value); }

    private PathGeometry? _cpuChartGeometry;
    public PathGeometry? CpuChartGeometry { get => _cpuChartGeometry; set => SetField(ref _cpuChartGeometry, value); }

    private PathGeometry? _ramChartGeometry;
    public PathGeometry? RamChartGeometry { get => _ramChartGeometry; set => SetField(ref _ramChartGeometry, value); }

    private readonly List<double> _cpuHistory = new();
    private readonly List<double> _ramHistory = new();
    public IReadOnlyList<double> CpuHistory => _cpuHistory.ToArray();
    public IReadOnlyList<double> RamHistory => _ramHistory.ToArray();

    private string _activePowerPlanName = "Сбалансированная";
    public string ActivePowerPlanName { get => _activePowerPlanName; set => SetField(ref _activePowerPlanName, value); }

    public ICommand EnableUltimatePerformanceCommand { get; }

    // === АВАРИЙНЫЕ СИСТЕМНЫЕ ИНСТРУМЕНТЫ ===
    public ICommand RunSfcScanCommand { get; }
    public ICommand RunDismRestoreCommand { get; }

    // === ДЕТАЛИЗАЦИЯ HEALTH SCORE ===
    private int _systemHealthScore = 70;
    public int SystemHealthScore { get => _systemHealthScore; set => SetField(ref _systemHealthScore, value); }

    private string _systemHealthStatusText = "Анализ состояния системы...";
    public string SystemHealthStatusText { get => _systemHealthStatusText; set => SetField(ref _systemHealthStatusText, value); }

    private bool _isHealthDetailsOpen;
    public bool IsHealthDetailsOpen { get => _isHealthDetailsOpen; set => SetField(ref _isHealthDetailsOpen, value); }

    public ObservableCollection<HealthPenaltyItem> HealthPenaltyItems { get; } = new();
    public ICommand ToggleHealthDetailsCommand { get; }

    private int _activeTweaksCount;
    public int ActiveTweaksCount { get => _activeTweaksCount; set => SetField(ref _activeTweaksCount, value); }

    private int _disabledServicesCount;
    public int DisabledServicesCount { get => _disabledServicesCount; set => SetField(ref _disabledServicesCount, value); }

    private string _freedSpaceFormatted = "0 МБ";
    public string FreedSpaceFormatted { get => _freedSpaceFormatted; set => SetField(ref _freedSpaceFormatted, value); }

    public ObservableCollection<RecommendationModel> SystemRecommendations { get; } = new();

    // === СЕТЬ: АДАПТЕРЫ И DNS ===
    public ObservableCollection<NetworkAdapterInfo> AvailableAdapters { get; } = new();

    // === GPU AUDIT: безопасная диагностика без неофициальных драйверных твиков ===
    public ObservableCollection<GpuAdapterInfo> GpuAdapters { get; } = new();
    public ObservableCollection<GpuAuditCheck> GpuAuditChecks { get; } = new();
    public ObservableCollection<GpuAuditCheck> GpuWindowsChecks { get; } = new();
    public ObservableCollection<GpuGameProfile> GpuGameProfiles { get; } = new();

    private bool _hasAmdGpu;
    public bool HasAmdGpu
    {
        get => _hasAmdGpu;
        private set
        {
            if (SetField(ref _hasAmdGpu, value))
                OnPropertyChanged(nameof(HasSupportedGpu));
        }
    }

    private bool _hasNvidiaGpu;
    public bool HasNvidiaGpu
    {
        get => _hasNvidiaGpu;
        private set
        {
            if (SetField(ref _hasNvidiaGpu, value))
                OnPropertyChanged(nameof(HasSupportedGpu));
        }
    }

    public bool HasSupportedGpu => HasAmdGpu || HasNvidiaGpu;

    // === ИЗМЕРЕНИЯ ПРОИЗВОДИТЕЛЬНОСТИ ===
    private FrameTimeBenchmarkResult? _benchmarkBaseline;
    public FrameTimeBenchmarkResult? BenchmarkBaseline { get => _benchmarkBaseline; private set => SetField(ref _benchmarkBaseline, value); }
    private FrameTimeBenchmarkResult? _benchmarkAfter;
    public FrameTimeBenchmarkResult? BenchmarkAfter { get => _benchmarkAfter; private set => SetField(ref _benchmarkAfter, value); }
    private FrameTimeBenchmarkResult? _benchmarkAutoResult;
    public FrameTimeBenchmarkResult? BenchmarkAutoResult { get => _benchmarkAutoResult; private set => SetField(ref _benchmarkAutoResult, value); }
    private BenchmarkOverheadTestResult? _benchmarkOverheadTest;
    public BenchmarkOverheadTestResult? BenchmarkOverheadTest { get => _benchmarkOverheadTest; private set => SetField(ref _benchmarkOverheadTest, value); }
    public bool HasBenchmarkBaseline => BenchmarkBaseline != null;
    public bool HasBenchmarkAfter => BenchmarkAfter != null;
    public bool HasBenchmarkComparison => BenchmarkBaseline != null && BenchmarkAfter != null;
    public string BenchmarkAverageFpsDelta => HasBenchmarkComparison
        ? $"{BenchmarkAfter!.AverageFps - BenchmarkBaseline!.AverageFps:+0.0;-0.0;0.0} FPS"
        : "Нет второго замера";
    public string BenchmarkTelemetryComparisonText => !HasBenchmarkComparison
        ? "Снимите оба замера, чтобы увидеть изменения системной и GPU-телеметрии."
        : string.Join("   ·   ", new[]
        {
            CompareTelemetry("CPU игры", BenchmarkBaseline!.AverageGameCpuPercent, BenchmarkAfter!.AverageGameCpuPercent, "%", "F1"),
            CompareTelemetry("RAM игры", BenchmarkBaseline.AverageGameWorkingSetMb, BenchmarkAfter.AverageGameWorkingSetMb, "МБ", "F0"),
            CompareTelemetry("GPU игры", BenchmarkBaseline.AverageGameGpuEnginePercent, BenchmarkAfter.AverageGameGpuEnginePercent, "%", "F1"),
            CompareTelemetry("GPU load", BenchmarkBaseline.AverageGpuLoadPercent, BenchmarkAfter.AverageGpuLoadPercent, "%", "F1"),
            CompareTelemetry("GPU temp", BenchmarkBaseline.AverageGpuTemperatureC, BenchmarkAfter.AverageGpuTemperatureC, "°C", "F1"),
            CompareTelemetry("GPU power", BenchmarkBaseline.AverageGpuPowerWatts, BenchmarkAfter.AverageGpuPowerWatts, "Вт", "F0"),
            CompareTelemetry("CPU системы", BenchmarkBaseline.AverageSystemCpuPercent, BenchmarkAfter.AverageSystemCpuPercent, "%", "F1"),
            CompareTelemetry("RAM системы", BenchmarkBaseline.AverageSystemUsedMemoryGb, BenchmarkAfter.AverageSystemUsedMemoryGb, "ГБ", "F1")
        });

    public string BenchmarkComparisonWarnings
    {
        get
        {
            if (!HasBenchmarkComparison) return string.Empty;
            var baseline = BenchmarkBaseline!;
            var after = BenchmarkAfter!;
            var warnings = new List<string>();
            if (!string.Equals(baseline.ExecutableName, after.ExecutableName, StringComparison.OrdinalIgnoreCase))
                warnings.Add("Замеры выполнены на разных процессах или играх.");
            if (!string.IsNullOrWhiteSpace(baseline.ScreenResolution) && !string.IsNullOrWhiteSpace(after.ScreenResolution)
                && !string.Equals(baseline.ScreenResolution, after.ScreenResolution, StringComparison.OrdinalIgnoreCase))
                warnings.Add($"Разрешение экрана отличается: {baseline.ScreenResolution} → {after.ScreenResolution}.");
            if (baseline.RefreshRateHz.HasValue && after.RefreshRateHz.HasValue && baseline.RefreshRateHz != after.RefreshRateHz)
                warnings.Add($"Частота обновления отличается: {baseline.RefreshRateHz} → {after.RefreshRateHz} Гц.");
            if (!string.IsNullOrWhiteSpace(baseline.GpuAdapterName) && !string.IsNullOrWhiteSpace(after.GpuAdapterName)
                && !string.Equals(baseline.GpuAdapterName, after.GpuAdapterName, StringComparison.OrdinalIgnoreCase))
                warnings.Add($"Видеоадаптер отличается: {baseline.GpuAdapterName} → {after.GpuAdapterName}.");
            if (baseline.DurationSeconds > 0 && after.DurationSeconds > 0 && baseline.DurationSeconds != after.DurationSeconds)
                warnings.Add($"Длительность прогона отличается: {baseline.DurationSeconds} с → {after.DurationSeconds} с.");
            if (baseline.RunsCount != after.RunsCount)
                warnings.Add($"Количество прогонов отличается: {baseline.RunsCount} → {after.RunsCount}.");
            return string.Join(" ", warnings);
        }
    }

    private int _benchmarkRunCount = 3;
    public int BenchmarkRunCount
    {
        get => _benchmarkRunCount;
        set => SetField(ref _benchmarkRunCount, Math.Clamp(value, 1, 3));
    }

    private static string CompareTelemetry(string label, double? before, double? after, string unit, string format)
    {
        if (!before.HasValue || !after.HasValue) return $"{label}: недоступно";
        var delta = after.Value - before.Value;
        var deltaUnit = unit == "%" ? "п.п." : unit;
        return $"{label}: {before.Value.ToString(format)} {unit} → {after.Value.ToString(format)} {unit} (Δ {delta:+0.0;-0.0;0.0} {deltaUnit})";
    }
    private bool _isBenchmarkCapturing;
    public bool IsBenchmarkCapturing { get => _isBenchmarkCapturing; private set => SetField(ref _isBenchmarkCapturing, value); }
    private string _benchmarkStatus = "Выберите приложение из списка или запустите автомонитор.";
    public string BenchmarkStatus { get => _benchmarkStatus; private set => SetField(ref _benchmarkStatus, value); }
    private int _benchmarkDurationSeconds = 60;
    public int BenchmarkDurationSeconds { get => _benchmarkDurationSeconds; set => SetField(ref _benchmarkDurationSeconds, Math.Clamp(value, 15, 600)); }

    private GpuAdapterInfo? _activeGpuAdapter;
    public GpuAdapterInfo? ActiveGpuAdapter { get => _activeGpuAdapter; private set => SetField(ref _activeGpuAdapter, value); }
    private GpuTweaksStateModel _gpuTweaksState = new();
    public GpuTweaksStateModel GpuTweaksState { get => _gpuTweaksState; private set => SetField(ref _gpuTweaksState, value); }
    private bool _isGpuTweaksBusy;
    public bool IsGpuTweaksBusy { get => _isGpuTweaksBusy; private set => SetField(ref _isGpuTweaksBusy, value); }

    private string _gpuAuditStatus = "Ожидание аппаратного аудита";
    public string GpuAuditStatus { get => _gpuAuditStatus; private set => SetField(ref _gpuAuditStatus, value); }

    private string _gpuNvidiaApiStatus = "Ожидание проверки NVIDIA NVML";
    public string GpuNvidiaApiStatus { get => _gpuNvidiaApiStatus; private set => SetField(ref _gpuNvidiaApiStatus, value); }

    private bool _isAmdGpuTuningAvailable;
    public bool IsAmdGpuTuningAvailable { get => _isAmdGpuTuningAvailable; private set => SetField(ref _isAmdGpuTuningAvailable, value); }

    private bool _isAmdGpuTuningBusy;
    public bool IsAmdGpuTuningBusy
    {
        get => _isAmdGpuTuningBusy;
        private set
        {
            if (SetField(ref _isAmdGpuTuningBusy, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }

    private string _amdGpuTuningStatus = "Параметры управления ещё не считаны из AMD-драйвера.";
    public string AmdGpuTuningStatus { get => _amdGpuTuningStatus; private set => SetField(ref _amdGpuTuningStatus, value); }

    private double _amdGpuMinFrequency;
    public double AmdGpuMinFrequency { get => _amdGpuMinFrequency; set => SetField(ref _amdGpuMinFrequency, value); }

    private double _amdGpuMaxFrequency;
    public double AmdGpuMaxFrequency { get => _amdGpuMaxFrequency; set => SetField(ref _amdGpuMaxFrequency, value); }

    private double _amdGpuMinFrequencyLimit;
    public double AmdGpuMinFrequencyLimit { get => _amdGpuMinFrequencyLimit; private set => SetField(ref _amdGpuMinFrequencyLimit, value); }

    private double _amdGpuMaxFrequencyLimit;
    public double AmdGpuMaxFrequencyLimit { get => _amdGpuMaxFrequencyLimit; private set => SetField(ref _amdGpuMaxFrequencyLimit, value); }
    private double _amdGpuMinFrequencyStep = 1;
    public double AmdGpuMinFrequencyStep { get => _amdGpuMinFrequencyStep; private set => SetField(ref _amdGpuMinFrequencyStep, value); }
    private double _amdGpuMaxFrequencyStep = 1;
    public double AmdGpuMaxFrequencyStep { get => _amdGpuMaxFrequencyStep; private set => SetField(ref _amdGpuMaxFrequencyStep, value); }

    private bool _isAmdPowerLimitAvailable;
    public bool IsAmdPowerLimitAvailable { get => _isAmdPowerLimitAvailable; private set => SetField(ref _isAmdPowerLimitAvailable, value); }
    private string _amdPowerLimitStatus = "Лимит мощности ещё не считан из драйвера.";
    public string AmdPowerLimitStatus { get => _amdPowerLimitStatus; private set => SetField(ref _amdPowerLimitStatus, value); }
    private double _amdPowerLimit;
    public double AmdPowerLimit { get => _amdPowerLimit; set => SetField(ref _amdPowerLimit, value); }
    private double _amdPowerLimitMin;
    public double AmdPowerLimitMin { get => _amdPowerLimitMin; private set => SetField(ref _amdPowerLimitMin, value); }
    private double _amdPowerLimitMax;
    public double AmdPowerLimitMax { get => _amdPowerLimitMax; private set => SetField(ref _amdPowerLimitMax, value); }
    private double _amdPowerLimitStep = 1;
    public double AmdPowerLimitStep { get => _amdPowerLimitStep; private set => SetField(ref _amdPowerLimitStep, value); }
    private bool _isAmdVramFrequencyAvailable;
    public bool IsAmdVramFrequencyAvailable { get => _isAmdVramFrequencyAvailable; private set => SetField(ref _isAmdVramFrequencyAvailable, value); }
    private string _amdVramStatus = "Частота видеопамяти ещё не считана из драйвера.";
    public string AmdVramStatus { get => _amdVramStatus; private set => SetField(ref _amdVramStatus, value); }
    private double _amdVramFrequency;
    public double AmdVramFrequency { get => _amdVramFrequency; set => SetField(ref _amdVramFrequency, value); }
    private double _amdVramFrequencyMin;
    public double AmdVramFrequencyMin { get => _amdVramFrequencyMin; private set => SetField(ref _amdVramFrequencyMin, value); }
    private double _amdVramFrequencyMax;
    public double AmdVramFrequencyMax { get => _amdVramFrequencyMax; private set => SetField(ref _amdVramFrequencyMax, value); }
    private double _amdVramFrequencyStep = 1;
    public double AmdVramFrequencyStep { get => _amdVramFrequencyStep; private set => SetField(ref _amdVramFrequencyStep, value); }

    private NetworkAdapterInfo? _selectedAdapter;
    public NetworkAdapterInfo? SelectedAdapter
    {
        get => _selectedAdapter;
        set
        {
            if (SetField(ref _selectedAdapter, value))
            {
                OnAdapterSelectionChanged();
            }
        }
    }

    public ObservableCollection<DnsServerItem> DnsServers { get; } = new(NetworkOptimizerService.GetPredefinedDnsList());

    private bool _isDnsBenchmarking;
    public bool IsDnsBenchmarking { get => _isDnsBenchmarking; set => SetField(ref _isDnsBenchmarking, value); }

    private bool _isNagleEnabled;
    public bool IsNagleEnabled { get => _isNagleEnabled; set => SetField(ref _isNagleEnabled, value); }

    // === АВТОЗАГРУЗКА ===
    public ObservableCollection<StartupItemModel> StartupItems { get; } = new();
    private bool _isStartupScanning;
    public bool IsStartupScanning { get => _isStartupScanning; set => SetField(ref _isStartupScanning, value); }

    public int StartupCount => StartupItems.Count;
    public int HighImpactStartupCount => StartupItems.Count(i => i.IsEnabled && i.Impact == StartupImpact.High);

    // === ДИСК & ОЧИСТКА ===
    private int _diskSubTabIndex = 0;
    public int DiskSubTabIndex
    {
        get => _diskSubTabIndex;
        set
        {
            if (SetField(ref _diskSubTabIndex, value))
            {
                OnPropertyChanged(nameof(IsDiskTreeSubTabVisible));
                OnPropertyChanged(nameof(IsDiskCleanupSubTabVisible));

                if (value == 1)
                {
                    _ = RefreshCleanupScanAsync();
                }
            }
        }
    }

    public bool IsDiskTreeSubTabVisible => DiskSubTabIndex == 0;
    public bool IsDiskCleanupSubTabVisible => DiskSubTabIndex == 1;

    public ObservableCollection<CleanupCategoryModel> CleanupCategories { get; } = new(DiskCleanupService.GetDefaultCategories());

    private bool _isScanningCleanable;
    public bool IsScanningCleanable { get => _isScanningCleanable; set => SetField(ref _isScanningCleanable, value); }

    private string _cleanupOperationText = string.Empty;
    public string CleanupOperationText { get => _cleanupOperationText; set => SetField(ref _cleanupOperationText, value); }

    public string TotalCleanableFormatted
    {
        get
        {
            long total = CleanupCategories.Where(c => c.IsSelected).Sum(c => c.SizeBytes);
            return DiskItemModel.FormatBytes(total);
        }
    }

    public ObservableCollection<DiskItemModel> AllSunburstSlices { get; } = new();
    public ObservableCollection<DiskItemModel> Level1ListItems { get; } = new();
    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = new();
    public ObservableCollection<DriveSelectModel> AvailableDrives { get; } = new();

    private bool _isLoadingAvailableDrives;
    public bool IsLoadingAvailableDrives
    {
        get => _isLoadingAvailableDrives;
        private set
        {
            if (SetField(ref _isLoadingAvailableDrives, value))
                OnPropertyChanged(nameof(DriveInventoryStatus));
        }
    }

    public string DriveInventoryStatus => IsLoadingAvailableDrives
        ? "Поиск доступных накопителей…"
        : AvailableDrives.Count == 0
            ? "Готовые тома не найдены. Подключите диск или нажмите «Обновить» в разделе DiskTree."
            : string.Empty;

    private DiskItemModel? _hoveredDiskItem;
    public DiskItemModel? HoveredDiskItem { get => _hoveredDiskItem; set => SetField(ref _hoveredDiskItem, value); }

    private string _currentDiskPath = @"C:\";
    public string CurrentDiskPath { get => _currentDiskPath; set => SetField(ref _currentDiskPath, value); }

    private string _currentDiskFolderName = "C:\\";
    public string CurrentDiskFolderName
    {
        get => _currentDiskFolderName;
        set
        {
            if (SetField(ref _currentDiskFolderName, value))
                OnPropertyChanged(nameof(FolderNameText));
        }
    }

    private string _currentDiskTotalFormatted = "0 Б";
    public string CurrentDiskTotalFormatted
    {
        get => _currentDiskTotalFormatted;
        set
        {
            if (SetField(ref _currentDiskTotalFormatted, value))
                OnPropertyChanged(nameof(TotalSizeText));
        }
    }

    public string TotalSizeText => CurrentDiskTotalFormatted;
    public string FolderNameText => CurrentDiskFolderName;

    private bool _isDiskScanning;
    public bool IsDiskScanning { get => _isDiskScanning; set => SetField(ref _isDiskScanning, value); }

    public bool CanGoUpDisk => !string.IsNullOrEmpty(CurrentDiskPath) && Directory.GetParent(CurrentDiskPath) != null;

    private string _diskCacheFormatted = "0 КБ";
    public string DiskCacheFormatted { get => _diskCacheFormatted; set => SetField(ref _diskCacheFormatted, value); }

    private bool _isDiskCacheEnabled = DiskCacheService.IsCacheEnabled;
    public bool IsDiskCacheEnabled
    {
        get => _isDiskCacheEnabled;
        set
        {
            if (!SetField(ref _isDiskCacheEnabled, value)) return;
            DiskCacheService.SetCacheEnabled(value);
            UpdateCacheSizeDisplay();
        }
    }

    // === DEVELOPER DOCTOR ===
    public ObservableCollection<DevEnvironmentComponent> DevComponents { get; } = new();
    public ObservableCollection<PathEntryItem> PathEntries { get; } = new();

    private bool _isDevScanning;
    public bool IsDevScanning
    {
        get => _isDevScanning;
        set
        {
            if (SetField(ref _isDevScanning, value))
                OnPropertyChanged(nameof(DevScanButtonText));
        }
    }

    public string DevScanButtonText => IsDevScanning ? "⏳ Сканирование..." : "🔄 Пересканировать";

    private int _devBrokenPathsCount;
    public int DevBrokenPathsCount
    {
        get => _devBrokenPathsCount;
        set
        {
            if (SetField(ref _devBrokenPathsCount, value))
                OnPropertyChanged(nameof(HasBrokenPaths));
        }
    }

    public bool HasBrokenPaths => DevBrokenPathsCount > 0;

    private string _inspectCommandInput = "python";
    public string InspectCommandInput
    {
        get => _inspectCommandInput;
        set
        {
            if (SetField(ref _inspectCommandInput, value))
            {
                InspectResult = null;
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    private CommandResolutionResult? _inspectResult;
    public CommandResolutionResult? InspectResult
    {
        get => _inspectResult;
        set
        {
            if (SetField(ref _inspectResult, value))
                OnPropertyChanged(nameof(HasInspectResult));
        }
    }

    public bool HasInspectResult => InspectResult != null;

    // === ПРИЛОЖЕНИЯ ===
    private int _appsSubTabIndex = 0;
    public int AppsSubTabIndex
    {
        get => _appsSubTabIndex;
        set
        {
            if (SetField(ref _appsSubTabIndex, value))
            {
                OnPropertyChanged(nameof(IsCatalogSubTabVisible));
                OnPropertyChanged(nameof(IsInstalledSubTabVisible));
                OnPropertyChanged(nameof(IsRestoreSubTabVisible));
            }
        }
    }

    public bool IsCatalogSubTabVisible => AppsSubTabIndex == 0;
    public bool IsInstalledSubTabVisible => AppsSubTabIndex == 1;
    public bool IsRestoreSubTabVisible => AppsSubTabIndex == 2;

    public ObservableCollection<CatalogAppModel> CatalogApps { get; } = new(AppManagerService.GetCatalogApps());
    public ObservableCollection<InstalledProgramModel> InstalledPrograms { get; } = new();
    public ObservableCollection<AppLeftoverModel> AppLeftovers { get; } = new();
    public ICollectionView FilteredInstalledPrograms { get; }

    private bool _isAppsRefreshing;
    public bool IsAppsRefreshing
    {
        get => _isAppsRefreshing;
        private set
        {
            if (SetField(ref _isAppsRefreshing, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }

    private readonly List<InstalledProgramModel> _recentlyRemovedPrograms = new();
    public int RecentlyRemovedAppCount => _recentlyRemovedPrograms.Count;
    public IReadOnlyList<string> RecentlyRemovedAppNames =>
        _recentlyRemovedPrograms.Select(program => program.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();

    public int SelectedUninstallCount => InstalledPrograms.Count(program => program.IsSelected);
    public int SelectedLeftoverCount => AppLeftovers.Count(item => item.IsSelected);
    public bool HasAppLeftovers => AppLeftovers.Count > 0;

    private string _appsSearchText = string.Empty;
    public string AppsSearchText
    {
        get => _appsSearchText;
        set
        {
            if (SetField(ref _appsSearchText, value))
                FilteredInstalledPrograms?.Refresh();
        }
    }

    // === НАСТРОЙКИ & ТЕМЫ ===
    public ObservableCollection<ThemeModel> AvailableThemes { get; } = new(ThemeService.GetThemes());

    private string _selectedThemeId = ThemeService.GetSavedThemeId();
    public string SelectedThemeId
    {
        get => _selectedThemeId;
        set
        {
            if (SetField(ref _selectedThemeId, value))
                ThemeService.ApplyTheme(value);
        }
    }

    // === АУДИТ ===
    public ObservableCollection<TransactionRecord> AuditHistory { get; } = new();

    private bool _isHistoryOpen;
    public bool IsHistoryOpen { get => _isHistoryOpen; set => SetField(ref _isHistoryOpen, value); }

    // === ДРАЙВЕРЫ & КОНСОЛЬ ===
    public event Action? DriverStateChanged;
    private void NotifyDriverStateChanged() => DriverStateChanged?.Invoke();

    public ObservableCollection<LogEntry> ConsoleLogs { get; } = new();
    private bool _isConsoleRunning;
    public bool IsConsoleRunning { get => _isConsoleRunning; set => SetField(ref _isConsoleRunning, value); }

    private double _driverProgress;
    public double DriverProgress { get => _driverProgress; set => SetField(ref _driverProgress, value); }

    public ObservableCollection<DriverUpdateSelectModel> FoundDriverUpdates { get; } = new();

    public int SelectedDriverUpdateCount => FoundDriverUpdates.Count(item => item.IsSelected);
    public bool HasSelectedDriverUpdates => SelectedDriverUpdateCount > 0;

    private bool _isDriverInstalling;
    public bool IsDriverInstalling
    {
        get => _isDriverInstalling;
        set
        {
            if (SetField(ref _isDriverInstalling, value))
            {
                OnPropertyChanged(nameof(CanCancelDriverInstall));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    private string _driverInstallMessage = string.Empty;
    public string DriverInstallMessage { get => _driverInstallMessage; set => SetField(ref _driverInstallMessage, value); }

    private string _driverInstallPhaseName = "idle";
    public string DriverInstallPhaseName { get => _driverInstallPhaseName; set => SetField(ref _driverInstallPhaseName, value); }

    private bool _driverRebootRequired;
    public bool DriverRebootRequired { get => _driverRebootRequired; set => SetField(ref _driverRebootRequired, value); }

    private CancellationTokenSource? _driverInstallCts;
    public bool CanCancelDriverInstall => IsDriverInstalling && _driverInstallCts is { IsCancellationRequested: false };

    private bool _hasDriverUpdates;
    public bool HasDriverUpdates
    {
        get => _hasDriverUpdates;
        set => SetField(ref _hasDriverUpdates, value);
    }

    private string _foundDriversStatusText = string.Empty;
    public string FoundDriversStatusText
    {
        get => _foundDriversStatusText;
        set => SetField(ref _foundDriversStatusText, value);
    }

    public ICommand InstallDriverUpdatesCommand { get; }
    public ICommand CancelDriverInstallCommand { get; }

    // === СТАТУС & ПОИСК ===
    private bool _isGlobalBusy;
    public bool IsGlobalBusy { get => _isGlobalBusy; set => SetField(ref _isGlobalBusy, value); }

    private string _statusMessage = string.Empty;
    public string StatusMessage { get => _statusMessage; set => SetField(ref _statusMessage, value); }

    private double _progressValue;
    public double ProgressValue { get => _progressValue; set => SetField(ref _progressValue, value); }

    private bool _isProgressIndeterminate;
    public bool IsProgressIndeterminate { get => _isProgressIndeterminate; set => SetField(ref _isProgressIndeterminate, value); }

    // === ЛОАДБАР ПРИМЕНЕНИЯ ТВИКОВ ===
    private bool _isTweakApplying;
    public bool IsTweakApplying { get => _isTweakApplying; set => SetField(ref _isTweakApplying, value); }

    private string _tweakApplyStatus = string.Empty;
    public string TweakApplyStatus { get => _tweakApplyStatus; set => SetField(ref _tweakApplyStatus, value); }

    private string _tweakApplyTone = "running";
    public string TweakApplyTone { get => _tweakApplyTone; set => SetField(ref _tweakApplyTone, value); }

    private double _tweakApplyProgress;
    public double TweakApplyProgress { get => _tweakApplyProgress; set => SetField(ref _tweakApplyProgress, value); }

    private int _tweakApplyDone;
    public int TweakApplyDone { get => _tweakApplyDone; set => SetField(ref _tweakApplyDone, value); }

    private int _tweakApplyTotal;
    public int TweakApplyTotal { get => _tweakApplyTotal; set => SetField(ref _tweakApplyTotal, value); }

    private string _searchText = string.Empty;
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetField(ref _searchText, value))
                FilteredTweaks.Refresh();
        }
    }

    private string _selectedCategory = "Информация";
    public string SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetField(ref _selectedCategory, value))
            {
                OnPropertyChanged(nameof(IsDashboardVisible));
                OnPropertyChanged(nameof(IsDiskVisible));
                OnPropertyChanged(nameof(IsRegistryVisible));
                OnPropertyChanged(nameof(IsDriversVisible));
                OnPropertyChanged(nameof(IsAppsVisible));
                OnPropertyChanged(nameof(IsDeveloperVisible));
                OnPropertyChanged(nameof(IsStartupVisible));
                OnPropertyChanged(nameof(IsNetworkVisible));
                OnPropertyChanged(nameof(IsAmdGpuVisible));
                OnPropertyChanged(nameof(IsNvidiaGpuVisible));
                OnPropertyChanged(nameof(IsGpuAuditVisible));
                OnPropertyChanged(nameof(IsBenchmarkVisible));
                OnPropertyChanged(nameof(IsSettingsVisible));
                OnPropertyChanged(nameof(IsProfilesVisible));
                OnPropertyChanged(nameof(IsCompatibilityRepairVisible));
                OnPropertyChanged(nameof(IsExperimentalVisible));
                OnPropertyChanged(nameof(IsTweaksVisible));
                OnPropertyChanged(nameof(IsSearchVisible));
                OnPropertyChanged(nameof(CategorySubtitle));
                if (IsTweaksVisible || IsExperimentalVisible)
                    FilteredTweaks.Refresh();

                if (value == "Информация")
                {
                    RefreshAvailableDrives();
                    RefreshPowerPlan();
                    _ = RecalculateHealthScoreAsync();
                }
                else if (value == "Диск")
                {
                    RefreshAvailableDrives();
                    CheckDiskCachePrompt();
                    if (DiskSubTabIndex == 0)
                        _ = NavigateDiskToPathAsync(CurrentDiskPath);
                    else
                        _ = RefreshCleanupScanAsync();
                }
                else if (value == "Developer" && DevComponents.Count == 0)
                {
                    _ = RefreshDeveloperDoctorAsync();
                }
                else if (value == "Автозагрузка" && StartupItems.Count == 0)
                {
                    _ = RefreshStartupItemsAsync();
                }
                else if (value == "Сеть & Пинг")
                {
                    RefreshNetworkAdapters();
                    _ = BenchmarkDnsCommandAction();
                }
                else if (IsGpuAuditVisible)
                {
                    _ = RefreshGpuAuditAsync();
                    if (value == "AMD GPU")
                        _ = RefreshAmdGpuTuningAsync();
                }
                else if (value == "Реестр")
                {
                    if (RegistryReport == null && !IsRegistryScanning)
                        _ = ScanRegistryAsync();
                }
                else if (value == "Настройки")
                {
                    UpdateCacheSizeDisplay();
                    _ = RefreshReleaseHistoryAsync();
                }
                else if (value == "Профили")
                {
                    EnsureDriftStateLoaded();
                    _ = CheckDriftAsync(manual: false);
                }
            }
        }
    }

    public bool IsWindowsHomeEdition => WindowsEditionService.IsHomeEdition;
    public int PendingCount => _allTweaks.Count(t => t.HasPendingChange);
    public bool HasPendingChanges => PendingCount > 0;

    // === КОМАНДЫ ===
    public ICommand SelectCategoryCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand ApplyAllPendingCommand { get; }
    public ICommand DiscardAllPendingCommand { get; }
    public ICommand CreateRestorePointCommand { get; }
    public ICommand CleanTempCommand { get; }
    public ICommand CleanMemoryCommand { get; }
    public ICommand CleanTempAndRamCommand { get; }
    public ICommand RestartExplorerCommand { get; }
    public ICommand SearchDriverUpdatesCommand { get; }
    public ICommand BackupDriversCommand { get; }
    public ICommand RestoreDriversCommand { get; }
    public ICommand InstallVCRuntimesCommand { get; }
    public ICommand SelectDriveCommand { get; }
    public ICommand DrillDownDiskCommand { get; }
    public ICommand GoUpDiskCommand { get; }
    public ICommand RefreshDiskCommand { get; }
    public ICommand ChooseDiskFolderCommand { get; }
    public ICommand OpenItemInExplorerCommand { get; }
    public ICommand CopyPathCommand { get; }
    public ICommand DeleteDiskItemCommand { get; }
    public ICommand NavigateBreadcrumbCommand { get; }
    public ICommand SelectThemeCommand { get; }
    public ICommand SelectAppsSubTabCommand { get; }
    public ICommand InstallCatalogAppCommand { get; }
    public ICommand UninstallProgramCommand { get; }
    public ICommand UninstallSelectedProgramsCommand { get; }
    public ICommand ScanAppLeftoversCommand { get; }
    public ICommand RemoveSelectedLeftoversCommand { get; }
    public ICommand RefreshInstalledProgramsCommand { get; }
    public ICommand RestoreStoreCommand { get; }
    public ICommand RestoreAllUwpCommand { get; }
    public ICommand ClearDiskCacheCommand { get; }
    public ICommand ToggleHistoryCommand { get; }
    public ICommand RollbackTransactionCommand { get; }
    public ICommand ApplyAllRecommendationsCommand { get; }
    public ICommand ScanDeveloperDoctorCommand { get; }
    public ICommand InspectCommandOwnerCommand { get; }
    public ICommand CleanBrokenPathsCommand { get; }
    public ICommand SelectDiskSubTabCommand { get; }
    public ICommand ScanCleanupCategoriesCommand { get; }
    public ICommand ExecuteCleanDiskCategoriesCommand { get; }
    public ICommand ScanStartupCommand { get; }
    public ICommand ToggleStartupItemCommand { get; }

    // Сеть & DNS
    public ICommand RunDnsBenchmarkCommand { get; }
    public ICommand ApplyDnsServerCommand { get; }
    public ICommand ResetDnsToDhcpCommand { get; }
    public ICommand FlushDnsCacheCommand { get; }
    public ICommand ResetWinsockCommand { get; }
    public ICommand ToggleNagleCommand { get; }
    public ICommand RefreshAdaptersCommand { get; }
    public ICommand RefreshGpuAuditCommand { get; }
    public ICommand ApplyAmdGpuTuningCommand { get; }
    public ICommand RefreshAmdGpuTuningCommand { get; }
    public ICommand ResetAmdGpuTuningCommand { get; }
    public ICommand ApplyAmdPowerLimitCommand { get; }
    public ICommand ApplyAmdVramFrequencyCommand { get; }
    public ICommand AddHighPerformanceGameProfileCommand { get; }
    public ICommand RemoveGpuGameProfileCommand { get; }
    public ICommand SelectGpuModuleTabCommand { get; }
    public ICommand OpenGpuSystemSettingsCommand { get; }
    public ICommand ImportBenchmarkCsvCommand { get; }
    public ICommand CaptureBenchmarkCommand { get; }

    // Сетевой реаниматор
    public ICommand RescanPnpDevicesCommand { get; }
    public ICommand InstallDriverFromFolderCommand { get; }
    public ICommand HardResetNetworkStackCommand { get; }
    public ICommand InstallLoopbackAdapterCommand { get; }
    public ICommand ShowRndisHelpCommand { get; }

    public MainViewModel()
    {
        LoadBenchmarkResults();
        ThemeService.ApplyTheme(_selectedThemeId);
        OpenUpdateUrlCommand = new RelayCommand(() => UpdateCheckerService.OpenReleaseUrl(ReleaseUrl));
        DismissUpdateCommand = new RelayCommand(() => HasUpdateAvailable = false);
        CheckForUpdatesCommand = new RelayCommand(async () => await ExecuteCheckForUpdatesAsync(showResult: true), () => !IsUpdateChecking && !IsUpdateInstalling);
        InstallUpdateCommand = new RelayCommand(async () => await ExecuteInstallUpdateAsync(), () => CanInstallUpdate);
        SkipUpdateVersionCommand = new RelayCommand(SkipCurrentUpdateVersion, () => HasUpdateAvailable && !string.IsNullOrWhiteSpace(LatestVersionTag) && !IsUpdateInstalling);
        ClearSkippedVersionCommand = new RelayCommand(ClearSkippedVersion, () => !string.IsNullOrEmpty(SkippedVersionTag));
        CheckPreviousReleaseCommand = new RelayCommand(async () => await ExecuteCheckPreviousReleaseAsync(), () => !IsUpdateChecking && !IsUpdateInstalling && !IsPreviousReleaseChecking);
        InstallPreviousVersionCommand = new RelayCommand(async () => await ExecuteInstallPreviousVersionAsync(), () => CanInstallPreviousUpdate);
        SkippedVersionTag = UpdateCheckerService.GetSkippedVersion();

        ToggleHealthDetailsCommand = new RelayCommand(() => IsHealthDetailsOpen = !IsHealthDetailsOpen);
        RefreshGpuAuditCommand = new RelayCommand(async () => await RefreshGpuAuditAsync(), () => !IsGlobalBusy);
        RefreshAmdGpuTuningCommand = new RelayCommand(async () => await RefreshAmdGpuTuningAsync(), () => !IsAmdGpuTuningBusy);
        ApplyAmdGpuTuningCommand = new RelayCommand(async () => await ApplyAmdGpuTuningAsync(), () => IsAmdGpuTuningAvailable && !IsAmdGpuTuningBusy);
        ResetAmdGpuTuningCommand = new RelayCommand(async () => await ResetAmdGpuTuningAsync(), () => HasAmdGpu && !IsAmdGpuTuningBusy);
        ApplyAmdPowerLimitCommand = new RelayCommand(async () => await ApplyAmdPowerLimitAsync(), () => IsAmdPowerLimitAvailable && !IsAmdGpuTuningBusy);
        ApplyAmdVramFrequencyCommand = new RelayCommand(async () => await ApplyAmdVramFrequencyAsync(), () => IsAmdVramFrequencyAvailable && !IsAmdGpuTuningBusy);
        AddHighPerformanceGameProfileCommand = new RelayCommand(ExecuteAddHighPerformanceGameProfile);
        RemoveGpuGameProfileCommand = new RelayCommand(ExecuteRemoveGpuGameProfile);
        SelectGpuModuleTabCommand = new RelayCommand(parameter =>
        {
            if (int.TryParse(parameter?.ToString(), out var tab)) GpuModuleTabIndex = tab;
        });
        OpenGpuSystemSettingsCommand = new RelayCommand(ExecuteOpenGpuSystemSettings);
        ImportBenchmarkCsvCommand = new RelayCommand(ExecuteImportBenchmarkCsv);
        CaptureBenchmarkCommand = new RelayCommand(async parameter => await ExecuteCaptureBenchmarkAsync(parameter), _ => !IsBenchmarkCapturing);

        EnableUltimatePerformanceCommand = new RelayCommand(async () =>
        {
            IsGlobalBusy = true;
            StatusMessage = "Активация схемы питания «Максимальная производительность»...";
            try
            {
                await Task.Run(() =>
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "powercfg",
                        Arguments = "-duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    })?.WaitForExit(2000);

                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "powercfg",
                        Arguments = "/setactive e9a42b02-d5df-448d-aa00-03f14749eb61",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    })?.WaitForExit(2000);
                });

                RefreshPowerPlan();
                MessageBox.Show("Режим «Максимальная производительность» (Ultimate Performance) успешно активирован!\nПарковка ядер процессора отключена.", "Электропитание", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка настройки питания: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsGlobalBusy = false;
                StatusMessage = string.Empty;
            }
        });

        RunSfcScanCommand = new RelayCommand(async () =>
        {
            IsGlobalBusy = true;
            IsProgressIndeterminate = true;
            StatusMessage = "Проверка целостности системных файлов (SFC Scan)...";
            try
            {
                await Task.Run(() =>
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "sfc.exe",
                        Arguments = "/scannow",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    var p = Process.Start(psi);
                    p?.WaitForExit();
                });
                MessageBox.Show("Проверка целостности системы (sfc /scannow) успешно завершена!", "SFC Scan", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            finally { IsGlobalBusy = false; StatusMessage = string.Empty; IsProgressIndeterminate = false; }
        });

        RunDismRestoreCommand = new RelayCommand(async () =>
        {
            IsGlobalBusy = true;
            IsProgressIndeterminate = true;
            StatusMessage = "Восстановление хранилища компонентов DISM...";
            try
            {
                await Task.Run(() =>
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "dism.exe",
                        Arguments = "/online /cleanup-image /restorehealth",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    var p = Process.Start(psi);
                    p?.WaitForExit();
                });
                MessageBox.Show("Восстановление системного образа DISM успешно завершено!", "DISM Restore", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            finally { IsGlobalBusy = false; StatusMessage = string.Empty; IsProgressIndeterminate = false; }
        });

        FilteredTweaks = CollectionViewSource.GetDefaultView(_allTweaks);
        FilteredTweaks.Filter = obj =>
        {
            if (obj is not TweakViewModel t) return false;
            bool hasSearch = !string.IsNullOrWhiteSpace(SearchText);
            if (hasSearch)
            {
                return t.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                       t.Description.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                       t.Category.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                       t.UserWhy.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                       t.TechDetails.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                       t.WhenNotToUse.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
            }
            return SelectedCategory == "Все" || t.Category == SelectedCategory;
        };

        FilteredInstalledPrograms = CollectionViewSource.GetDefaultView(InstalledPrograms);
        FilteredInstalledPrograms.Filter = obj =>
        {
            if (obj is not InstalledProgramModel p) return false;
            return string.IsNullOrWhiteSpace(AppsSearchText) || p.DisplayName.Contains(AppsSearchText, StringComparison.OrdinalIgnoreCase);
        };

        foreach (var c in CleanupCategories)
        {
            c.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(CleanupCategoryModel.IsSelected) or nameof(CleanupCategoryModel.SizeBytes))
                    OnPropertyChanged(nameof(TotalCleanableFormatted));
            };
        }

        SelectCategoryCommand = new RelayCommand(p => { if (p is string cat) SelectedCategory = cat; });
        SelectThemeCommand = new RelayCommand(p =>
        {
            if (p is string id)
            {
                SelectedThemeId = id;
                ThemeService.ApplyTheme(id);
            }
        });

        ClearSearchCommand = new RelayCommand(() => SearchText = string.Empty);

        SelectAppsSubTabCommand = new RelayCommand(p =>
        {
            if (int.TryParse(p?.ToString(), out int idx)) AppsSubTabIndex = idx;
        });

        SelectDiskSubTabCommand = new RelayCommand(p =>
        {
            if (int.TryParse(p?.ToString(), out int idx)) DiskSubTabIndex = idx;
        });

        ScanStartupCommand = new RelayCommand(async () => await RefreshStartupItemsAsync(), () => !IsStartupScanning);

        ToggleStartupItemCommand = new RelayCommand(async p =>
        {
            if (p is StartupItemModel item)
            {
                bool targetState = item.IsEnabled;
                await StartupService.SetStartupItemStateAsync(item, targetState);
                OnPropertyChanged(nameof(HighImpactStartupCount));
            }
        });

        RefreshAdaptersCommand = new RelayCommand(RefreshNetworkAdapters);
        RunDnsBenchmarkCommand = new RelayCommand(async () => await BenchmarkDnsCommandAction(), () => !IsDnsBenchmarking);

        ApplyDnsServerCommand = new RelayCommand(async p =>
        {
            if (p is DnsServerItem server && SelectedAdapter != null)
            {
                try
                {
                    IsGlobalBusy = true;
                    StatusMessage = $"Применение {server.Name} на адаптер '{SelectedAdapter.Name}'...";
                    await NetworkOptimizerService.ApplyDnsAsync(SelectedAdapter.Name, server.PrimaryIp, server.SecondaryIp);
                    RefreshNetworkAdapters();
                    MessageBox.Show($"DNS успешно переключен на {server.Name} ({server.PrimaryIp}) для адаптера '{SelectedAdapter.Name}'", "Сетевой оптимизатор", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex) { MessageBox.Show(ex.Message, "Ошибка DNS", MessageBoxButton.OK, MessageBoxImage.Error); }
                finally
                {
                    IsGlobalBusy = false;
                    StatusMessage = string.Empty;
                }
            }
        });

        ResetDnsToDhcpCommand = new RelayCommand(async () =>
        {
            if (SelectedAdapter != null)
            {
                try
                {
                    IsGlobalBusy = true;
                    StatusMessage = $"Сброс DNS на DHCP для '{SelectedAdapter.Name}'...";
                    await NetworkOptimizerService.ResetDnsToDhcpAsync(SelectedAdapter.Name);
                    RefreshNetworkAdapters();
                    MessageBox.Show("DNS сброшен в автоматический режим.", "Сетевой оптимизатор", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex) { MessageBox.Show(ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error); }
                finally
                {
                    IsGlobalBusy = false;
                    StatusMessage = string.Empty;
                }
            }
        });

        FlushDnsCacheCommand = new RelayCommand(async () =>
        {
            try
            {
                IsGlobalBusy = true;
                StatusMessage = "Очистка кэша DNS...";
                await NetworkOptimizerService.FlushDnsCacheAsync();
                MessageBox.Show("Кэш DNS успешно очищен (ipconfig /flushdns).", "Сетевой оптимизатор", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            finally
            {
                IsGlobalBusy = false;
                StatusMessage = string.Empty;
            }
        });

        ResetWinsockCommand = new RelayCommand(async () =>
        {
            var res = MessageBox.Show("Сбросить сетевой стек Winsock и протоколы TCP/IP?\n\nДля полного применения потребуется перезагрузка ПК.", "Сброс сети", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                try
                {
                    IsGlobalBusy = true;
                    StatusMessage = "Сброс каталога Winsock и протоколов TCP/IP...";
                    await NetworkOptimizerService.ResetWinsockAndTcpAsync();
                    MessageBox.Show("Сетевой стек успешно сброшен. Рекомендуется перезагрузить систему.", "Успех", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                finally
                {
                    IsGlobalBusy = false;
                    StatusMessage = string.Empty;
                }
            }
        });

        ToggleNagleCommand = new RelayCommand(async () =>
        {
            bool newState = !IsNagleEnabled;
            IsGlobalBusy = true;
            StatusMessage = newState ? "Включение режима Ultra Low Latency..." : "Отключение твиков Nagle...";
            try
            {
                string? guid = SelectedAdapter?.Id;
                await NetworkOptimizerService.OptimizeNagleAlgorithmAsync(guid, newState);
                IsNagleEnabled = newState;
                MessageBox.Show(newState ? "Алгоритм Nagle отключен (TCPNoDelay=1, TcpAckFrequency=1).\nПакеты в играх отправляются без микрозадержек!" : "Алгоритм Nagle возвращен к стандартным настройкам Windows.", "Игровая задержка", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            finally
            {
                IsGlobalBusy = false;
                StatusMessage = string.Empty;
            }
        });

        RescanPnpDevicesCommand = new RelayCommand(async () =>
        {
            IsGlobalBusy = true;
            StatusMessage = "Сканирование оборудования (PnP Rescan)...";
            try
            {
                var (ok, outMsg) = await NetworkRescueService.RescanPnpDevicesAsync();
                RefreshNetworkAdapters();
                MessageBox.Show($"Сканирование шины оборудования завершено.\n\n{outMsg}", "PnP Scan", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            finally { IsGlobalBusy = false; StatusMessage = string.Empty; }
        });

        InstallDriverFromFolderCommand = new RelayCommand(async () =>
        {
            var dlg = new OpenFolderDialog { Title = "Выберите папку с распакованными INF-драйверами" };
            if (dlg.ShowDialog() == true)
            {
                IsGlobalBusy = true;
                StatusMessage = "Пакетная интеграция драйверов через PnPUtil...";
                try
                {
                    var (ok, outMsg) = await NetworkRescueService.InstallDriversFromFolderAsync(dlg.FolderName);
                    RefreshNetworkAdapters();
                    MessageBox.Show(outMsg, "Инсталляция драйверов", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
                }
                finally { IsGlobalBusy = false; StatusMessage = string.Empty; }
            }
        });

        HardResetNetworkStackCommand = new RelayCommand(async () =>
        {
            var res = MessageBox.Show(
                "Выполнить полный сброс и переустановку всех сетевых карт и протоколов (netcfg -d)?\n\n" +
                "После выполнения потребуется обязательная перезагрузка компьютера.",
                "Жесткий сброс адаптеров",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (res == MessageBoxResult.Yes)
            {
                IsGlobalBusy = true;
                StatusMessage = "Выполнение жесткого сброса сетевого стека...";
                try
                {
                    var (ok, outMsg) = await NetworkRescueService.HardResetNetworkStackAsync();
                    MessageBox.Show($"{outMsg}\n\nПожалуйста, перезагрузите систему.", "Сброс завершен", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                finally { IsGlobalBusy = false; StatusMessage = string.Empty; }
            }
        });

        InstallLoopbackAdapterCommand = new RelayCommand(async () =>
        {
            IsGlobalBusy = true;
            StatusMessage = "Развертывание Microsoft KM-TEST Loopback Adapter...";
            try
            {
                var (ok, outMsg) = await NetworkRescueService.InstallEmergencyLoopbackAdapterAsync();
                RefreshNetworkAdapters();
                MessageBox.Show(outMsg, "Loopback Adapter", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            finally { IsGlobalBusy = false; StatusMessage = string.Empty; }
        });

        ShowRndisHelpCommand = new RelayCommand(() =>
        {
            MessageBox.Show(
                "ЭКСТРЕННЫЙ ИНТЕРНЕТ ЧЕРЕЗ СМАРТФОН (RNDIS):\n\n" +
                "1. Подключите телефон к компьютеру по USB-кабелю.\n" +
                "2. В настройках телефона включите «Точка доступа» ➔ «USB-модем» (USB Tethering).\n" +
                "3. Драйвер RNDIS (usb8023.sys) встроен во все версии Windows по умолчанию.\n" +
                "4. Сеть появится за несколько секунд, после чего вы сможете загрузить родные драйверы.",
                "Мастер аварийного интернета",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        });

        CleanMemoryCommand = new RelayCommand(async () =>
        {
            IsGlobalBusy = true;
            StatusMessage = "Оптимизация оперативной памяти...";
            try
            {
                await Task.Run(() =>
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();

                    foreach (var proc in Process.GetProcesses())
                    {
                        try { EmptyWorkingSet(proc.Handle); } catch { }
                    }
                });

                MessageBox.Show(
                    "Оперативная память успешно оптимизирована!\nРабочий набор процессов выгружен в системный кэш.",
                    "Очистка RAM",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            finally
            {
                IsGlobalBusy = false;
                StatusMessage = string.Empty;
            }
        }, () => !IsGlobalBusy);

        CleanTempAndRamCommand = new RelayCommand(async () =>
        {
            IsGlobalBusy = true;
            IsProgressIndeterminate = true;
            ProgressValue = 0;
            StatusMessage = "Комплексная очистка Temp и памяти...";
            try
            {
                long freedBytes = await SystemUtility.CleanTempFilesAsync();
                await Task.Run(() =>
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();

                    foreach (var proc in Process.GetProcesses())
                    {
                        try { EmptyWorkingSet(proc.Handle); } catch { }
                    }
                });

                double freedMb = freedBytes / (1024.0 * 1024.0);
                MessageBox.Show(
                    $"Комплексная очистка завершена!\n\n" +
                    $"• Удалено временных файлов Temp: {freedMb:F1} МБ\n" +
                    $"• Рабочий набор процессов RAM полностью оптимизирован.",
                    "Очистка системы",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                SysInfo = await SystemInfoService.GetSystemInfoAsync();
                await RecalculateHealthScoreAsync();
            }
            finally
            {
                IsGlobalBusy = false;
                IsProgressIndeterminate = false;
                ProgressValue = 0;
                StatusMessage = string.Empty;
            }
        }, () => !IsGlobalBusy);

        ScanCleanupCategoriesCommand = new RelayCommand(async () => await RefreshCleanupScanAsync(), () => !IsScanningCleanable);

        ExecuteCleanDiskCategoriesCommand = new RelayCommand(async () =>
        {
            var selected = CleanupCategories.Where(c => c.IsSelected && c.SizeBytes > 0).ToList();
            if (selected.Count == 0) return;

            var res = MessageBox.Show($"Очистить выбранные категории ({TotalCleanableFormatted})?", "Очистка диска", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                IsScanningCleanable = true;
                CleanupOperationText = "Очищаю выбранные категории…";
                try
                {
                    long freed = await DiskCleanupService.CleanCategoriesAsync(selected);

                    var record = new TransactionRecord
                    {
                        TweakId = "disk_clean",
                        TweakName = "Глубокая очистка диска",
                        Category = "Диск",
                        IsApplied = true,
                        Details = $"Освобождено {DiskItemModel.FormatBytes(freed)} системного мусора и кэшей"
                    };
                    await TransactionManager.CommitTransactionAsync(record);
                    RefreshAuditHistory();

                    await RefreshCleanupScanAsync();
                    await RecalculateHealthScoreAsync();
                    MessageBox.Show($"Успешно освобождено: {DiskItemModel.FormatBytes(freed)}", "Очистка завершена", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                finally
                {
                    IsScanningCleanable = false;
                    CleanupOperationText = string.Empty;
                }
            }
        }, () => CleanupCategories.Any(c => c.IsSelected && c.SizeBytes > 0) && !IsScanningCleanable);

        ToggleHistoryCommand = new RelayCommand(() =>
        {
            RefreshAuditHistory();
            IsHistoryOpen = !IsHistoryOpen;
        });

        RollbackTransactionCommand = new RelayCommand(async p =>
        {
            if (p is Guid txId)
            {
                IsGlobalBusy = true;
                StatusMessage = "Выполнение отката операции...";
                try
                {
                    var rollbackRecord = TransactionManager.GetHistory().FirstOrDefault(record => record.Id == txId);
                    var (ok, msg) = await TransactionManager.RollbackTransactionAsync(txId);
                    RefreshAuditHistory();
                    foreach (var t in _allTweaks) t.RefreshState();
                    if (rollbackRecord != null)
                    {
                        var rolledBackTweak = _allTweaks.FirstOrDefault(t => string.Equals(t.Id, rollbackRecord.TweakId, StringComparison.OrdinalIgnoreCase));
                        if (rolledBackTweak != null) MarkDriftExpectation(rolledBackTweak, rolledBackTweak.CurrentState);
                    }
                    await RecalculateHealthScoreAsync();
                    MessageBox.Show(msg, ok ? "Успех" : "Внимание", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
                }
                finally
                {
                    IsGlobalBusy = false;
                    StatusMessage = string.Empty;
                }
            }
        });

        ApplyAllRecommendationsCommand = new RelayCommand(async () =>
        {
            if (IsGlobalBusy) return;

            var targetTweaks = DashboardTweaks.Where(t => IsHealthRelevantTweak(t) && t.IsAvailable && (!t.CurrentState || t.HasPendingChange)).ToList();

            if (targetTweaks.Count == 0)
            {
                targetTweaks = _allTweaks.Where(t => t.IsAvailable && !t.CurrentState && t.Risk == RiskLevel.Safe && IsHealthRelevantTweak(t)).Take(5).ToList();
            }

            if (targetTweaks.Count == 0)
            {
                MessageBox.Show("Все ключевые рекомендуемые твики уже активированы и система максимально оптимизирована!", "Оптимизация", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            IsGlobalBusy = true;
            ProgressValue = 0;
            IsProgressIndeterminate = false;
            IsTweakApplying = true;
            TweakApplyTone = "running";
            TweakApplyProgress = 0;
            TweakApplyDone = 0;
            TweakApplyTotal = targetTweaks.Count;
            TweakApplyStatus = $"Подготовка рекомендаций: {targetTweaks.Count}…";
            StatusMessage = "Применение рекомендуемых твиков...";

            try
            {
                int total = targetTweaks.Count;
                int current = 0;

                foreach (var tw in targetTweaks)
                {
                    tw.TargetState = true;
                    StatusMessage = $"Применение: {tw.Name}...";
                    TweakApplyStatus = $"Применение: {tw.Name}";

                    var record = await tw.CommitChangeWithTransactionAsync();
                    if (record != null)
                    {
                        await TransactionManager.CommitTransactionAsync(record);
                    }
                    MarkDriftExpectation(tw, true);

                    current++;
                    TweakApplyDone = current;
                    ProgressValue = (double)current / total * 100;
                    TweakApplyProgress = (double)current / total * 100;
                    await Task.Delay(70);
                }

                foreach (var t in _allTweaks) t.RefreshState();
                RefreshAuditHistory();

                await RecalculateHealthScoreAsync();

                StatusMessage = "Рекомендуемые твики успешно активированы!";
                TweakApplyTone = "done";
                TweakApplyProgress = 100;
                TweakApplyStatus = $"Рекомендации применены: активировано параметров — {total}.";
                await Task.Delay(2200);
            }
            catch (Exception ex)
            {
                TweakApplyTone = "error";
                TweakApplyStatus = $"Ошибка применения твиков: {ex.Message}";
                MessageBox.Show($"Ошибка применения твиков: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsGlobalBusy = false;
                IsTweakApplying = false;
                TweakApplyStatus = string.Empty;
                TweakApplyTone = "running";
                TweakApplyProgress = 0;
                TweakApplyDone = 0;
                TweakApplyTotal = 0;
                StatusMessage = string.Empty;
                OnPropertyChanged(nameof(PendingCount));
                OnPropertyChanged(nameof(HasPendingChanges));
                CommandManager.InvalidateRequerySuggested();
            }
        });

        ScanDeveloperDoctorCommand = new RelayCommand(async () =>
        {
            if (!IsDevScanning)
            {
                await RefreshDeveloperDoctorAsync();
            }
        });

        CleanBrokenPathsCommand = new RelayCommand(async () =>
        {
            if (DevBrokenPathsCount == 0) return;

            var confirm = MessageBox.Show(
                $"Обнаружено {DevBrokenPathsCount} проблемных записей в PATH.\n\n" +
                "Удалить их и сохранить снимок для отката?",
                "Очистка PATH",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm == MessageBoxResult.Yes)
            {
                IsDevScanning = true;
                try
                {
                    var userSnap = TransactionManager.CreateRegistrySnapshot(RegistryHive.CurrentUser, @"Environment", "Path");
                    var sysSnap = TransactionManager.CreateRegistrySnapshot(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment", "Path");

                    int removed = await DeveloperDoctorService.CleanBrokenPathEntriesAsync();

                    var record = new TransactionRecord
                    {
                        TweakId = "path_cleanup",
                        TweakName = "Очистка битых путей PATH",
                        Category = "Developer Doctor",
                        IsApplied = true,
                        Details = $"Удалено {removed} устаревших путей из PATH"
                    };

                    if (userSnap != null) record.Snapshots.Add(userSnap);
                    if (sysSnap != null) record.Snapshots.Add(sysSnap);

                    await TransactionManager.CommitTransactionAsync(record);
                    RefreshAuditHistory();

                    await RefreshDeveloperDoctorAsync();
                    MessageBox.Show($"Успешно очищено записей: {removed}", "PATH Doctor", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                finally
                {
                    IsDevScanning = false;
                }
            }
        }, () => HasBrokenPaths && !IsDevScanning);

        InspectCommandOwnerCommand = new RelayCommand(async () =>
        {
            if (!string.IsNullOrWhiteSpace(InspectCommandInput))
            {
                try
                {
                    InspectResult = await DeveloperDoctorService.ResolveCommandOwnerAsync(InspectCommandInput.Trim());
                }
                catch (Exception ex)
                {
                    InspectResult = new CommandResolutionResult
                    {
                        Command = InspectCommandInput,
                        Found = false,
                        ResolvedExecutablePath = $"Ошибка: {ex.Message}"
                    };
                }
            }
        }, () => !string.IsNullOrWhiteSpace(InspectCommandInput));

        InstallCatalogAppCommand = new RelayCommand(async p =>
        {
            if (p is CatalogAppModel app && !app.IsInstalling && !IsGlobalBusy)
            {
                var interferingTweaks = GetActiveWingetAffectingTweaks();
                if (interferingTweaks.Count > 0 &&
                    !ConfirmTemporarilyDisableWinGetTweaks(interferingTweaks, app.Name))
                {
                    AddLog($"Установка {app.Name} отменена: включены твики, отключающие службы, необходимые для WinGet.", LogLevel.Warning);
                    NotifyUser($"Установка {app.Name} отменена: включённые твики мешают WinGet.", "warning");
                    return;
                }

                var temporarilyDisabled = new List<TweakViewModel>();
                try
                {
                    app.IsInstalling = true;
                    IsGlobalBusy = true;
                    IsProgressIndeterminate = true;
                    StatusMessage = $"Установка {app.Name} через WinGet…";
                    if (interferingTweaks.Count > 0)
                        temporarilyDisabled = await DisableTweaksForWindowsUpdateAsync(interferingTweaks);
                    await AppManagerService.InstallAppViaWingetAsync(app.WingetId, AddLog);
                    await RefreshInstalledProgramsAsync();
                    NotifyUser($"Установка {app.Name} завершена.", "success");
                }
                catch (Exception ex)
                {
                    AddLog($"Ошибка установки: {ex.Message}", LogLevel.Error);
                    NotifyUser($"Не удалось установить {app.Name}: {ex.Message}", "error");
                }
                finally
                {
                    if (temporarilyDisabled.Count > 0)
                        await RestoreTweaksAfterWindowsUpdateAsync(temporarilyDisabled);
                    app.IsInstalling = false;
                    IsGlobalBusy = false;
                    StatusMessage = string.Empty;
                    IsProgressIndeterminate = false;
                }
            }
        }, p => p is CatalogAppModel app && !app.IsInstalling && !IsGlobalBusy);

        UninstallProgramCommand = new RelayCommand(p =>
        {
            try
            {
                if (p is InstalledProgramModel prog)
                {
                    var res = MessageBox.Show($"Запустить деинсталлятор для:\n\n{prog.DisplayName}?", "Удаление", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (res == MessageBoxResult.Yes)
                    {
                        AppManagerService.RunUninstall(prog.UninstallString);
                    }
                }
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error); }
        });

        UninstallSelectedProgramsCommand = new RelayCommand(async () => await ExecuteBatchUninstallAsync(),
            () => SelectedUninstallCount > 0 && !IsGlobalBusy);
        ScanAppLeftoversCommand = new RelayCommand(ExecuteScanAppLeftovers);
        RemoveSelectedLeftoversCommand = new RelayCommand(async () => await ExecuteRemoveSelectedLeftoversAsync(), () => SelectedLeftoverCount > 0 && !IsGlobalBusy);

        RefreshInstalledProgramsCommand = new RelayCommand(async () => await RefreshInstalledProgramsAsync(), () => !IsAppsRefreshing);

        RestoreStoreCommand = new RelayCommand(async () =>
        {
            try
            {
                IsGlobalBusy = true;
                IsProgressIndeterminate = true;
                StatusMessage = "Восстановление Microsoft Store…";
                await AppManagerService.RestoreMicrosoftStoreAsync(AddLog);
                NotifyUser("Microsoft Store перерегистрирован.", "success");
            }
            catch (Exception ex)
            {
                AddLog(ex.Message, LogLevel.Error);
                NotifyUser($"Не удалось восстановить Microsoft Store: {ex.Message}", "error");
            }
            finally
            {
                IsGlobalBusy = false;
                StatusMessage = string.Empty;
                IsProgressIndeterminate = false;
            }
        });

        RestoreAllUwpCommand = new RelayCommand(async () =>
        {
            try
            {
                IsGlobalBusy = true;
                IsProgressIndeterminate = true;
                StatusMessage = "Перерегистрация UWP-приложений…";
                await AppManagerService.RestoreAllDefaultUwpAppsAsync(AddLog);
                NotifyUser("Системные UWP-приложения перерегистрированы.", "success");
            }
            catch (Exception ex)
            {
                AddLog(ex.Message, LogLevel.Error);
                NotifyUser($"Не удалось перерегистрировать UWP: {ex.Message}", "error");
            }
            finally
            {
                IsGlobalBusy = false;
                StatusMessage = string.Empty;
                IsProgressIndeterminate = false;
            }
        });

        ClearDiskCacheCommand = new RelayCommand(() =>
        {
            try
            {
                DiskCacheService.ClearAllCache();
                UpdateCacheSizeDisplay();
                MessageBox.Show("Кэш DiskTree успешно очищен!", "Кэш", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error); }
        });

        ApplyAllPendingCommand = new RelayCommand(async () => await ExecuteApplyPendingAsync(), () => HasPendingChanges && !IsGlobalBusy);
        DiscardAllPendingCommand = new RelayCommand(ExecuteDiscardPending, () => HasPendingChanges && !IsGlobalBusy);

        CreateRestorePointCommand = new RelayCommand(async () => await ExecuteCreateRestorePointAsync(), () => !IsGlobalBusy);
        CleanTempCommand = new RelayCommand(async () => await ExecuteCleanTempAsync(), () => !IsGlobalBusy);
        RestartExplorerCommand = new RelayCommand(async () => await SystemUtility.RestartExplorerAsync(), () => !IsGlobalBusy);

        SearchDriverUpdatesCommand = new RelayCommand(async () => await ExecuteSearchDriverUpdatesAsync(), () => !IsConsoleRunning);
        InstallDriverUpdatesCommand = new RelayCommand(async () => await ExecuteInstallDriverUpdatesAsync(), () => HasSelectedDriverUpdates && !IsConsoleRunning);
        CancelDriverInstallCommand = new RelayCommand(CancelDriverInstall, () => CanCancelDriverInstall);
        BackupDriversCommand = new RelayCommand(async () => await ExecuteBackupDriversAsync(), () => !IsConsoleRunning);
        RestoreDriversCommand = new RelayCommand(async () => await ExecuteRestoreDriversAsync(), () => !IsConsoleRunning);
        InstallVCRuntimesCommand = new RelayCommand(async () => await ExecuteInstallVCRuntimesAsync(), () => !IsConsoleRunning);

        SelectDriveCommand = new RelayCommand(async p =>
        {
            try
            {
                if (p is string path && Directory.Exists(path))
                {
                    SelectedCategory = "Диск";
                    DiskSubTabIndex = 0;
                    await NavigateDiskToPathAsync(path);
                }
            }
            catch (Exception ex) { AddLog($"Диск недоступен: {ex.Message}", LogLevel.Warning); }
        });

        DrillDownDiskCommand = new RelayCommand(async p =>
        {
            try
            {
                if (p is DiskItemModel item && item.IsFolder && Directory.Exists(item.FullPath))
                    await NavigateDiskToPathAsync(item.FullPath);
            }
            catch { }
        });

        GoUpDiskCommand = new RelayCommand(async () =>
        {
            try
            {
                var parent = Directory.GetParent(CurrentDiskPath);
                if (parent != null) await NavigateDiskToPathAsync(parent.FullName);
            }
            catch { }
        }, () => CanGoUpDisk && !IsDiskScanning);

        RefreshDiskCommand = new RelayCommand(async () => await NavigateDiskToPathAsync(CurrentDiskPath, forceRefresh: true), () => !IsDiskScanning);
        ChooseDiskFolderCommand = new RelayCommand(async () => await ExecuteChooseDiskFolderAsync(), () => !IsDiskScanning);

        NavigateBreadcrumbCommand = new RelayCommand(async p =>
        {
            try
            {
                if (p is BreadcrumbItem b && Directory.Exists(b.FullPath))
                    await NavigateDiskToPathAsync(b.FullPath);
            }
            catch { }
        });

        OpenItemInExplorerCommand = new RelayCommand(p =>
        {
            try
            {
                if (p is DiskItemModel item)
                {
                    Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,\"{item.FullPath}\"", UseShellExecute = true });
                }
            }
            catch { }
        });

        CopyPathCommand = new RelayCommand(p => { if (p is DiskItemModel item) Clipboard.SetText(item.FullPath); });

        DeleteDiskItemCommand = new RelayCommand(async p =>
        {
            try
            {
                string? targetPath = null;
                string? itemName = null;

                if (p is DiskItemModel item)
                {
                    targetPath = item.FullPath;
                    itemName = item.Name;
                }
                else if (p is string pathStr)
                {
                    targetPath = pathStr;
                    itemName = Path.GetFileName(pathStr);
                }

                if (!IsSafeDiskDeletionTarget(p as DiskItemModel, targetPath)) return;

                var res = MessageBox.Show(
                    $"Вы действительно хотите переместить в Корзину?\n\n{targetPath}",
                    "Перемещение в Корзину",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (res == MessageBoxResult.Yes)
                {
                    IsGlobalBusy = true;
                    StatusMessage = $"Перемещение в корзину: {itemName}...";

                    bool success = await Task.Run(() =>
                    {
                        try
                        {
                            if (Directory.Exists(targetPath))
                            {
                                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                                    targetPath,
                                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                                return true;
                            }
                            if (File.Exists(targetPath))
                            {
                                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                                    targetPath,
                                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                                return true;
                            }
                        }
                        catch { }
                        return false;
                    });

                    if (success)
                    {
                        DiskCacheService.ClearAllCache();
                        await NavigateDiskToPathAsync(CurrentDiskPath, forceRefresh: true);
                        RefreshAvailableDrives();
                    }
                    else
                    {
                        MessageBox.Show(
                            $"Не удалось переместить в Корзину:\n{targetPath}\n\nВозможно, файл заблокирован другим процессом или требуются права Администратора.",
                            "Ошибка удаления",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsGlobalBusy = false;
                StatusMessage = string.Empty;
            }
        });

        RegisterTweaks();
        LoadCustomProfiles();
        RefreshAuditHistory();
        RebuildBreadcrumbs(CurrentDiskPath);
        StartRealTimeTelemetry();
        ShortcutIconService.EnsureShortcutIcons();
    }

    private bool _initializationStarted;

    // Navigation must know about the installed vendor before the asynchronous audit has
    // finished, otherwise the only entry point to the GPU module would be hidden.
    private void PrimeGpuNavigation()
    {
        try
        {
            var (hasAmd, hasNvidia) = GpuAuditService.DetectSupportedVendors();
            HasAmdGpu = hasAmd;
            HasNvidiaGpu = hasNvidia;
        }
        catch
        {
            // The full audit will report an unavailable adapter without blocking startup.
        }
    }

    public Task StartInitializationAsync()
    {
        if (_initializationStarted) return Task.CompletedTask;
        _initializationStarted = true;
        return InitializeAppAsync();
    }

    public async Task ApplySingleTweakImmediateAsync(TweakViewModel tw)
    {
        if (IsGlobalBusy) return;

        IsGlobalBusy = true;
        StatusMessage = $"Применение: {tw.Name}...";

        try
        {
            tw.TargetState = true;
            var record = await tw.CommitChangeWithTransactionAsync();
            if (record != null)
            {
                await TransactionManager.CommitTransactionAsync(record);
            }
            MarkDriftExpectation(tw, true);

            tw.RefreshState();
            RefreshAuditHistory();
            await RecalculateHealthScoreAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка применения твика: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsGlobalBusy = false;
            StatusMessage = string.Empty;
            OnPropertyChanged(nameof(PendingCount));
            OnPropertyChanged(nameof(HasPendingChanges));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void RefreshPowerPlan()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powercfg",
                Arguments = "/getactivescheme",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p != null)
            {
                string line = p.StandardOutput.ReadToEnd();
                p.WaitForExit(1000);
                int openIdx = line.IndexOf('(');
                int closeIdx = line.IndexOf(')');
                if (openIdx >= 0 && closeIdx > openIdx)
                {
                    ActivePowerPlanName = line.Substring(openIdx + 1, closeIdx - openIdx - 1);
                    return;
                }
            }
        }
        catch { }
        ActivePowerPlanName = "Сбалансированная";
    }

    private void RefreshNetworkAdapters()
    {
        try
        {
            var adapters = NetworkOptimizerService.GetAllPhysicalAdapters();
            AvailableAdapters.Clear();
            foreach (var a in adapters) AvailableAdapters.Add(a);

            if (SelectedAdapter == null || !AvailableAdapters.Any(a => a.Name == SelectedAdapter.Name))
            {
                SelectedAdapter = AvailableAdapters.FirstOrDefault(a => a.IsDefaultRoute)
                    ?? AvailableAdapters.FirstOrDefault(a => a.IsUp)
                    ?? AvailableAdapters.FirstOrDefault();
            }
            else
            {
                OnAdapterSelectionChanged();
            }
        }
        catch { }
    }

    private Task? _gpuAuditRefreshTask;

    public Task RefreshGpuAuditAsync()
    {
        if (_gpuAuditRefreshTask is { IsCompleted: false })
            return _gpuAuditRefreshTask;

        _gpuAuditRefreshTask = RefreshGpuAuditCoreAsync();
        return _gpuAuditRefreshTask;
    }

    private async Task RefreshGpuAuditCoreAsync()
    {
        try
        {
            GpuAuditStatus = "Считывание конфигурации GPU и драйвера...";
            var snapshot = await GpuAuditService.CollectAsync();

            GpuAdapters.Clear();
            foreach (var adapter in snapshot.Adapters) GpuAdapters.Add(adapter);

            GpuAuditChecks.Clear();
            foreach (var check in snapshot.Checks) GpuAuditChecks.Add(check);

            GpuWindowsChecks.Clear();
            foreach (var check in snapshot.WindowsChecks) GpuWindowsChecks.Add(check);
            GpuNvidiaApiStatus = snapshot.NvidiaApiStatus;
            try { GpuTweaksState = await GpuOptimizationService.GetStateAsync(); } catch { }

            RefreshGpuGameProfiles();

            HasAmdGpu = snapshot.HasAmd;
            HasNvidiaGpu = snapshot.HasNvidia;
            ActiveGpuAdapter = SelectedCategory == "NVIDIA GPU"
                ? snapshot.Adapters.FirstOrDefault(adapter => adapter.Vendor == GpuVendor.Nvidia)
                : snapshot.Adapters.FirstOrDefault(adapter => adapter.Vendor == GpuVendor.Amd)
                    ?? snapshot.Adapters.FirstOrDefault(adapter => adapter.IsDiscrete)
                    ?? snapshot.Adapters.FirstOrDefault();
            GpuAuditStatus = ActiveGpuAdapter == null
                ? "Видеоадаптер не обнаружен"
                : $"Аудит обновлён: {ActiveGpuAdapter.Name}";
        }
        catch
        {
            GpuAuditStatus = "Не удалось прочитать конфигурацию GPU";
        }
    }

    public Task RefreshAmdGpuTuningAsync() => RefreshAmdGpuTuningAsync(allowWhileBusy: false);

    public async Task<(bool Success, string Message)> SetGpuToggleAsync(string id, bool disabled)
    {
        if (IsGpuTweaksBusy) return (false, "Выполняется другая операция GPU.");
        IsGpuTweaksBusy = true;
        try
        {
            var result = id.Trim().ToLowerInvariant() switch
            {
                "mpo" => await GpuOptimizationService.SetMpoAsync(disabled),
                "pcieaspm" => await GpuOptimizationService.SetPcieAspmAsync(disabled),
                "nvidiatelemetry" => await GpuOptimizationService.SetTelemetryAsync("nvidia", disabled),
                "amdtelemetry" => await GpuOptimizationService.SetTelemetryAsync("amd", disabled),
                _ => (false, "Неизвестный переключатель GPU.")
            };
            try { GpuTweaksState = await GpuOptimizationService.GetStateAsync(); } catch { }
            return result;
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            IsGpuTweaksBusy = false;
        }
    }

    private async Task RefreshAmdGpuTuningAsync(bool allowWhileBusy)
    {
        if (IsAmdGpuTuningBusy && !allowWhileBusy)
            return;

        IsAmdGpuTuningBusy = true;
        AmdGpuTuningStatus = "Проверяю AMD-адаптер и читаю параметры драйвера…";

        try
        {
            // When the AMD page is opened, the hardware audit and tuning read can
            // start together. Wait for that audit before deciding there is no AMD
            // adapter, and share any audit already in progress.
            if (SelectedCategory == "AMD GPU" && ActiveGpuAdapter?.Vendor != GpuVendor.Amd)
                await RefreshGpuAuditAsync();

            if (ActiveGpuAdapter?.Vendor != GpuVendor.Amd)
            {
                IsAmdGpuTuningAvailable = false;
                IsAmdPowerLimitAvailable = false;
                IsAmdVramFrequencyAvailable = false;
                AmdGpuTuningStatus = ActiveGpuAdapter?.Vendor == GpuVendor.Nvidia
                    ? "Для NVIDIA регуляторы появятся после подключения NVAPI."
                    : "Ручная настройка доступна только для обнаруженного AMD-адаптера.";
                AmdPowerLimitStatus = AmdGpuTuningStatus;
                AmdVramStatus = AmdGpuTuningStatus;
                return;
            }

            AmdGpuTuningStatus = "Чтение допустимых частот из драйвера AMD…";
            var adapterName = ActiveGpuAdapter.Name;
            var snapshot = await Task.Run(() => AmdAdlxTuningService.Read(adapterName));
            IsAmdGpuTuningAvailable = snapshot.Available;
            AmdGpuTuningStatus = snapshot.Status;
            IsAmdPowerLimitAvailable = snapshot.PowerLimitAvailable;
            AmdPowerLimitStatus = snapshot.PowerLimitStatus;
            IsAmdVramFrequencyAvailable = snapshot.VramFrequencyAvailable;
            AmdVramStatus = snapshot.VramStatus;
            if (!snapshot.Available) return;

            AmdGpuMinFrequencyLimit = snapshot.MinFrequencyLimit;
            AmdGpuMaxFrequencyLimit = snapshot.MaxFrequencyLimit;
            AmdGpuMinFrequencyStep = Math.Max(1, snapshot.MinFrequencyStep);
            AmdGpuMaxFrequencyStep = Math.Max(1, snapshot.MaxFrequencyStep);
            AmdGpuMinFrequency = snapshot.MinFrequency;
            AmdGpuMaxFrequency = snapshot.MaxFrequency;
            if (snapshot.PowerLimitAvailable)
            {
                AmdPowerLimitMin = snapshot.PowerLimitMin;
                AmdPowerLimitMax = snapshot.PowerLimitMax;
                AmdPowerLimitStep = Math.Max(1, snapshot.PowerLimitStep);
                AmdPowerLimit = snapshot.PowerLimit;
            }
            if (snapshot.VramFrequencyAvailable)
            {
                AmdVramFrequencyMin = snapshot.VramFrequencyMin;
                AmdVramFrequencyMax = snapshot.VramFrequencyMax;
                AmdVramFrequencyStep = Math.Max(1, snapshot.VramFrequencyStep);
                AmdVramFrequency = snapshot.VramFrequency;
            }
        }
        finally
        {
            IsAmdGpuTuningBusy = false;
        }
    }

    private async Task ApplyAmdGpuTuningAsync()
    {
        if (!IsAmdGpuTuningAvailable || ActiveGpuAdapter?.Vendor != GpuVendor.Amd) return;
        if (AmdGpuMinFrequency > AmdGpuMaxFrequency)
        {
            AmdGpuTuningStatus = "Минимальная частота не может быть выше максимальной.";
            return;
        }

        IsAmdGpuTuningBusy = true;
        AmdGpuTuningStatus = "Передаю частоты в драйвер AMD…";
        try
        {
            var result = await Task.Run(() => AmdAdlxTuningService.Apply(
                ActiveGpuAdapter.Name,
                (int)Math.Round(AmdGpuMinFrequency),
                (int)Math.Round(AmdGpuMaxFrequency)));
            AmdGpuTuningStatus = result.Message;
            if (result.Success)
                await RefreshAmdGpuTuningAsync(allowWhileBusy: true);
        }
        finally
        {
            IsAmdGpuTuningBusy = false;
        }
    }

    private async Task ResetAmdGpuTuningAsync()
    {
        if (ActiveGpuAdapter?.Vendor != GpuVendor.Amd) return;
        IsAmdGpuTuningBusy = true;
        AmdGpuTuningStatus = "Сбрасываю настройки через драйвер AMD…";
        try
        {
            var result = await Task.Run(() => AmdAdlxTuningService.ResetToFactory(ActiveGpuAdapter.Name));
            AmdGpuTuningStatus = result.Message;
            if (result.Success)
                await RefreshAmdGpuTuningAsync(allowWhileBusy: true);
        }
        finally
        {
            IsAmdGpuTuningBusy = false;
        }
    }

    private async Task ApplyAmdPowerLimitAsync()
    {
        if (!IsAmdPowerLimitAvailable || ActiveGpuAdapter?.Vendor != GpuVendor.Amd) return;
        IsAmdGpuTuningBusy = true;
        AmdGpuTuningStatus = "Передаю лимит мощности в драйвер AMD…";
        try
        {
            var result = await Task.Run(() => AmdAdlxTuningService.ApplyPowerLimit(
                ActiveGpuAdapter.Name, (int)Math.Round(AmdPowerLimit)));
            AmdPowerLimitStatus = result.Message;
            AmdGpuTuningStatus = result.Message;
            if (result.Success)
                await RefreshAmdGpuTuningAsync(allowWhileBusy: true);
        }
        finally
        {
            IsAmdGpuTuningBusy = false;
        }
    }

    private async Task ApplyAmdVramFrequencyAsync()
    {
        if (!IsAmdVramFrequencyAvailable || ActiveGpuAdapter?.Vendor != GpuVendor.Amd) return;
        IsAmdGpuTuningBusy = true;
        AmdGpuTuningStatus = "Передаю частоту VRAM в драйвер AMD…";
        try
        {
            var result = await Task.Run(() => AmdAdlxTuningService.ApplyVramFrequency(
                ActiveGpuAdapter.Name, (int)Math.Round(AmdVramFrequency)));
            AmdVramStatus = result.Message;
            AmdGpuTuningStatus = result.Message;
            if (result.Success)
                await RefreshAmdGpuTuningAsync(allowWhileBusy: true);
        }
        finally
        {
            IsAmdGpuTuningBusy = false;
        }
    }

    private void RefreshGpuGameProfiles()
    {
        GpuGameProfiles.Clear();
        foreach (var profile in GpuAuditService.GetHighPerformanceProfiles()) GpuGameProfiles.Add(profile);
    }

    private void ExecuteAddHighPerformanceGameProfile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите EXE игры для профиля высокой производительности",
            Filter = "Исполняемые файлы (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            GpuAuditService.SetHighPerformanceProfile(dialog.FileName);
            RefreshGpuGameProfiles();
            MessageBox.Show("Для этой игры выбран высокопроизводительный GPU Windows. Изменение вступит в силу при следующем запуске игры.", "GPU-профиль", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось сохранить GPU-профиль: {ex.Message}", "GPU-профиль", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExecuteOpenGpuSystemSettings(object? parameter)
    {
        var target = parameter?.ToString() switch
        {
            "graphics" => "ms-settings:display-advancedgraphics",
            "display" => "ms-settings:display-advanced",
            "device-manager" => "devmgmt.msc",
            _ => null
        };
        if (string.IsNullOrWhiteSpace(target)) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось открыть системную страницу GPU.\n\n{ex.Message}", "GPU", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExecuteImportBenchmarkCsv(object? parameter)
    {
        var isBaseline = string.Equals(parameter?.ToString(), "baseline", StringComparison.OrdinalIgnoreCase);
        var dialog = new OpenFileDialog
        {
            Title = isBaseline ? "Выберите замер ДО (PresentMon CSV)" : "Выберите замер ПОСЛЕ (PresentMon CSV)",
            Filter = "PresentMon CSV (*.csv)|*.csv|Все файлы (*.*)|*.*"
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var result = FrameTimeBenchmarkService.ImportPresentMonCsv(dialog.FileName);
            if (isBaseline) BenchmarkBaseline = result;
            else BenchmarkAfter = result;
            OnPropertyChanged(nameof(HasBenchmarkBaseline));
            OnPropertyChanged(nameof(HasBenchmarkAfter));
            OnPropertyChanged(nameof(HasBenchmarkComparison));
            OnPropertyChanged(nameof(BenchmarkAverageFpsDelta));
            OnPropertyChanged(nameof(BenchmarkTelemetryComparisonText));
            OnPropertyChanged(nameof(BenchmarkComparisonWarnings));
            SaveBenchmarkResults();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось разобрать замер.\n\n{ex.Message}", "Бенчмарк", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public Task CaptureBenchmarkAsync(BenchmarkCaptureRequest request, IProgress<BenchmarkTelemetrySample>? telemetryProgress = null, CancellationToken cancellationToken = default) => ExecuteCaptureBenchmarkAsync(request, telemetryProgress, cancellationToken);

    private async Task ExecuteCaptureBenchmarkAsync(object? parameter, IProgress<BenchmarkTelemetrySample>? telemetryProgress = null, CancellationToken cancellationToken = default)
    {
        if (parameter is not BenchmarkCaptureRequest request || request.ProcessId <= 0)
        {
            BenchmarkStatus = "Выберите запущенное приложение из списка и повторите замер.";
            return;
        }

        var isBaseline = string.Equals(request.Kind, "baseline", StringComparison.OrdinalIgnoreCase);
        var isAfter = string.Equals(request.Kind, "after", StringComparison.OrdinalIgnoreCase);
        var process = FrameTimeBenchmarkService.GetRunningProcess(request.ProcessId) ?? FrameTimeBenchmarkService.GetRunningProcesses()
            .FirstOrDefault(candidate => candidate.ProcessId == request.ProcessId);
        if (process == null)
        {
            BenchmarkStatus = "Выбранное приложение больше не запущено. Обновите список процессов.";
            return;
        }

        var outputFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "Benchmarks");
        Directory.CreateDirectory(outputFolder);
        var suffix = isBaseline ? "before" : isAfter ? "after" : "auto";
        var safeName = string.Concat(process.Name.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
        var seriesStamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var runCount = Math.Clamp(BenchmarkRunCount, 1, 3);
        var results = new List<FrameTimeBenchmarkResult>();

        IsBenchmarkCapturing = true;
        try
        {
            for (int run = 1; run <= runCount; run++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var outputPath = runCount > 1
                    ? Path.Combine(outputFolder, $"{safeName}-{suffix}-{seriesStamp}-run{run}.csv")
                    : Path.Combine(outputFolder, $"{safeName}-{suffix}-{seriesStamp}.csv");
                var runPrefix = runCount > 1 ? $"Прогон {run} из {runCount}: " : string.Empty;
                BenchmarkStatus = $"{runPrefix}Подготовка {process.Name} · PID {process.ProcessId}. Через 5 секунд начнётся захват на {BenchmarkDurationSeconds} секунд.";
                var result = await FrameTimeBenchmarkService.CaptureAsync(process.ProcessId, outputPath, BenchmarkDurationSeconds, ActiveGpuAdapter?.Name, telemetryProgress, cancellationToken);
                results.Add(result);
            }

            var aggregated = FrameTimeBenchmarkService.AggregateRuns(results);
            if (isBaseline) BenchmarkBaseline = aggregated;
            else if (isAfter) BenchmarkAfter = aggregated;
            else BenchmarkAutoResult = aggregated;
            if (isBaseline || isAfter)
            {
                OnPropertyChanged(nameof(HasBenchmarkBaseline));
                OnPropertyChanged(nameof(HasBenchmarkAfter));
                OnPropertyChanged(nameof(HasBenchmarkComparison));
                OnPropertyChanged(nameof(BenchmarkAverageFpsDelta));
                OnPropertyChanged(nameof(BenchmarkTelemetryComparisonText));
                OnPropertyChanged(nameof(BenchmarkComparisonWarnings));
            }
            if (results.Count >= 3)
                await AnalyzeBenchmarkSpikesAsync(results, results.Select((_, index) => $"Серия {index + 1}").ToList());
            SaveBenchmarkResults();
            BenchmarkStatus = $"Готово: {aggregated.SampleCount:N0} кадров и {aggregated.TelemetrySampleCount:N0} срезов телеметрии ({aggregated.RunSummaryText}). CSV и JSON сохранены локально.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            BenchmarkStatus = "Захват отменён.";
        }
        catch (Exception ex)
        {
            BenchmarkStatus = $"Захват не выполнен: {ex.Message}";
        }
        finally
        {
            IsBenchmarkCapturing = false;
        }
    }

    /// <summary>
    /// Контрольный сценарий из трёх серий по 60 секунд:
    /// 1) обычный захват с UI и телеметрией; 2) свёрнутое окно, UI-опрос остановлен;
    /// 3) только PresentMon (телеметрия и UI-обновления отключены).
    /// </summary>
    public async Task RunBenchmarkOverheadTestAsync(int processId, Func<string, Task>? onPhase = null, IProgress<BenchmarkTelemetrySample>? telemetryProgress = null, CancellationToken cancellationToken = default)
    {
        if (IsBenchmarkCapturing) return;
        var process = FrameTimeBenchmarkService.GetRunningProcess(processId) ?? FrameTimeBenchmarkService.GetRunningProcesses()
            .FirstOrDefault(candidate => candidate.ProcessId == processId);
        if (process == null)
        {
            BenchmarkStatus = "Выбранное приложение больше не запущено. Обновите список процессов.";
            return;
        }

        var outputFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "Benchmarks");
        Directory.CreateDirectory(outputFolder);
        var safeName = string.Concat(process.Name.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        const int seriesSeconds = 60;

        IsBenchmarkCapturing = true;
        bool phaseRestored = false;
        try
        {
            BenchmarkStatus = "Серия 1 из 3: HeroTweaker открыт, UI и телеметрия работают. Через 5 секунд начнётся захват на 60 секунд.";
            if (onPhase != null) await onPhase("normal");
            var normal = await FrameTimeBenchmarkService.CaptureAsync(
                process.ProcessId, Path.Combine(outputFolder, $"{safeName}-overhead-normal-{stamp}.csv"),
                seriesSeconds, ActiveGpuAdapter?.Name, telemetryProgress, cancellationToken, collectTelemetry: true);

            BenchmarkStatus = "Серия 2 из 3: окно свёрнуто, UI-опрос и живые графики остановлены, телеметрия продолжает собираться.";
            if (onPhase != null) await onPhase("minimized");
            var minimized = await FrameTimeBenchmarkService.CaptureAsync(
                process.ProcessId, Path.Combine(outputFolder, $"{safeName}-overhead-minimized-{stamp}.csv"),
                seriesSeconds, ActiveGpuAdapter?.Name, telemetryProgress, cancellationToken, collectTelemetry: true);

            BenchmarkStatus = "Серия 3 из 3: только PresentMon — телеметрия, UI-опрос и живые графики отключены.";
            if (onPhase != null) await onPhase("presentmon");
            var presentMonOnly = await FrameTimeBenchmarkService.CaptureAsync(
                process.ProcessId, Path.Combine(outputFolder, $"{safeName}-overhead-presentmon-{stamp}.csv"),
                seriesSeconds, ActiveGpuAdapter?.Name, null, cancellationToken, collectTelemetry: false);

            if (onPhase != null)
            {
                phaseRestored = true;
                await onPhase("restore");
            }

            BenchmarkOverheadTest = BuildBenchmarkOverheadTest(normal, minimized, presentMonOnly);
            await AnalyzeBenchmarkSpikesAsync(
                new[] { normal, minimized, presentMonOnly },
                new[] { "Обычный захват (UI + телеметрия)", "Свёрнутое окно", "Только PresentMon" });
            SaveBenchmarkResults();
            BenchmarkStatus = BenchmarkOverheadTest.SummaryText;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            BenchmarkStatus = "Проверка нагрузки HeroTweaker отменена.";
        }
        catch (Exception ex)
        {
            BenchmarkStatus = $"Проверка нагрузки не выполнена: {ex.Message}";
        }
        finally
        {
            if (!phaseRestored && onPhase != null)
            {
                try { await onPhase("restore"); } catch { }
            }
            IsBenchmarkCapturing = false;
        }
    }

    private static BenchmarkOverheadTestResult BuildBenchmarkOverheadTest(
        FrameTimeBenchmarkResult normal,
        FrameTimeBenchmarkResult minimized,
        FrameTimeBenchmarkResult presentMonOnly)
    {
        double fpsDelta = presentMonOnly.AverageFps > 0
            ? (presentMonOnly.AverageFps - normal.AverageFps) / presentMonOnly.AverageFps * 100d
            : 0;
        double lowDelta = presentMonOnly.OnePercentLowFps > 0
            ? (presentMonOnly.OnePercentLowFps - normal.OnePercentLowFps) / presentMonOnly.OnePercentLowFps * 100d
            : 0;
        bool noticeable = fpsDelta >= 3.0 || lowDelta >= 5.0;
        string impact = noticeable
            ? "Вклад HeroTweaker заметен: при обычном захвате FPS/1% low ниже, чем в режиме «только PresentMon». На время захвата стоит приостанавливать фоновый UI-опрос и живые графики."
            : "Вклад HeroTweaker в пределах погрешности: разница между обычным захватом и режимом «только PresentMon» менее 3% по FPS и 5% по 1% low.";
        string summary =
            $"Серия 1 (UI + телеметрия): {normal.AverageFps:F1} FPS, 1% low {normal.OnePercentLowFps:F1}; " +
            $"серия 2 (свёрнуто, UI остановлен): {minimized.AverageFps:F1} FPS, 1% low {minimized.OnePercentLowFps:F1}; " +
            $"серия 3 (только PresentMon): {presentMonOnly.AverageFps:F1} FPS, 1% low {presentMonOnly.OnePercentLowFps:F1}. " +
            $"Разница 3 → 1: {fpsDelta:+0.0;-0.0;0.0}% FPS, {lowDelta:+0.0;-0.0;0.0}% 1% low. {impact}";
        return new BenchmarkOverheadTestResult
        {
            Normal = normal,
            Minimized = minimized,
            PresentMonOnly = presentMonOnly,
            SummaryText = summary,
            NoticeableImpact = noticeable
        };
    }

    private readonly RegistryDiagnosticsService _registryDiagnosticsService = new();

    public bool IsRegistryVisible => SelectedCategory == "Реестр";

    private RegistryDiagnosticReport? _registryReport;
    public RegistryDiagnosticReport? RegistryReport
    {
        get => _registryReport;
        private set
        {
            if (SetField(ref _registryReport, value))
                OnPropertyChanged(nameof(RegistrySelectedCount));
        }
    }

    private bool _isRegistryScanning;
    public bool IsRegistryScanning
    {
        get => _isRegistryScanning;
        private set
        {
            if (SetField(ref _isRegistryScanning, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }

    private bool _isRegistryCleaning;
    public bool IsRegistryCleaning
    {
        get => _isRegistryCleaning;
        private set
        {
            if (SetField(ref _isRegistryCleaning, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }

    private string _registryOperationText = string.Empty;
    public string RegistryOperationText { get => _registryOperationText; private set => SetField(ref _registryOperationText, value); }

    private string _registryStatus = "Нажмите «Сканировать», чтобы проверить журналы Windows, отчёты WER и реестр.";
    public string RegistryStatus { get => _registryStatus; private set => SetField(ref _registryStatus, value); }

    public int RegistrySelectedCount => _registryReport?.Findings.Count(item => item.AutoFixAllowed && item.IsSelected && !item.IsResolved) ?? 0;

    private FrameSpikeDiagnosis? _benchmarkSpikeDiagnosis;
    public FrameSpikeDiagnosis? BenchmarkSpikeDiagnosis { get => _benchmarkSpikeDiagnosis; private set => SetField(ref _benchmarkSpikeDiagnosis, value); }

    private bool _isSpikeDiagnosisRunning;
    public bool IsSpikeDiagnosisRunning { get => _isSpikeDiagnosisRunning; private set => SetField(ref _isSpikeDiagnosisRunning, value); }

    private string _spikeDiagnosisStatus = string.Empty;
    public string SpikeDiagnosisStatus { get => _spikeDiagnosisStatus; private set => SetField(ref _spikeDiagnosisStatus, value); }

    public async Task ScanRegistryAsync()
    {
        if (IsRegistryScanning || IsRegistryCleaning) return;
        IsRegistryScanning = true;
        RegistryOperationText = "Читаю журнал System…";
        RegistryStatus = "Сканирую журналы Windows, отчёты WER и реестр…";
        try
        {
            var progress = new Progress<string>(text => RegistryOperationText = text);
            var report = await _registryDiagnosticsService.ScanAsync(90, progress);
            RegistryReport = report;
            RegistryStatus = report.Summary;
        }
        catch (Exception ex)
        {
            RegistryStatus = $"Не удалось выполнить сканирование реестра: {ex.Message}";
        }
        finally
        {
            RegistryOperationText = string.Empty;
            IsRegistryScanning = false;
        }
    }

    public void SetRegistryFindingSelected(string id, bool selected)
    {
        var finding = RegistryReport?.Findings.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (finding == null || finding.IsResolved || !finding.AutoFixAllowed || finding.IsSelected == selected) return;
        finding.IsSelected = selected;
        OnPropertyChanged(nameof(RegistrySelectedCount));
    }

    public void SelectSafeRegistryFindings()
    {
        if (RegistryReport == null) return;
        foreach (var finding in RegistryReport.Findings)
        {
            if (finding.AutoFixAllowed && !finding.IsResolved && string.Equals(finding.Risk, "Safe", StringComparison.OrdinalIgnoreCase))
                finding.IsSelected = true;
        }
        OnPropertyChanged(nameof(RegistrySelectedCount));
    }

    public void SelectAllRegistryFindings()
    {
        if (RegistryReport == null) return;
        foreach (var finding in RegistryReport.Findings)
        {
            if (finding.AutoFixAllowed && !finding.IsResolved)
                finding.IsSelected = true;
        }
        OnPropertyChanged(nameof(RegistrySelectedCount));
    }

    public async Task CleanRegistrySelectedAsync()
    {
        if (RegistryReport == null || IsRegistryScanning || IsRegistryCleaning) return;
        if (RegistrySelectedCount == 0)
        {
            RegistryStatus = "Нет выбранных записей для очистки.";
            return;
        }
        IsRegistryCleaning = true;
        RegistryOperationText = "Создаю резервную копию и очищаю выбранные записи…";
        try
        {
            var progress = new Progress<string>(text => RegistryOperationText = text);
            var result = await _registryDiagnosticsService.CleanSelectedAsync(RegistryReport, progress);
            RegistryStatus = result.Summary;
            RefreshAuditHistory();
            OnPropertyChanged(nameof(RegistryReport));
            OnPropertyChanged(nameof(RegistrySelectedCount));
        }
        catch (Exception ex)
        {
            RegistryStatus = $"Очистка не выполнена: {ex.Message}";
        }
        finally
        {
            RegistryOperationText = string.Empty;
            IsRegistryCleaning = false;
        }
    }

    public async Task RestoreRegistryBackupAsync()
    {
        if (IsRegistryScanning || IsRegistryCleaning) return;
        IsRegistryCleaning = true;
        RegistryOperationText = "Восстанавливаю реестр из резервной копии…";
        try
        {
            var progress = new Progress<string>(text => RegistryOperationText = text);
            RegistryStatus = await _registryDiagnosticsService.RestoreBackupAsync(RegistryReport?.LastBackupDirectory, progress);
            RefreshAuditHistory();
        }
        catch (Exception ex)
        {
            RegistryStatus = $"Восстановление не выполнено: {ex.Message}";
        }
        finally
        {
            RegistryOperationText = string.Empty;
            IsRegistryCleaning = false;
        }
    }

    private async Task AnalyzeBenchmarkSpikesAsync(IReadOnlyList<FrameTimeBenchmarkResult> runs, IReadOnlyList<string> labels)
    {
        if (runs == null || runs.Count == 0) return;
        IsSpikeDiagnosisRunning = true;
        SpikeDiagnosisStatus = "Анализирую скачки времени кадра…";
        try
        {
            string outputFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "Benchmarks");
            var series = new List<FrameSpikeSeries>();
            for (int index = 0; index < runs.Count; index++)
            {
                var run = runs[index];
                string label = index < labels.Count ? labels[index] : $"Серия {index + 1}";
                string csvPath = Path.IsPathRooted(run.SourceFileName) ? run.SourceFileName : Path.Combine(outputFolder, run.SourceFileName);
                if (!File.Exists(csvPath)) continue;
                IReadOnlyList<BenchmarkFrameSample> frames;
                try { frames = FrameTimeBenchmarkService.LoadFramesFromFile(csvPath); }
                catch { continue; }
                string? telemetryPath = run.TelemetryFilePath ?? run.TelemetryFilePaths?.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(telemetryPath) && !Path.IsPathRooted(telemetryPath))
                    telemetryPath = Path.Combine(outputFolder, telemetryPath);
                var telemetry = FrameTimeBenchmarkService.LoadTelemetryFromFile(telemetryPath).ToList();
                series.Add(new FrameSpikeSeries { Label = label, Frames = frames.ToList(), Telemetry = telemetry });
            }
            if (series.Count == 0)
            {
                SpikeDiagnosisStatus = "Не удалось прочитать файлы кадров для анализа скачков.";
                return;
            }
            var progress = new Progress<string>(text => SpikeDiagnosisStatus = text);
            var diagnosis = await Task.Run(() => new FrameSpikeDiagnosisService().Analyze(series, progress));
            BenchmarkSpikeDiagnosis = diagnosis;
            SpikeDiagnosisStatus = diagnosis.Summary;
        }
        catch (Exception ex)
        {
            SpikeDiagnosisStatus = $"Анализ скачков не выполнен: {ex.Message}";
        }
        finally
        {
            IsSpikeDiagnosisRunning = false;
        }
    }

    private static string BenchmarkResultsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "Benchmarks", "comparison.json");

    private void LoadBenchmarkResults()
    {
        try
        {
            var path = BenchmarkResultsPath;
            if (!File.Exists(path)) return;
            var stored = JsonSerializer.Deserialize<StoredBenchmarkResults>(File.ReadAllText(path));
            if (stored == null) return;
            BenchmarkBaseline = stored.Baseline;
            BenchmarkAfter = stored.After;
            BenchmarkAutoResult = stored.AutoResult;
            BenchmarkOverheadTest = stored.OverheadTest;
            BenchmarkSpikeDiagnosis = stored.SpikeDiagnosis;
            OnPropertyChanged(nameof(HasBenchmarkBaseline));
            OnPropertyChanged(nameof(HasBenchmarkAfter));
            OnPropertyChanged(nameof(HasBenchmarkComparison));
            OnPropertyChanged(nameof(BenchmarkAverageFpsDelta));
            OnPropertyChanged(nameof(BenchmarkTelemetryComparisonText));
            OnPropertyChanged(nameof(BenchmarkComparisonWarnings));
        }
        catch { /* Повреждённый файл истории не должен мешать запуску приложения. */ }
    }

    private void SaveBenchmarkResults()
    {
        try
        {
            var path = BenchmarkResultsPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var json = JsonSerializer.Serialize(new StoredBenchmarkResults(BenchmarkBaseline, BenchmarkAfter, BenchmarkAutoResult, BenchmarkOverheadTest, BenchmarkSpikeDiagnosis), new JsonSerializerOptions { WriteIndented = true });
            string tempPath = path + ".tmp";
            File.WriteAllText(tempPath, json, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tempPath, path, null, ignoreMetadataErrors: true);
            else File.Move(tempPath, path);
        }
        catch { /* Сам захват важнее необязательного файла сравнения. */ }
    }

    private sealed record StoredBenchmarkResults(FrameTimeBenchmarkResult? Baseline, FrameTimeBenchmarkResult? After, FrameTimeBenchmarkResult? AutoResult = null, BenchmarkOverheadTestResult? OverheadTest = null, FrameSpikeDiagnosis? SpikeDiagnosis = null);

    private void ExecuteRemoveGpuGameProfile(object? parameter)
    {
        if (parameter is not GpuGameProfile profile) return;
        var confirmation = MessageBox.Show(
            $"Удалить профиль высокой производительности для:\n{profile.ExecutablePath}?\n\nWindows снова будет выбирать GPU автоматически.",
            "Удаление GPU-профиля", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirmation != MessageBoxResult.Yes) return;

        try
        {
            GpuAuditService.RemoveProfile(profile.ExecutablePath);
            RefreshGpuGameProfiles();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось удалить GPU-профиль: {ex.Message}", "GPU-профиль", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnAdapterSelectionChanged()
    {
        if (SelectedAdapter == null) return;

        IsNagleEnabled = NetworkOptimizerService.IsNagleOptimized(SelectedAdapter.Id);

        foreach (var s in DnsServers)
        {
            s.IsCurrent = SelectedAdapter.CurrentDns.Contains(s.PrimaryIp);
        }
    }

    private async Task BenchmarkDnsCommandAction()
    {
        IsDnsBenchmarking = true;
        try
        {
            await NetworkOptimizerService.MeasureDnsLatencyAsync(DnsServers);
        }
        finally
        {
            IsDnsBenchmarking = false;
        }
    }

    public async Task RefreshStartupItemsAsync()
    {
        IsStartupScanning = true;
        try
        {
            var items = await StartupService.GetStartupItemsAsync();
            StartupItems.Clear();
            foreach (var i in items) StartupItems.Add(i);
            OnPropertyChanged(nameof(StartupCount));
            OnPropertyChanged(nameof(HighImpactStartupCount));
        }
        finally
        {
            IsStartupScanning = false;
        }
    }

    public async Task RefreshCleanupScanAsync()
    {
        IsScanningCleanable = true;
        CleanupOperationText = "Сканирую временные данные…";
        try
        {
            var tasks = CleanupCategories.Select(DiskCleanupService.ScanCategoryAsync);
            await Task.WhenAll(tasks);
            OnPropertyChanged(nameof(TotalCleanableFormatted));
        }
        finally
        {
            IsScanningCleanable = false;
            CleanupOperationText = string.Empty;
        }
    }

    public async Task RefreshDeveloperDoctorAsync()
    {
        IsDevScanning = true;
        try
        {
            await Task.Delay(100);

            var list = await DeveloperDoctorService.ScanEnvironmentsAsync();
            DevComponents.Clear();
            foreach (var item in list) DevComponents.Add(item);

            var paths = DeveloperDoctorService.ScanPathEntries();
            PathEntries.Clear();
            foreach (var p in paths) PathEntries.Add(p);

            DevBrokenPathsCount = paths.Count(p => !p.ExistsOnDisk || p.IsDuplicate);

            if (!string.IsNullOrWhiteSpace(InspectCommandInput))
            {
                InspectResult = await DeveloperDoctorService.ResolveCommandOwnerAsync(InspectCommandInput.Trim());
            }
        }
        finally
        {
            IsDevScanning = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private static bool IsHealthRelevantTweak(TweakViewModel tweak) =>
        !string.Equals(tweak.Category, "Интерфейс", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(tweak.Category, "Экспериментальное", StringComparison.OrdinalIgnoreCase)
        && tweak.Risk != RiskLevel.Experimental;

    public async Task RecalculateHealthScoreAsync()
    {
        try
        {
            var relevantTweaks = _allTweaks.Where(IsHealthRelevantTweak).ToList();
            var report = await SystemHealthService.AnalyzeSystemHealthAsync(relevantTweaks);

            SystemHealthScore = report.Score;
            SystemHealthStatusText = report.StatusText;
            ActiveTweaksCount = report.ActiveTweaksCount;
            DisabledServicesCount = report.DisabledServicesCount;
            FreedSpaceFormatted = report.CleanableSpaceFormatted;

            SystemRecommendations.Clear();
            foreach (var r in report.Recommendations)
                SystemRecommendations.Add(r);

            Application.Current?.Dispatcher?.Invoke(() =>
            {
                HealthPenaltyItems.Clear();
                var penalties = relevantTweaks.Where(t => !t.CurrentState).ToList();

                if (penalties.Count == 0)
                {
                    HealthPenaltyItems.Add(new HealthPenaltyItem(
                        "Все ключевые параметры оптимизированы",
                        "0% штрафа",
                        "Система",
                        () => { }
                    ));
                }
                else
                {
                    foreach (var tw in penalties)
                    {
                        HealthPenaltyItems.Add(new HealthPenaltyItem(
                            tw.Name,
                            tw.Risk == RiskLevel.Safe ? "-5% к оптимизации" : "-2% (Продвинутый)",
                            tw.Category,
                            () => { _ = ApplySingleTweakImmediateAsync(tw); }));
                    }
                }
            });
        }
        catch { }
    }

    public void RefreshAuditHistory()
    {
        try
        {
            AuditHistory.Clear();
            foreach (var rec in TransactionManager.GetHistory())
            {
                AuditHistory.Add(rec);
            }
        }
        catch { }
    }

    private void CheckDiskCachePrompt()
    {
        try
        {
            if (!DiskCacheService.IsCachePermissionAsked)
            {
                var res = MessageBox.Show(
                    "Включить интеллектуальное кэширование DiskTree?\n\n" +
                    "Кэш сохраняет снимок структуры папок в AppData, позволяя повторно открывать их мгновенно.\n\n" +
                    "Включить, отключить или очистить кэш можно в любой момент в разделе «Настройки».",
                    "Интеллектуальный кэш HeroTweaker",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                IsDiskCacheEnabled = res == MessageBoxResult.Yes;
            }
        }
        catch { }
    }

    private void UpdateCacheSizeDisplay()
    {
        try
        {
            long bytes = DiskCacheService.GetTotalCacheSize();
            DiskCacheFormatted = DiskItemModel.FormatBytes(bytes);
        }
        catch { DiskCacheFormatted = "0 КБ"; }
    }

    public async Task NavigateDiskToPathAsync(string path, bool forceRefresh = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        CancellationTokenSource? scanCts = null;
        try
        {
            _diskScanCts?.Cancel();
            scanCts = new CancellationTokenSource();
            _diskScanCts = scanCts;
            var ct = scanCts.Token;

            IsDiskScanning = true;
            CurrentDiskPath = path;
            CurrentDiskFolderName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
            if (string.IsNullOrEmpty(CurrentDiskFolderName)) CurrentDiskFolderName = path;

            RebuildBreadcrumbs(path);
            OnPropertyChanged(nameof(CanGoUpDisk));

            // Directory.Exists can block on disconnected/network-backed locations.
            // Keep that filesystem check off the UI thread as well as the full scan.
            if (!await Task.Run(() => Directory.Exists(path), ct))
            {
                AddLog($"Папка недоступна: {path}", LogLevel.Warning);
                return;
            }

            if (!forceRefresh)
            {
                var cached = await DiskCacheService.LoadSnapshotAsync(path);
                if (cached.HasValue)
                {
                    ct.ThrowIfCancellationRequested();
                    AllSunburstSlices.Clear();
                    foreach (var s in cached.Value.Slices) AllSunburstSlices.Add(s);

                    Level1ListItems.Clear();
                    foreach (var it in cached.Value.Level1) Level1ListItems.Add(it);

                    CurrentDiskTotalFormatted = DiskItemModel.FormatBytes(cached.Value.TotalSize);
                    IsDiskScanning = false;
                    return;
                }
            }

            var (allSlices, level1Items, totalSize) = await DiskAnalyzerService.AnalyzeSunburstAsync(path, ct);

            if (!ct.IsCancellationRequested)
            {
                AllSunburstSlices.Clear();
                foreach (var s in allSlices) AllSunburstSlices.Add(s);

                Level1ListItems.Clear();
                foreach (var it in level1Items) Level1ListItems.Add(it);

                CurrentDiskTotalFormatted = DiskItemModel.FormatBytes(totalSize);

                await DiskCacheService.SaveSnapshotAsync(path, allSlices, level1Items, totalSize);
                // Cache size enumeration walks the cache directory; don't make
                // every folder navigation wait on this bookkeeping work.
                _ = Task.Run(() =>
                {
                    var size = DiskCacheService.GetTotalCacheSize();
                    Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                        DiskCacheFormatted = DiskItemModel.FormatBytes(size)));
                });
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AddLog($"Ошибка диска: {ex.Message}", LogLevel.Warning);
        }
        finally
        {
            if (scanCts != null && ReferenceEquals(_diskScanCts, scanCts))
            {
                IsDiskScanning = false;
                _diskScanCts = null;
            }
            scanCts?.Dispose();
            OnPropertyChanged(nameof(CanGoUpDisk));
        }
    }

    private static bool IsSafeDiskDeletionTarget(DiskItemModel? item, string? path)
    {
        if (item?.IsSynthetic == true || string.IsNullOrWhiteSpace(path)) return false;

        string normalizedPath = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string normalizedRoot = (Path.GetPathRoot(path) ?? string.Empty)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return !string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    public void RefreshAvailableDrives()
    {
        UpdateAvailableDrives(CollectAvailableDrives());
    }

    private async Task LoadAvailableDrivesAsync()
    {
        IsLoadingAvailableDrives = true;
        try
        {
            var drives = await Task.Run(CollectAvailableDrives);
            UpdateAvailableDrives(drives);
        }
        catch (Exception ex)
        {
            AddLog($"Не удалось загрузить список накопителей: {ex.Message}", LogLevel.Warning);
        }
        finally
        {
            IsLoadingAvailableDrives = false;
        }
    }

    private static List<DriveSelectModel> CollectAvailableDrives()
    {
        var result = new List<DriveSelectModel>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.TotalSize <= 0) continue;
                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Локальный диск" : drive.VolumeLabel;
                string root = drive.RootDirectory.FullName;
                string total = DiskItemModel.FormatBytes(drive.TotalSize);
                string free = DiskItemModel.FormatBytes(drive.AvailableFreeSpace);

                double usedBytes = (double)(drive.TotalSize - drive.AvailableFreeSpace);
                double usedPercentage = Math.Round((usedBytes / drive.TotalSize) * 100.0, 1);

                string display = $"{drive.Name.TrimEnd('\\')} ({label})";
                result.Add(new DriveSelectModel(root, label, display, total, free, usedPercentage));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return result;
    }

    private void UpdateAvailableDrives(IEnumerable<DriveSelectModel> drives)
    {
        AvailableDrives.Clear();
        foreach (var drive in drives)
            AvailableDrives.Add(drive);
        OnPropertyChanged(nameof(DriveInventoryStatus));
    }

    private void RebuildBreadcrumbs(string path)
    {
        try
        {
            Breadcrumbs.Clear();
            var di = new DirectoryInfo(path);
            var chain = new List<DirectoryInfo>();
            var curr = di;
            while (curr != null) { chain.Insert(0, curr); curr = curr.Parent; }

            for (int i = 0; i < chain.Count; i++)
            {
                string title = chain[i].Name.TrimEnd(Path.DirectorySeparatorChar);
                if (string.IsNullOrEmpty(title)) title = chain[i].FullName;
                Breadcrumbs.Add(new BreadcrumbItem(title, chain[i].FullName, i == chain.Count - 1));
            }
        }
        catch { }
    }

    private async Task ExecuteChooseDiskFolderAsync()
    {
        try
        {
            var dialog = new OpenFolderDialog { Title = "Выберите раздел или папку" };
            if (dialog.ShowDialog() == true)
                await NavigateDiskToPathAsync(dialog.FolderName);
        }
        catch { }
    }

    public async Task RefreshInstalledProgramsAsync()
    {
        if (IsAppsRefreshing) return;
        IsAppsRefreshing = true;
        try
        {
            var list = await AppManagerService.GetInstalledProgramsAsync();
            InstalledPrograms.Clear();
            foreach (var p in list)
            {
                p.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(InstalledProgramModel.IsSelected))
                        OnPropertyChanged(nameof(SelectedUninstallCount));
                };
                InstalledPrograms.Add(p);
            }
            FilteredInstalledPrograms.Refresh();
            OnPropertyChanged(nameof(SelectedUninstallCount));
        }
        catch (Exception ex)
        {
            AddLog($"Не удалось получить список установленных программ: {ex.Message}", LogLevel.Error);
            NotifyUser($"Не удалось получить список установленных программ: {ex.Message}", "error");
        }
        finally
        {
            IsAppsRefreshing = false;
        }
    }

    private async Task ExecuteBatchUninstallAsync()
    {
        var selected = InstalledPrograms.Where(program => program.IsSelected).ToList();
        if (selected.Count == 0) return;

        var confirmation = MessageBox.Show(
            $"Удалить выбранные программы: {selected.Count}?\n\n" +
            "Для MSI-пакетов будет выполнен тихий деинсталлятор, для остальных Windows может показать штатное окно удаления. " +
            "Удаление каждой программы ограничено ожиданием 10 минут.",
            "Очередь деинсталляции", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes) return;

        IsGlobalBusy = true;
        var removedCount = 0;
        var failedCount = 0;
        var successful = new List<InstalledProgramModel>();
        try
        {
            foreach (var program in selected)
            {
                var command = AppManagerService.GetBatchUninstallCommand(program);
                program.RemovalStatus = program.SupportsQuietUninstall ? "Удаление без интерфейса…" : "Ожидание штатного деинсталлятора…";
                StatusMessage = $"Удаление: {program.DisplayName}";
                try
                {
                    var result = await AppManagerService.RunUninstallAndWaitAsync(command);
                    if (result.TimedOut)
                    {
                        program.RemovalStatus = "Не завершено за 10 минут";
                        failedCount++;
                    }
                    else if (result.ExitCode is 0 or 3010 or 1641)
                    {
                        program.RemovalStatus = result.ExitCode == 0 ? "Завершено" : "Завершено · требуется перезагрузка";
                        removedCount++;
                        successful.Add(program);
                    }
                    else
                    {
                        program.RemovalStatus = $"Код завершения: {result.ExitCode}";
                        failedCount++;
                    }
                }
                catch (Exception ex)
                {
                    program.RemovalStatus = $"Ошибка: {ex.Message}";
                    failedCount++;
                }
            }

            if (successful.Count > 0)
            {
                foreach (var program in successful)
                {
                    if (!_recentlyRemovedPrograms.Any(item => string.Equals(item.DisplayName, program.DisplayName, StringComparison.OrdinalIgnoreCase)))
                        _recentlyRemovedPrograms.Add(program);
                }
                OnPropertyChanged(nameof(RecentlyRemovedAppCount));
                OnPropertyChanged(nameof(RecentlyRemovedAppNames));
            }

            await RefreshInstalledProgramsAsync();
            if (_recentlyRemovedPrograms.Count > 0)
                UpdateAppLeftovers(_recentlyRemovedPrograms);

            NotifyUser(
                $"Пакетное удаление завершено: {removedCount} успешно, {failedCount} с ошибкой." +
                (successful.Count > 0 ? " Остатки доступны на вкладке «Остатки»." : string.Empty),
                failedCount > 0 ? "warning" : "success");
        }
        finally
        {
            IsGlobalBusy = false;
            StatusMessage = string.Empty;
        }
    }

    private void ExecuteScanAppLeftovers()
    {
        if (_recentlyRemovedPrograms.Count == 0)
        {
            NotifyUser("Сначала удалите программы на вкладке «Установленные» — остатки ищутся только для программ, удалённых в этом сеансе.", "info");
            return;
        }
        UpdateAppLeftovers(_recentlyRemovedPrograms);
        NotifyUser(AppLeftovers.Count == 0 ? "Остатков удалённых программ не найдено." : $"Найдено остатков: {AppLeftovers.Count}.", AppLeftovers.Count == 0 ? "info" : "success");
    }

    private void UpdateAppLeftovers(IEnumerable<InstalledProgramModel> programs)
    {
        AppLeftovers.Clear();
        foreach (var item in AppManagerService.FindPotentialLeftovers(programs))
        {
            item.PropertyChanged += (_, eventArgs) =>
            {
                if (eventArgs.PropertyName == nameof(AppLeftoverModel.IsSelected))
                    OnPropertyChanged(nameof(SelectedLeftoverCount));
            };
            AppLeftovers.Add(item);
        }
        OnPropertyChanged(nameof(HasAppLeftovers));
        OnPropertyChanged(nameof(SelectedLeftoverCount));
    }

    private async Task ExecuteRemoveSelectedLeftoversAsync()
    {
        var selected = AppLeftovers.Where(item => item.IsSelected).ToList();
        if (selected.Count == 0) return;
        var confirmation = MessageBox.Show(
            $"Переместить в Корзину выбранные остатки: {selected.Count}?\n\nБудут затронуты только отмеченные каталоги из списка ниже. Файлы можно вернуть из Корзины.",
            "Очистка остатков", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.Yes) return;

        IsGlobalBusy = true;
        try
        {
            var (removed, errors) = await Task.Run(() =>
            {
                var ok = new List<AppLeftoverModel>();
                var failed = new List<string>();
                foreach (var item in selected)
                {
                    try
                    {
                        if (Directory.Exists(item.Path))
                        {
                            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                                item.Path,
                                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                        }
                        ok.Add(item);
                    }
                    catch (Exception ex)
                    {
                        failed.Add($"{item.ProgramName}: {ex.Message}");
                    }
                }
                return (ok, failed);
            });

            foreach (var item in removed) AppLeftovers.Remove(item);
            OnPropertyChanged(nameof(HasAppLeftovers));
            OnPropertyChanged(nameof(SelectedLeftoverCount));

            if (errors.Count == 0)
                NotifyUser($"Очистка завершена: {removed.Count} элементов отправлено в Корзину.", "success");
            else if (removed.Count > 0)
                NotifyUser($"Отправлено в Корзину: {removed.Count}, с ошибкой: {errors.Count}. {errors[0]}", "warning");
            else
                NotifyUser($"Не удалось удалить выбранные остатки: {errors[0]}", "error");
        }
        finally
        {
            IsGlobalBusy = false;
        }
    }

    private void StartRealTimeTelemetry()
    {
        GetSystemTimes(out var iTime, out var kTime, out var uTime);
        _prevIdleTime = FileTimeToUInt64(iTime);
        _prevKernelTime = FileTimeToUInt64(kTime);
        _prevUserTime = FileTimeToUInt64(uTime);

        for (int i = 0; i < 35; i++)
        {
            _cpuHistory.Add(15);
            _ramHistory.Add(40);
        }

        _telemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.0) };
        _telemetryTimer.Tick += (_, _) =>
        {
            try
            {
                var mem = new MEMORYSTATUSEX();
                if (GlobalMemoryStatusEx(mem))
                {
                    double usedBytes = (double)(mem.ullTotalPhys - mem.ullAvailPhys);
                    double totalBytes = (double)mem.ullTotalPhys;
                    double usedGb = usedBytes / (1024.0 * 1024.0 * 1024.0);
                    double totalGb = totalBytes / (1024.0 * 1024.0 * 1024.0);

                    RealTimeRamUsage = Math.Round((usedBytes / totalBytes) * 100.0, 0);
                    RamDetailsFormatted = $"{usedGb:F1} ГБ / {totalGb:F1} ГБ";
                }

                if (GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
                {
                    ulong idle = FileTimeToUInt64(idleFt);
                    ulong kernel = FileTimeToUInt64(kernelFt);
                    ulong user = FileTimeToUInt64(userFt);

                    ulong usrDiff = user - _prevUserTime;
                    ulong kerDiff = kernel - _prevKernelTime;
                    ulong idlDiff = idle - _prevIdleTime;

                    ulong sysTotal = usrDiff + kerDiff;
                    if (sysTotal > 0)
                    {
                        double cpu = (double)(sysTotal - idlDiff) / sysTotal * 100.0;
                        RealTimeCpuUsage = Math.Clamp(Math.Round(cpu, 0), 1.0, 100.0);
                    }

                    _prevIdleTime = idle;
                    _prevKernelTime = kernel;
                    _prevUserTime = user;
                }

                _cpuHistory.Add(RealTimeCpuUsage);
                if (_cpuHistory.Count > 35) _cpuHistory.RemoveAt(0);

                _ramHistory.Add(RealTimeRamUsage);
                if (_ramHistory.Count > 35) _ramHistory.RemoveAt(0);

                CpuChartGeometry = BuildAreaGeometry(_cpuHistory, 300, 36);
                RamChartGeometry = BuildAreaGeometry(_ramHistory, 300, 36);
            }
            catch { }
        };
        _telemetryTimer.Start();
    }

    private static PathGeometry BuildAreaGeometry(List<double> values, double width, double height)
    {
        var geom = new PathGeometry();
        if (values.Count < 2) return geom;

        var figure = new PathFigure
        {
            StartPoint = new Point(0, height),
            IsClosed = true,
            IsFilled = true
        };

        double stepX = width / (values.Count - 1);

        for (int i = 0; i < values.Count; i++)
        {
            double val = Math.Clamp(values[i], 0, 100);
            double x = i * stepX;
            double y = height - (val / 100.0 * (height - 4));
            if (i == 0) figure.Segments.Add(new LineSegment(new Point(0, y), true));
            else figure.Segments.Add(new LineSegment(new Point(x, y), true));
        }

        figure.Segments.Add(new LineSegment(new Point(width, height), true));
        figure.Segments.Add(new LineSegment(new Point(0, height), true));

        geom.Figures.Add(figure);
        geom.Freeze();
        return geom;
    }

    public void AddLog(string message, LogLevel level = LogLevel.Info)
    {
        try
        {
            Application.Current?.Dispatcher?.BeginInvoke(DispatcherPriority.Background, () =>
            {
                ConsoleLogs.Add(new LogEntry(DateTime.Now, message, level));
                if (SelectedCategory == "Драйверы") NotifyDriverStateChanged();
            });
        }
        catch { }
    }

    private async Task ExecuteSearchDriverUpdatesAsync()
    {
        var temporarilyDisabled = new List<TweakViewModel>();
        try
        {
            IsConsoleRunning = true;
            HasDriverUpdates = false;
            FoundDriverUpdates.Clear();
            DriverRebootRequired = false;
            DriverInstallPhaseName = "idle";
            DriverInstallMessage = string.Empty;
            FoundDriversStatusText = "Проверка драйверов через Windows Update…";
            DriverProgress = 20;
            OnPropertyChanged(nameof(SelectedDriverUpdateCount));
            OnPropertyChanged(nameof(HasSelectedDriverUpdates));
            NotifyDriverStateChanged();

            var interferingTweaks = GetActiveWindowsUpdateAffectingTweaks();
            if (interferingTweaks.Count > 0)
            {
                if (!ConfirmTemporarilyDisableWindowsUpdateTweaks(interferingTweaks, "поиска обновлений драйверов"))
                {
                    DriverProgress = 0;
                    AddLog("Поиск драйверов отменён: включены твики, влияющие на Windows Update, а временное отключение не подтверждено.", LogLevel.Warning);
                    FoundDriversStatusText = "Поиск отменён: включённые твики могут мешать Windows Update.";
                    NotifyDriverStateChanged();
                    return;
                }
                temporarilyDisabled = await DisableTweaksForWindowsUpdateAsync(interferingTweaks);
            }

            AddLog("--- ПОИСК ОБНОВЛЕНИЙ ДРАЙВЕРОВ (WINDOWS UPDATE) ---", LogLevel.Command);
            var results = await DriverService.SearchDriverUpdatesAsync(AddLog);
            DriverProgress = 100;

            if (results.Count > 0)
            {
                foreach (var item in results)
                {
                    FoundDriverUpdates.Add(new DriverUpdateSelectModel
                    {
                        Id = item.Id,
                        Title = item.Title,
                        Description = item.Description,
                        SizeBytes = item.Size,
                        SizeText = DriverService.FormatSize(item.Size),
                        RawUpdate = item.RawUpdate,
                        IsSelected = true,
                        StatusText = "Отмечен для установки",
                        StatusKind = "idle",
                    });
                }
                HasDriverUpdates = true;
                var totalSize = results.Sum(item => item.Size);
                FoundDriversStatusText = $"Обнаружено доступных обновлений драйверов: {results.Count} (общий размер {DriverService.FormatSize(totalSize)})";
            }
            else
            {
                HasDriverUpdates = false;
                FoundDriversStatusText = "Все установленные драйверы актуальны";
            }
        }
        catch (Exception ex)
        {
            AddLog($"Ошибка: {ex.Message}", LogLevel.Error);
            HasDriverUpdates = false;
            FoundDriversStatusText = $"Не удалось проверить обновления драйверов: {ex.Message}";
        }
        finally
        {
            if (temporarilyDisabled.Count > 0)
                await RestoreTweaksAfterWindowsUpdateAsync(temporarilyDisabled);
            IsConsoleRunning = false;
            OnPropertyChanged(nameof(SelectedDriverUpdateCount));
            OnPropertyChanged(nameof(HasSelectedDriverUpdates));
            NotifyDriverStateChanged();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public void SetDriverUpdateSelection(string id, bool value)
    {
        if (IsDriverInstalling) return;
        var item = FoundDriverUpdates.FirstOrDefault(entry => string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase));
        if (item == null) return;
        item.IsSelected = value;
        item.StatusText = value ? "Отмечен для установки" : "Пропущен";
        item.StatusKind = value ? "idle" : "skipped";
        item.Progress = 0;
        OnPropertyChanged(nameof(SelectedDriverUpdateCount));
        OnPropertyChanged(nameof(HasSelectedDriverUpdates));
        NotifyDriverStateChanged();
        CommandManager.InvalidateRequerySuggested();
    }

    public void SetAllDriverUpdatesSelected(bool value)
    {
        if (IsDriverInstalling) return;
        foreach (var item in FoundDriverUpdates)
        {
            item.IsSelected = value;
            item.StatusText = value ? "Отмечен для установки" : "Пропущен";
            item.StatusKind = value ? "idle" : "skipped";
            item.Progress = 0;
        }
        OnPropertyChanged(nameof(SelectedDriverUpdateCount));
        OnPropertyChanged(nameof(HasSelectedDriverUpdates));
        NotifyDriverStateChanged();
        CommandManager.InvalidateRequerySuggested();
    }

    public void CancelDriverInstall()
    {
        if (!IsDriverInstalling || _driverInstallCts == null || _driverInstallCts.IsCancellationRequested) return;
        try { _driverInstallCts.Cancel(); } catch { }
        DriverInstallMessage = "Отмена установки драйверов…";
        AddLog("Запрошена отмена установки драйверов.", LogLevel.Warning);
        OnPropertyChanged(nameof(CanCancelDriverInstall));
        NotifyDriverStateChanged();
        CommandManager.InvalidateRequerySuggested();
    }

    private void ApplyDriverProgress(DriverProgressUpdate update, IReadOnlyList<DriverUpdateSelectModel> selected)
    {
        switch (update.Phase)
        {
            case DriverInstallPhase.Preparing:
                DriverInstallPhaseName = "preparing";
                DriverInstallMessage = string.IsNullOrWhiteSpace(update.Message) ? "Подготовка…" : update.Message;
                DriverProgress = Math.Max(DriverProgress, 2);
                break;
            case DriverInstallPhase.Downloading:
                DriverInstallPhaseName = "downloading";
                DriverProgress = Math.Max(DriverProgress, 5 + update.PercentComplete * 0.45);
                DriverInstallMessage = $"Загрузка драйверов… {update.PercentComplete}%";
                for (int i = 0; i < selected.Count; i++)
                {
                    var item = selected[i];
                    if (i < update.UpdateIndex) { item.StatusKind = "downloaded"; item.StatusText = "Загружен"; item.Progress = 100; }
                    else if (i == update.UpdateIndex) { item.StatusKind = "downloading"; item.StatusText = $"Загрузка… {update.CurrentUpdatePercent}%"; item.Progress = update.CurrentUpdatePercent; }
                    else { item.StatusKind = "queued"; item.StatusText = "Ожидает загрузки"; item.Progress = 0; }
                }
                break;
            case DriverInstallPhase.Installing:
                DriverInstallPhaseName = "installing";
                DriverProgress = Math.Max(DriverProgress, 50 + update.PercentComplete * 0.5);
                DriverInstallMessage = $"Установка драйверов… {update.PercentComplete}%";
                for (int i = 0; i < selected.Count; i++)
                {
                    var item = selected[i];
                    if (i < update.UpdateIndex) { item.StatusKind = "done"; item.StatusText = "Установлен"; item.Progress = 100; }
                    else if (i == update.UpdateIndex) { item.StatusKind = "installing"; item.StatusText = $"Установка… {update.CurrentUpdatePercent}%"; item.Progress = update.CurrentUpdatePercent; }
                    else { item.StatusKind = "queued"; item.StatusText = "Ожидает установки"; item.Progress = 0; }
                }
                break;
            case DriverInstallPhase.Completed:
                DriverInstallPhaseName = "done";
                DriverProgress = 100;
                DriverInstallMessage = "Установка завершена.";
                break;
            case DriverInstallPhase.Failed:
                DriverInstallPhaseName = "failed";
                DriverInstallMessage = string.IsNullOrWhiteSpace(update.Message) ? "Ошибка установки." : update.Message;
                break;
            case DriverInstallPhase.Cancelled:
                DriverInstallPhaseName = "cancelled";
                DriverInstallMessage = "Операция отменена.";
                break;
        }
        NotifyDriverStateChanged();
    }

    private static readonly string[] WindowsUpdateAffectingTweakIds =
    {
        "service_wuauserv",
        "service_waasmedic",
        "disable_delivery_optimization_service",
        "disable_driver_updates",
        "disable_auto_update_download",
        "wu_defer_quality_updates",
        "wu_pause_updates",
        "wu_allow_optional_content",
    };

    private List<TweakViewModel> GetActiveWindowsUpdateAffectingTweaks() =>
        _allTweaks.Where(t => WindowsUpdateAffectingTweakIds.Contains(t.Id, StringComparer.OrdinalIgnoreCase) && t.CheckAppliedNow()).ToList();

    private static readonly string[] WinGetAffectingTweakIds =
    {
        "service_wuauserv",
        "service_waasmedic",
        "disable_delivery_optimization_service",
    };

    private List<TweakViewModel> GetActiveWingetAffectingTweaks() =>
        _allTweaks.Where(t => WinGetAffectingTweakIds.Contains(t.Id, StringComparer.OrdinalIgnoreCase) && t.CheckAppliedNow()).ToList();

    private bool ConfirmTemporarilyDisableWinGetTweaks(IReadOnlyList<TweakViewModel> tweaks, string appName)
    {
        var tweakNames = string.Join("\n", tweaks.Select(t => $"• {t.Name}"));
        var answer = MessageBox.Show(
            $"Для установки «{appName}» через WinGet нужны службы Windows Update и Delivery Optimization, но сейчас включены твики, которые их отключают:\n\n{tweakNames}\n\n" +
            "Временно вернуть эти службы на время установки? После завершения они будут автоматически отключены обратно.\n\n" +
            "Если выбрать «Нет», установка будет отменена.",
            "Твики мешают WinGet",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        return answer == MessageBoxResult.Yes;
    }

    private bool ConfirmTemporarilyDisableWindowsUpdateTweaks(IReadOnlyList<TweakViewModel> tweaks, string operationDescription)
    {
        var tweakNames = string.Join("\n", tweaks.Select(t => $"• {t.Name}"));
        var answer = MessageBox.Show(
            $"Для {operationDescription} используется Windows Update, но сейчас включены твики, которые могут ему помешать:\n\n{tweakNames}\n\n" +
            "Временно отключить эти твики на время операции? После завершения они будут автоматически возвращены во включённое состояние.\n\n" +
            "Если выбрать «Нет», операция будет отменена.",
            "Твики мешают Windows Update",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        return answer == MessageBoxResult.Yes;
    }

    private async Task<List<TweakViewModel>> DisableTweaksForWindowsUpdateAsync(IReadOnlyList<TweakViewModel> tweaks)
    {
        var temporarilyDisabled = new List<TweakViewModel>();
        foreach (var tweak in tweaks)
        {
            try
            {
                tweak.RefreshState();
                if (!tweak.CurrentState) continue;
                tweak.TargetState = false;
                var record = await tweak.CommitChangeWithTransactionAsync();
                if (record != null) await TransactionManager.CommitTransactionAsync(record);
                MarkDriftExpectation(tweak, false);
                temporarilyDisabled.Add(tweak);
                AddLog($"Твик временно отключён на время работы с Windows Update: {tweak.Name}", LogLevel.Warning);
            }
            catch (Exception ex)
            {
                AddLog($"Не удалось временно отключить твик «{tweak.Name}»: {ex.Message}", LogLevel.Error);
            }
        }
        return temporarilyDisabled;
    }

    private async Task RestoreTweaksAfterWindowsUpdateAsync(IReadOnlyList<TweakViewModel> temporarilyDisabled)
    {
        if (temporarilyDisabled.Count == 0) return;
        int restored = 0;
        foreach (var tweak in temporarilyDisabled)
        {
            try
            {
                tweak.RefreshState();
                if (!tweak.CurrentState)
                {
                    tweak.TargetState = true;
                    var record = await tweak.CommitChangeWithTransactionAsync();
                    if (record != null) await TransactionManager.CommitTransactionAsync(record);
                    MarkDriftExpectation(tweak, true);
                }
                restored++;
            }
            catch (Exception restoreEx)
            {
                AddLog($"Не удалось вернуть твик «{tweak.Name}» в исходное состояние: {restoreEx.Message}", LogLevel.Error);
            }
        }

        foreach (var t in _allTweaks) t.RefreshState();
        RefreshAuditHistory();
        await RecalculateHealthScoreAsync();
        AddLog($"Твики, временно отключённые для Windows Update, возвращены в исходное состояние: {restored} из {temporarilyDisabled.Count}.", restored == temporarilyDisabled.Count ? LogLevel.Success : LogLevel.Warning);
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(HasPendingChanges));
    }

    private static string GetDriverBackupRoot() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "DriverBackups");

    private async Task ExecuteInstallDriverUpdatesAsync()
    {
        var selected = FoundDriverUpdates.Where(item => item.IsSelected).ToList();
        if (selected.Count == 0 || IsConsoleRunning) return;

        long totalSize = selected.Sum(item => item.SizeBytes);
        var confirm = MessageBox.Show(
            $"Установить отмеченные драйверы ({selected.Count} шт., общий размер {DriverService.FormatSize(totalSize)}) через Windows Update?\n\n" +
            "Перед установкой HeroTweaker автоматически создаст точку восстановления и экспортирует резервную копию драйверов. При неудаче будет выполнена попытка отката из резервной копии.\n\n" +
            "Во время обновления драйвера дисплея экран может кратковременно мигнуть.",
            "Обновление драйверов",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        var power = DriverService.GetPowerState();
        if (power.HasBattery && !power.OnAcPower)
        {
            var batteryText = power.BatteryPercent is >= 0 and <= 100 ? $" Заряд батареи: {power.BatteryPercent}%." : string.Empty;
            var powerAnswer = MessageBox.Show(
                $"Ноутбук работает от батареи.{batteryText}\n\nУстановка драйверов может прерваться при разряде или переключении питания. Подключите зарядное устройство и продолжить установку?",
                "Питание от батареи",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (powerAnswer != MessageBoxResult.Yes)
            {
                AddLog("Установка драйверов отменена: ноутбук работает от батареи.", LogLevel.Warning);
                FoundDriversStatusText = "Установка отменена: подключите компьютер к сети питания и повторите попытку.";
                NotifyDriverStateChanged();
                return;
            }
        }

        var interferingTweaks = GetActiveWindowsUpdateAffectingTweaks();
        if (interferingTweaks.Count > 0)
        {
            if (!ConfirmTemporarilyDisableWindowsUpdateTweaks(interferingTweaks, "обновления драйверов"))
            {
                AddLog("Установка драйверов отменена: включены твики, влияющие на Windows Update, а временное отключение не подтверждено.", LogLevel.Warning);
                FoundDriversStatusText = "Установка отменена: включённые твики могут мешать Windows Update.";
                NotifyDriverStateChanged();
                return;
            }
        }

        var temporarilyDisabled = new List<TweakViewModel>();
        string backupDir = string.Empty;
        bool backupOk = false;
        bool restorePointCreated = false;
        CancellationTokenSource? cts = null;
        try
        {
            IsConsoleRunning = true;
            IsDriverInstalling = true;
            DriverRebootRequired = false;
            DriverProgress = 0;
            DriverInstallPhaseName = "preparing";
            DriverInstallMessage = "Подготовка установки драйверов…";
            cts = new CancellationTokenSource();
            _driverInstallCts = cts;
            OnPropertyChanged(nameof(CanCancelDriverInstall));
            CommandManager.InvalidateRequerySuggested();

            foreach (var item in FoundDriverUpdates)
            {
                item.Progress = 0;
                if (item.IsSelected) { item.StatusText = "Ожидает подготовки"; item.StatusKind = "queued"; }
            }
            NotifyDriverStateChanged();

            if (interferingTweaks.Count > 0)
                temporarilyDisabled = await DisableTweaksForWindowsUpdateAsync(interferingTweaks);

            AddLog("--- ПОДГОТОВКА К УСТАНОВКЕ ОБНОВЛЕНИЙ ДРАЙВЕРОВ ---", LogLevel.Command);

            AddLog("[RESTORE] Создание автоматической точки восстановления…", LogLevel.Info);
            var (restoreOk, restoreMessage) = await SystemUtility.CreateRestorePointAsync(message => AddLog($"[RESTORE] {message}", LogLevel.Info));
            restorePointCreated = restoreOk;
            AddLog(restoreOk ? $"[RESTORE] Точка восстановления создана: {restoreMessage}" : $"[RESTORE] Не удалось создать точку восстановления: {restoreMessage}", restoreOk ? LogLevel.Success : LogLevel.Warning);
            NotifyDriverStateChanged();

            backupDir = Path.Combine(GetDriverBackupRoot(), $"preinstall-{DateTime.Now:yyyyMMdd-HHmmss}");
            DriverInstallMessage = "Экспорт резервной копии драйверов…";
            DriverProgress = Math.Max(DriverProgress, 2);
            NotifyDriverStateChanged();
            backupOk = await DriverService.ExportDriversAsync(backupDir, AddLog);
            AddLog(backupOk ? $"[BACKUP] Резервная копия драйверов сохранена: {backupDir}" : "[BACKUP] Не удалось экспортировать резервную копию драйверов; откат из неё будет недоступен.", backupOk ? LogLevel.Success : LogLevel.Warning);
            NotifyDriverStateChanged();

            AddLog("--- НАЧАЛО УСТАНОВКИ ОБНОВЛЕНИЙ ДРАЙВЕРОВ ---", LogLevel.Command);

            var updates = selected.Select(item => new DriverUpdateItem(item.Id, item.Title, item.Description, item.SizeBytes, item.RawUpdate)).ToList();
            var progress = new Progress<DriverProgressUpdate>(update => ApplyDriverProgress(update, selected));
            DriverInstallOutcome outcome = await DriverService.InstallDriverUpdatesAsync(updates, AddLog, progress, cts.Token);

            if (outcome.Cancelled)
            {
                DriverInstallPhaseName = "cancelled";
                DriverInstallMessage = "Установка драйверов отменена.";
                foreach (var item in selected)
                {
                    if (item.StatusKind is not ("done" or "failed"))
                    {
                        item.StatusText = "Отменено";
                        item.StatusKind = "cancelled";
                    }
                }
                FoundDriversStatusText = "Установка драйверов отменена пользователем.";
                AddLog("[CANCEL] Установка драйверов отменена пользователем.", LogLevel.Warning);
                MessageBox.Show("Установка драйверов отменена.", "Обновление драйверов", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else if (outcome.Success)
            {
                DriverInstallPhaseName = "done";
                DriverProgress = 100;
                DriverInstallMessage = outcome.RebootRequired
                    ? "Драйверы установлены. Требуется перезагрузка Windows."
                    : "Драйверы установлены.";
                for (int i = 0; i < selected.Count; i++)
                {
                    selected[i].Progress = 100;
                    selected[i].StatusText = "Установлен";
                    selected[i].StatusKind = "done";
                }
                DriverRebootRequired = outcome.RebootRequired;

                for (int i = FoundDriverUpdates.Count - 1; i >= 0; i--)
                    if (FoundDriverUpdates[i].IsSelected) FoundDriverUpdates.RemoveAt(i);

                OnPropertyChanged(nameof(SelectedDriverUpdateCount));
                OnPropertyChanged(nameof(HasSelectedDriverUpdates));
                HasDriverUpdates = FoundDriverUpdates.Count > 0;
                FoundDriversStatusText = outcome.RebootRequired
                    ? $"Драйверы установлены ({outcome.InstalledCount}). Требуется перезагрузка Windows."
                    : $"Выбранные драйверы успешно обновлены ({outcome.InstalledCount}).";
                AddLog($"[SUCCESS] {outcome.Message}", LogLevel.Success);

                var successText = outcome.RebootRequired
                    ? $"Установлено драйверов: {outcome.InstalledCount}.\n\nДля полного завершения установки требуется перезагрузить Windows."
                    : $"Все выбранные драйверы успешно установлены: {outcome.InstalledCount}.";
                MessageBox.Show(successText, "Успех", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                DriverInstallPhaseName = "failed";
                DriverInstallMessage = "Установка завершилась с ошибками.";
                for (int i = 0; i < selected.Count; i++)
                {
                    int code = i < outcome.UpdateResultCodes.Count ? outcome.UpdateResultCodes[i] : -1;
                    bool ok = code is 2 or 3;
                    selected[i].StatusKind = ok ? "done" : "failed";
                    selected[i].StatusText = ok ? "Установлен" : $"Ошибка (код {code})";
                    selected[i].Progress = ok ? 100 : selected[i].Progress;
                }
                DriverRebootRequired = outcome.RebootRequired;
                FoundDriversStatusText = $"Не удалось установить часть драйверов: {outcome.Message}";
                AddLog($"[ERROR] {outcome.Message} Запускаю откат из резервной копии.", LogLevel.Error);

                bool rollbackOk;
                if (backupOk)
                {
                    DriverInstallMessage = "Откат драйверов из резервной копии…";
                    NotifyDriverStateChanged();
                    AddLog($"[ROLLBACK] Восстановление драйверов из резервной копии '{backupDir}'…", LogLevel.Warning);
                    rollbackOk = await DriverService.RestoreDriverBackupAsync(backupDir, AddLog);
                    AddLog(rollbackOk ? "[ROLLBACK] Откат из резервной копии выполнен." : "[ROLLBACK] Автоматический откат не завершён; используйте созданную точку восстановления Windows.", rollbackOk ? LogLevel.Success : LogLevel.Error);
                }
                else
                {
                    AddLog("[ROLLBACK] Резервная копия драйверов не создана; автоматический откат невозможен.", LogLevel.Warning);
                    rollbackOk = false;
                }

                FoundDriversStatusText = rollbackOk
                    ? $"Установка не удалась; выполнено восстановление из резервной копии. {outcome.Message}"
                    : $"Установка не удалась; откат не завершён. {outcome.Message}";
                DriverInstallMessage = rollbackOk ? "Установка не удалась, выполнен откат." : "Установка не удалась; проверьте журнал.";

                var rollbackNote = backupOk
                    ? (rollbackOk ? "Выполнено восстановление драйверов из резервной копии." : "Автоматический откат не завершён — используйте точку восстановления Windows.")
                    : "Резервная копия драйверов не создана. При необходимости используйте точку восстановления Windows.";
                var restoreNote = restorePointCreated ? "\n\nТочка восстановления Windows создана." : "\n\nТочку восстановления Windows создать не удалось.";
                MessageBox.Show($"Установка драйверов завершилась с ошибкой.\n\n{outcome.Message}\n\n{rollbackNote}{restoreNote}\n\nПодробности — в журнале.", "Обновление драйверов", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            AddLog($"Ошибка установки: {ex.Message}", LogLevel.Error);
            DriverInstallPhaseName = "failed";
            DriverInstallMessage = $"Ошибка установки драйверов: {ex.Message}";
            FoundDriversStatusText = $"Ошибка установки драйверов: {ex.Message}";
            if (backupOk)
            {
                AddLog($"[ROLLBACK] После ошибки запускаю откат из резервной копии '{backupDir}'…", LogLevel.Warning);
                var rollbackOk = await DriverService.RestoreDriverBackupAsync(backupDir, AddLog);
                AddLog(rollbackOk ? "[ROLLBACK] Откат из резервной копии выполнен." : "[ROLLBACK] Автоматический откат не завершён; используйте точку восстановления Windows.", rollbackOk ? LogLevel.Success : LogLevel.Error);
            }
            MessageBox.Show($"Ошибка установки драйверов: {ex.Message}\n\nПодробности — в журнале.", "Ошибка установки", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsConsoleRunning = false;
            IsDriverInstalling = false;
            _driverInstallCts = null;
            try { cts?.Dispose(); } catch { }
            OnPropertyChanged(nameof(CanCancelDriverInstall));
            NotifyDriverStateChanged();
            CommandManager.InvalidateRequerySuggested();
            if (temporarilyDisabled.Count > 0)
                await RestoreTweaksAfterWindowsUpdateAsync(temporarilyDisabled);
        }
    }

    private async Task ExecuteBackupDriversAsync()
    {
        try
        {
            var dialog = new OpenFolderDialog { Title = "Папка для бэкапа драйверов" };
            if (dialog.ShowDialog() == true)
            {
                IsConsoleRunning = true;
                await DriverService.BackupDriversAsync(dialog.FolderName, AddLog);
            }
        }
        catch (Exception ex) { AddLog($"Ошибка: {ex.Message}", LogLevel.Error); }
        finally { IsConsoleRunning = false; }
    }

    private async Task ExecuteRestoreDriversAsync()
    {
        try
        {
            var dialog = new OpenFolderDialog { Title = "Выберите папку с бэкапом" };
            if (dialog.ShowDialog() == true)
            {
                IsConsoleRunning = true;
                await DriverService.RestoreDriversAsync(dialog.FolderName, AddLog);
            }
        }
        catch (Exception ex) { AddLog($"Ошибка: {ex.Message}", LogLevel.Error); }
        finally { IsConsoleRunning = false; }
    }

    private async Task ExecuteInstallVCRuntimesAsync() =>
        await DriverService.InstallVisualCppRuntimesAsync(AddLog, p => DriverProgress = p);

    private async Task InitializeAppAsync()
    {
        try
        {
            IsAppLoading = true;
            SplashProgress = 10;
            SplashStatus = "Открытие интерфейса…";
            await Task.Yield();
            // Load volumes independently: DriveInfo may wait on disconnected volumes,
            // and must not delay the first dashboard render.
            _ = LoadAvailableDrivesAsync();
            var tweakCount = Math.Max(1, _allTweaks.Count);
            IProgress<int> tweakProgress = new Progress<int>(completed =>
                SplashProgress = 10 + (int)Math.Round(45d * completed / tweakCount));
            await Task.Run(() =>
            {
                for (var index = 0; index < _allTweaks.Count; index++)
                {
                    _allTweaks[index].RefreshState();
                    if (index % 4 == 3 || index == _allTweaks.Count - 1)
                        tweakProgress.Report(index + 1);
                }
            });

            // Network, registry and power-plan queries may block on driver/WMI state.
            // Keep them off the WPF dispatcher so the splash and window animation stay responsive.
            var networkTask = Task.Run(NetworkOptimizerService.GetAllPhysicalAdapters);
            var vendorTask = Task.Run(GpuAuditService.DetectSupportedVendors);
            var powerPlanTask = Task.Run(GetActivePowerPlanName);
            await Task.WhenAll(networkTask, vendorTask, powerPlanTask);
            var adapters = networkTask.Result;
            AvailableAdapters.Clear();
            foreach (var adapter in adapters) AvailableAdapters.Add(adapter);
            if (SelectedAdapter == null || !AvailableAdapters.Any(adapter => adapter.Name == SelectedAdapter.Name))
                SelectedAdapter = AvailableAdapters.FirstOrDefault(adapter => adapter.IsDefaultRoute)
                    ?? AvailableAdapters.FirstOrDefault(adapter => adapter.IsUp)
                    ?? AvailableAdapters.FirstOrDefault();
            else OnAdapterSelectionChanged();
            HasAmdGpu = vendorTask.Result.HasAmd;
            HasNvidiaGpu = vendorTask.Result.HasNvidia;
            ActivePowerPlanName = powerPlanTask.Result;

            SplashProgress = 75;
            SplashStatus = "Загрузка сведений о видеокарте…";
            await RefreshGpuAuditAsync();

            SplashProgress = 90;
            SplashStatus = "Чтение сведений о системе…";
            try { SysInfo = await SystemInfoService.GetSystemInfoAsync(); } catch { }

            SplashProgress = 100;
            SplashStatus = "Готово";
        }
        catch (Exception ex)
        {
            SplashStatus = "Часть сведений недоступна; интерфейс продолжит работу.";
            AddLog($"Ошибка начальной загрузки: {ex.Message}", LogLevel.Warning);
        }
        finally
        {
            IsAppLoading = false;
            StartDriftWatcher();

            _ = Task.Run(async () =>
            {
                await RecalculateHealthScoreAsync();
                await CheckUpdatesInBackgroundAsync();
            });
        }
    }

    private static string GetActivePowerPlanName()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powercfg",
                Arguments = "/getactivescheme",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var process = Process.Start(psi);
            if (process != null)
            {
                var line = process.StandardOutput.ReadToEnd();
                process.WaitForExit(1000);
                var openIndex = line.IndexOf('(');
                var closeIndex = line.IndexOf(')');
                if (openIndex >= 0 && closeIndex > openIndex)
                    return line.Substring(openIndex + 1, closeIndex - openIndex - 1);
            }
        }
        catch { }
        return "Сбалансированная";
    }

    private async Task CheckUpdatesInBackgroundAsync()
    {
        try
        {
            var result = await UpdateCheckerService.CheckForUpdatesAsync();
            Application.Current?.Dispatcher?.Invoke(() => ApplyUpdateCheckResult(result));
        }
        catch { }
    }

    public async Task RefreshReleaseHistoryAsync(bool force = false)
    {
        if (IsReleaseHistoryLoading) return;
        if (!force && ReleaseHistory.Count > 0) return;

        IsReleaseHistoryLoading = true;
        ReleaseHistoryStatus = "Загружаю историю релизов…";
        try
        {
            var releases = await UpdateCheckerService.GetRecentReleasesAsync(10);
            ReleaseHistory.Clear();
            foreach (var release in releases) ReleaseHistory.Add(release);
            ReleaseHistoryStatus = releases.Count > 0
                ? $"Последние релизы GitHub: {releases.Count} (от {releases[0].Tag} до {releases[releases.Count - 1].Tag})."
                : "Не удалось загрузить историю релизов GitHub.";
            OnPropertyChanged(nameof(ReleaseHistory));
        }
        catch (Exception ex)
        {
            ReleaseHistoryStatus = $"Не удалось загрузить историю релизов: {ex.Message}";
        }
        finally
        {
            IsReleaseHistoryLoading = false;
        }
    }

    private async Task ExecuteCheckForUpdatesAsync(bool showResult)
    {
        if (IsUpdateChecking || IsUpdateInstalling) return;
        IsUpdateChecking = true;
        UpdateStatus = "Проверяю стабильный релиз GitHub...";
        try
        {
            var result = await UpdateCheckerService.CheckForUpdatesAsync();
            ApplyUpdateCheckResult(result);
            _ = RefreshReleaseHistoryAsync(force: true);
            if (showResult)
                MessageBox.Show(UpdateStatus, "HeroTweaker — обновления", MessageBoxButton.OK,
                    result.HasUpdate && result.CanInstall ? MessageBoxImage.Information : MessageBoxImage.None);
        }
        finally
        {
            IsUpdateChecking = false;
            OnPropertyChanged(nameof(CanInstallUpdate));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void ApplyUpdateCheckResult(UpdateCheckResult result)
    {
        _availableUpdate = result;
        HasUpdateAvailable = result.HasUpdate;
        LatestVersionTag = result.LatestTag;
        ReleaseUrl = result.ReleaseUrl;
        ReleaseNotes = result.ReleaseNotes ?? string.Empty;
        SkippedVersionTag = UpdateCheckerService.GetSkippedVersion();
        UpdateStatus = result.Status;
        OnPropertyChanged(nameof(CanInstallUpdate));
        CommandManager.InvalidateRequerySuggested();
    }

    private void SkipCurrentUpdateVersion()
    {
        if (string.IsNullOrWhiteSpace(LatestVersionTag)) return;
        UpdateCheckerService.SkipVersion(LatestVersionTag);
        SkippedVersionTag = LatestVersionTag;
        HasUpdateAvailable = false;
        UpdateStatus = $"Версия {LatestVersionTag} пропущена. Проверка обновлений не будет предлагать её снова, пока не выйдет более новый релиз.";
        OnPropertyChanged(nameof(CanInstallUpdate));
        CommandManager.InvalidateRequerySuggested();
    }

    private void ClearSkippedVersion()
    {
        UpdateCheckerService.ClearSkippedVersion();
        SkippedVersionTag = string.Empty;
        UpdateStatus = "Пропуск версии снят. Нажмите «Проверить обновления», чтобы снова увидеть доступный релиз.";
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task ExecuteCheckPreviousReleaseAsync()
    {
        if (IsPreviousReleaseChecking || IsUpdateInstalling) return;
        IsPreviousReleaseChecking = true;
        PreviousVersionStatus = "Проверяю предыдущие стабильные релизы GitHub…";
        try
        {
            var result = await UpdateCheckerService.GetPreviousReleaseAsync();
            _previousUpdate = result.CanInstall ? result : null;
            PreviousVersionTag = result.LatestTag;
            PreviousVersionNotes = result.ReleaseNotes;
            PreviousVersionStatus = result.Status;
            OnPropertyChanged(nameof(CanInstallPreviousUpdate));
        }
        catch (Exception ex)
        {
            _previousUpdate = null;
            PreviousVersionStatus = $"Не удалось проверить предыдущую версию: {ex.Message}";
        }
        finally
        {
            IsPreviousReleaseChecking = false;
            OnPropertyChanged(nameof(CanInstallPreviousUpdate));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task ExecuteInstallPreviousVersionAsync()
    {
        var update = _previousUpdate;
        if (update == null || !update.CanInstall || IsUpdateInstalling) return;
        var confirm = MessageBox.Show(
            $"Установить предыдущую версию {update.LatestTag} поверх текущей {UpdateCheckerService.CurrentVersion}?\n\n" +
            "Приложение будет закрыто, файлы заменены, а старая версия сохранена для отката. Перед установкой проверяются SHA-256 пакета, хэш манифеста и хэши всех файлов.",
            "Установка предыдущей версии",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;
        await InstallUpdatePackageAsync(update, "Загрузка предыдущей версии");
    }

    private async Task ExecuteInstallUpdateAsync()
    {
        var update = _availableUpdate;
        if (update == null || !update.CanInstall || IsUpdateInstalling) return;
        await InstallUpdatePackageAsync(update, "Загрузка");
    }

    private async Task InstallUpdatePackageAsync(UpdateCheckResult update, string progressPrefix)
    {
        if (IsUpdateInstalling) return;
        IsUpdateInstalling = true;
        UpdateProgress = 0;
        UpdateStatus = $"{progressPrefix} {update.LatestTag}...";
        try
        {
            var progress = new Progress<double>(value =>
            {
                UpdateProgress = value;
                UpdateStatus = value < 70
                    ? $"{progressPrefix} {update.LatestTag}: {value:F0}%..."
                    : value < 90 ? "Проверка манифеста и хэшей файлов..." : "Проверка архива и подготовка файлов...";
            });
            await SelfUpdateService.DownloadVerifyAndLaunchAsync(update, progress);
            UpdateStatus = "Обновление подготовлено. Перезапускаю HeroTweaker...";
            Application.Current?.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatus = $"Обновление не установлено: {ex.Message}";
            MessageBox.Show(UpdateStatus, "HeroTweaker — обновление", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            IsUpdateInstalling = false;
            OnPropertyChanged(nameof(CanInstallUpdate));
            OnPropertyChanged(nameof(CanInstallPreviousUpdate));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task ExecuteApplyPendingAsync()
    {
        var pendingList = _allTweaks.Where(t => t.HasPendingChange).ToList();
        if (pendingList.Count == 0) return;

        IsGlobalBusy = true;
        ProgressValue = 0;
        IsTweakApplying = true;
        TweakApplyTone = "running";
        TweakApplyProgress = 0;
        TweakApplyDone = 0;
        TweakApplyTotal = pendingList.Count;
        TweakApplyStatus = $"Подготовка изменений: {pendingList.Count}…";
        int total = pendingList.Count;
        int done = 0;

        try
        {
            var enabledCount = pendingList.Count(t => t.TargetState);
            var disabledCount = pendingList.Count - enabledCount;
            var rebootRequired = pendingList.Any(t => !string.Equals(t.RebootText, "Мгновенно", StringComparison.OrdinalIgnoreCase));
            foreach (var tweak in pendingList)
            {
                StatusMessage = $"Применение: {tweak.Name}...";
                TweakApplyStatus = $"Применение: {tweak.Name}";
                var record = await tweak.CommitChangeWithTransactionAsync();
                if (record != null)
                {
                    await TransactionManager.CommitTransactionAsync(record);
                }
                MarkDriftExpectation(tweak, tweak.TargetState);

                done++;
                TweakApplyDone = done;
                ProgressValue = (double)done / total * 100;
                TweakApplyProgress = (double)done / total * 100;
                await Task.Delay(70);
            }

            foreach (var t in _allTweaks) t.RefreshState();
            RefreshAuditHistory();
            await RecalculateHealthScoreAsync();

            StatusMessage = "Все транзакции зафиксированы в журнале аудита!";
            TweakApplyTone = rebootRequired ? "warning" : "done";
            TweakApplyProgress = 100;
            TweakApplyStatus = $"Твики применены: включено {enabledCount}, отключено {disabledCount}.{(rebootRequired ? " Требуется перезагрузка." : string.Empty)}";
            await Task.Delay(2200);
        }
        catch (Exception ex)
        {
            TweakApplyTone = "error";
            TweakApplyStatus = $"Ошибка применения твиков: {ex.Message}";
            MessageBox.Show(ex.Message, "Ошибка транзакции", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsGlobalBusy = false;
            IsTweakApplying = false;
            TweakApplyStatus = string.Empty;
            TweakApplyTone = "running";
            TweakApplyProgress = 0;
            TweakApplyDone = 0;
            TweakApplyTotal = 0;
            StatusMessage = string.Empty;
            OnPropertyChanged(nameof(PendingCount));
            OnPropertyChanged(nameof(HasPendingChanges));
        }
    }

    public IReadOnlyList<CompatibilityRepairProfile> GetCompatibilityRepairProfiles()
    {
        var profiles = new[]
        {
            ("rage-mp", "RAGE:MP / GTA V / Majestic", "Снимает сетевые и графические системные переопределения из списка ниже. Оверлеи не включаются автоматически.", new[] { "network_throttling", "gamedvr_disable", "hags_gpu", "fse_fullscreen_optimizations", "vbs_disable", "ipv6_disable", "disable_dynamic_ticks" }),
            ("windows-services", "Компоненты Windows и Xbox", "Возвращает настройки затронутых служб Windows Update, отчётов об ошибках и Xbox к состоянию Windows.", new[] { "service_xblauth", "service_wuauserv", "service_waasmedic", "service_wersvc" }),
            ("all", "Откатить все активные твики HeroTweaker", "Отключает все включённые твики, возвращая сохранённое приложением исходное поведение.", _allTweaks.Select(t => t.Id).ToArray())
        };
        return profiles.Select(profile => BuildRepairProfile(profile.Item1, profile.Item2, profile.Item3, profile.Item4)).ToArray();
    }

    private CompatibilityRepairProfile BuildRepairProfile(string id, string name, string description, IReadOnlyCollection<string> ids)
    {
        var changes = _allTweaks.Where(t => ids.Contains(t.Id, StringComparer.OrdinalIgnoreCase) && (t.CurrentState || t.TargetState))
            .Select(t => new CompatibilityRepairChange(t.Id, t.Name, t.CurrentState, false, t.RebootText,
                t.HasPendingChange ? "Будет отменено ожидающее изменение и восстановлено исходное поведение Windows." : "Включённый твик будет отключён и его значение будет возвращено."))
            .ToArray();
        return new CompatibilityRepairProfile(id, name, description, changes,
            changes.Any(change => !string.Equals(change.Reboot, "Мгновенно", StringComparison.OrdinalIgnoreCase)));
    }

    public async Task ApplyCompatibilityRepairAsync(string profileId)
    {
        var profile = GetCompatibilityRepairProfiles().FirstOrDefault(item => item.Id == profileId)
            ?? throw new InvalidOperationException("Профиль восстановления не найден.");
        if (profile.Changes.Count == 0)
        {
            NotifyUser("Для этого профиля нет активных или ожидающих твиков.", "info");
            return;
        }

        IsGlobalBusy = true;
        IsProgressIndeterminate = true;
        var completed = 0;
        try
        {
            foreach (var change in profile.Changes)
            {
                var tweak = _allTweaks.First(item => item.Id == change.Id);
                tweak.TargetState = false;
                if (tweak.HasPendingChange)
                {
                    var record = await tweak.CommitChangeWithTransactionAsync();
                    if (record != null) await TransactionManager.CommitTransactionAsync(record);
                }
                MarkDriftExpectation(tweak, false);
                completed++;
                StatusMessage = $"Восстановление: {tweak.Name} ({completed}/{profile.Changes.Count})";
            }

            foreach (var change in profile.Changes)
                _allTweaks.First(item => item.Id == change.Id).RefreshState();
            RefreshAuditHistory();
            await RecalculateHealthScoreAsync();
            NotifyUser($"Починка завершена: восстановлено параметров — {completed}.{(profile.RequiresRestart ? " Перезагрузите ПК для полного применения." : string.Empty)}", profile.RequiresRestart ? "warning" : "success");
        }
        catch (Exception ex)
        {
            NotifyUser($"Починка остановлена после {completed} изменений: {ex.Message}", "error");
            MessageBox.Show(ex.Message, "Починка конфигурации", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            IsGlobalBusy = false;
            IsProgressIndeterminate = false;
            StatusMessage = string.Empty;
            OnPropertyChanged(nameof(PendingCount));
            OnPropertyChanged(nameof(HasPendingChanges));
        }
    }

    private void ExecuteDiscardPending()
    {
        foreach (var t in _allTweaks) t.ResetPending();
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(HasPendingChanges));
    }

    private async Task ExecuteCreateRestorePointAsync()
    {
        IsGlobalBusy = true;
        IsProgressIndeterminate = true;
        StatusMessage = "Создание точки восстановления...";
        try
        {
            var (ok, msg) = await SystemUtility.CreateRestorePointAsync(m => StatusMessage = m);
            MessageBox.Show(msg, ok ? "Успех" : "Внимание", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            IsGlobalBusy = false;
            StatusMessage = string.Empty;
            IsProgressIndeterminate = false;
        }
    }

    private async Task ExecuteCleanTempAsync()
    {
        IsGlobalBusy = true;
        IsProgressIndeterminate = true;
        StatusMessage = "Очистка Temp...";
        try
        {
            long freed = await SystemUtility.CleanTempFilesAsync();
            MessageBox.Show($"Освобождено: {freed / (1024.0 * 1024.0):F2} МБ", "Temp", MessageBoxButton.OK, MessageBoxImage.Information);
            SysInfo = await SystemInfoService.GetSystemInfoAsync();
            await RecalculateHealthScoreAsync();
        }
        finally
        {
            IsGlobalBusy = false;
            StatusMessage = string.Empty;
            IsProgressIndeterminate = false;
        }
    }

    // =====================================================================================
    // ДВИЖОК РЕГИСТРАЦИИ ТВIКОВ
    // =====================================================================================

    private void RegTweak(
        string id,
        string name,
        string desc,
        string cat,
        RegistryHive hive,
        string path,
        string valName,
        object targetVal,
        object defVal,
        bool delKey = false,
        bool isFeatured = false,
        RiskLevel risk = RiskLevel.Safe,
        string userWhy = "",
        string techWhy = "",
        string rebootReq = "Мгновенно",
        bool homeUnsupported = false)
    {
        if (_allTweaks.Any(t => t.Id == id)) return;

        var tweak = new RegistryTweak(id, name, desc, cat, hive, path, valName, targetVal, defVal, delKey);

        Func<Task> revertAction = () => Task.Run(() =>
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                if (delKey)
                {
                    if (string.IsNullOrEmpty(valName)) baseKey.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
                    else { using var subKey = baseKey.OpenSubKey(path, writable: true); subKey?.DeleteValue(valName, throwOnMissingValue: false); }
                }
                else
                {
                    using var subKey = baseKey.CreateSubKey(path, writable: true);
                    if (subKey != null && !string.IsNullOrEmpty(valName))
                    {
                        if (defVal is int i) subKey.SetValue(valName, i, RegistryValueKind.DWord);
                        else if (defVal is string s) subKey.SetValue(valName, s, RegistryValueKind.String);
                        else subKey.SetValue(valName, defVal);
                    }
                }
            }
            catch { }

            try
            {
                string h = hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
                if (delKey)
                {
                    if (string.IsNullOrEmpty(valName)) Process.Start(new ProcessStartInfo("reg.exe", $"delete \"{h}\\{path}\" /f") { CreateNoWindow = true, UseShellExecute = false })?.WaitForExit();
                    else Process.Start(new ProcessStartInfo("reg.exe", $"delete \"{h}\\{path}\" /v \"{valName}\" /f") { CreateNoWindow = true, UseShellExecute = false })?.WaitForExit();
                }
                else
                {
                    string t = defVal is int ? "REG_DWORD" : "REG_SZ";
                    Process.Start(new ProcessStartInfo("reg.exe", $"add \"{h}\\{path}\" /v \"{valName}\" /t {t} /d \"{defVal}\" /f") { CreateNoWindow = true, UseShellExecute = false })?.WaitForExit();
                }
            }
            catch { }
        });

        Func<TransactionRecord?> snapshotFunc = () =>
        {
            var r = new TransactionRecord { TweakId = id, TweakName = name, Category = cat };
            try
            {
                var s = TransactionManager.CreateRegistrySnapshot(hive, path, valName);
                if (s != null) r.Snapshots.Add(s);
            }
            catch { }
            return r;
        };

        string hiveStr = hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
        string targetValStr = delKey ? "(Удаление ключа/значения)" : $"{valName} = {targetVal} (DWORD/SZ)";
        string techFull = $"{hiveStr}\\{path}\nПараметр: {targetValStr}\n{techWhy}".Trim();

        var vm = new TweakViewModel(tweak, revertAction, snapshotFunc, isFeatured, risk, homeUnsupported)
        {
            UserWhy = string.IsNullOrWhiteSpace(userWhy) ? desc : userWhy,
            TechDetails = techFull,
            RebootText = rebootReq,
            OnPendingStateChanged = () =>
            {
                OnPropertyChanged(nameof(PendingCount));
                OnPropertyChanged(nameof(HasPendingChanges));
            }
        };

        _allTweaks.Add(vm);
        if (isFeatured && IsHealthRelevantTweak(vm)) DashboardTweaks.Add(vm);
    }

    private void SrvTweak(
        string id,
        string name,
        string desc,
        string srvName,
        int defMode,
        bool isFeatured = false,
        RiskLevel risk = RiskLevel.Safe,
        string userWhy = "",
        string techWhy = "",
        string rebootReq = "После перезапуска службы или перезагрузки",
        bool homeUnsupported = false,
        string category = "Службы")
    {
        if (_allTweaks.Any(t => t.Id == id)) return;

        string path = $@"SYSTEM\CurrentControlSet\Services\{srvName}";
        var tweak = new RegistryTweak(id, name, desc, category, RegistryHive.LocalMachine, path, "Start", 4, defMode);

        Func<Task> revertAction = () => Task.Run(() =>
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var subKey = baseKey.CreateSubKey(path, writable: true);
                subKey?.SetValue("Start", defMode, RegistryValueKind.DWord);
            }
            catch { }

            try
            {
                Process.Start(new ProcessStartInfo("reg.exe", $"add \"HKLM\\{path}\" /v \"Start\" /t REG_DWORD /d \"{defMode}\" /f") { CreateNoWindow = true, UseShellExecute = false })?.WaitForExit();

                string mStr = defMode switch { 2 => "auto", 3 => "demand", 4 => "disabled", _ => "auto" };
                Process.Start(new ProcessStartInfo { FileName = "sc.exe", Arguments = $"config \"{srvName}\" start= {mStr}", CreateNoWindow = true, UseShellExecute = false })?.WaitForExit(2000);
                if (defMode != 4) Process.Start(new ProcessStartInfo { FileName = "sc.exe", Arguments = $"start \"{srvName}\"", CreateNoWindow = true, UseShellExecute = false });
            }
            catch { }
        });

        Func<TransactionRecord?> snapshotFunc = () =>
        {
            var r = new TransactionRecord { TweakId = id, TweakName = name, Category = category };
            try
            {
                var s = TransactionManager.CreateServiceSnapshot(srvName);
                if (s != null) r.Snapshots.Add(s);
            }
            catch { }
            return r;
        };

        string defModeStr = defMode switch { 2 => "Auto (2)", 3 => "Manual/Demand (3)", 4 => "Disabled (4)", _ => defMode.ToString() };
        string techFull = $"Служба Win32: {srvName}\nРежим запуска: Disabled (Start=4, по умолч: {defModeStr})\nПуть: HKLM\\SYSTEM\\CurrentControlSet\\Services\\{srvName}\n{techWhy}".Trim();

        var vm = new TweakViewModel(tweak, revertAction, snapshotFunc, isFeatured, risk, homeUnsupported)
        {
            UserWhy = string.IsNullOrWhiteSpace(userWhy) ? desc : userWhy,
            TechDetails = techFull,
            RebootText = rebootReq,
            OnPendingStateChanged = () =>
            {
                OnPropertyChanged(nameof(PendingCount));
                OnPropertyChanged(nameof(HasPendingChanges));
            }
        };

        _allTweaks.Add(vm);
        if (isFeatured && IsHealthRelevantTweak(vm)) DashboardTweaks.Add(vm);
    }

    private void MultiRegTweak(
        string id,
        string name,
        string desc,
        string cat,
        IReadOnlyList<MultiRegistryValue> values,
        bool isFeatured = false,
        RiskLevel risk = RiskLevel.Safe,
        string userWhy = "",
        string techWhy = "",
        string rebootReq = "Мгновенно",
        bool homeUnsupported = false)
    {
        if (_allTweaks.Any(t => t.Id == id)) return;

        var tweak = new MultiRegistryTweak(id, name, desc, cat, values);

        Func<Task> revertAction = () => tweak.RollbackAsync();

        Func<TransactionRecord?> snapshotFunc = () =>
        {
            var r = new TransactionRecord { TweakId = id, TweakName = name, Category = cat };
            foreach (var value in values)
            {
                try
                {
                    var s = TransactionManager.CreateRegistrySnapshot(value.Hive, value.SubKey, value.ValueName);
                    if (s != null) r.Snapshots.Add(s);
                }
                catch { }
            }
            return r;
        };

        var lines = new List<string>();
        foreach (var value in values)
        {
            string hive = value.Hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
            lines.Add($"{hive}\\{value.SubKey}\nПараметр: {value.ValueName} = {value.TargetValue}");
        }
        if (!string.IsNullOrWhiteSpace(techWhy)) lines.Add(techWhy);
        string techFull = string.Join("\n", lines).Trim();

        var vm = new TweakViewModel(tweak, revertAction, snapshotFunc, isFeatured, risk, homeUnsupported)
        {
            UserWhy = string.IsNullOrWhiteSpace(userWhy) ? desc : userWhy,
            TechDetails = techFull,
            RebootText = rebootReq,
            OnPendingStateChanged = () =>
            {
                OnPropertyChanged(nameof(PendingCount));
                OnPropertyChanged(nameof(HasPendingChanges));
            }
        };

        _allTweaks.Add(vm);
        if (isFeatured && IsHealthRelevantTweak(vm)) DashboardTweaks.Add(vm);
    }

    // =====================================================================================
    // ПРОФИЛИ, ПРЕСЕТЫ, ЭКСПОРТ/ИМПОРТ И ЗАЩИТА ОТ СБРОСА
    // =====================================================================================

    private void LoadCustomProfiles()
    {
        _customProfiles.Clear();
        _customProfiles.AddRange(ProfileStorageService.LoadCustomProfiles().OrderByDescending(profile => profile.CreatedAt));
    }

    public IReadOnlyList<BuiltInPresetInfo> GetBuiltInPresets()
    {
        var minimal = _allTweaks.Where(t => t.IsAvailable && t.IsFeatured && t.Risk == RiskLevel.Safe && IsHealthRelevantTweak(t)).ToList();
        if (minimal.Count == 0)
            minimal = _allTweaks.Where(t => t.IsAvailable && t.Risk == RiskLevel.Safe && IsHealthRelevantTweak(t)).Take(8).ToList();
        var standard = _allTweaks.Where(t => t.IsAvailable && t.Risk == RiskLevel.Safe && IsHealthRelevantTweak(t)).ToList();
        var advanced = _allTweaks.Where(t => t.IsAvailable && (t.Risk == RiskLevel.Safe || t.Risk == RiskLevel.Advanced) && IsHealthRelevantTweak(t)).ToList();
        return new[]
        {
            BuildPresetInfo("minimal", "Минимальный", "Только ключевые безопасные твики из сводки: быстрый старт без глубокого вмешательства.", minimal),
            BuildPresetInfo("standard", "Стандартный", "Все безопасные системные твики без настроек интерфейса и экспериментальных параметров.", standard),
            BuildPresetInfo("advanced", "Продвинутый", "Безопасные и продвинутые системные твики; интерфейс и экспериментальные параметры не затрагиваются.", advanced)
        };
    }

    private static BuiltInPresetInfo BuildPresetInfo(string id, string name, string description, IReadOnlyList<TweakViewModel> tweaks) =>
        new(
            id, name, description,
            tweaks.Select(t => t.Id).ToList(),
            tweaks.Select(t => t.Category).Distinct().OrderBy(category => category).ToList(),
            tweaks.Select(t => t.Name).ToList());

    public string ResolveTweakName(string id) =>
        _allTweaks.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase))?.Name ?? id;

    public bool SaveCurrentAsCustomProfile(string name)
    {
        if (IsGlobalBusy) return false;
        var trimmed = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            NotifyUser("Введите название профиля.", "warning");
            return false;
        }
        if (trimmed.Length > 60) trimmed = trimmed[..60];
        var ids = _allTweaks
            .Where(t => t.CurrentState || (t.HasPendingChange && t.TargetState))
            .Select(t => t.Id)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (ids.Count == 0)
        {
            NotifyUser("Нет включённых твиков: включите и примените нужные твики, затем сохраните профиль.", "warning");
            return false;
        }

        var existing = _customProfiles.FirstOrDefault(profile => string.Equals(profile.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.TweakIds = ids;
            existing.CreatedAt = DateTime.Now;
        }
        else
        {
            _customProfiles.Add(new CustomTweakProfile
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = trimmed,
                TweakIds = ids,
                CreatedAt = DateTime.Now
            });
        }
        ProfileStorageService.SaveCustomProfiles(_customProfiles);
        NotifyUser($"Профиль «{trimmed}» сохранён: твиков — {ids.Count}.", "success");
        return true;
    }

    public void DeleteCustomProfile(string id)
    {
        if (IsGlobalBusy || string.IsNullOrWhiteSpace(id)) return;
        var removed = _customProfiles.RemoveAll(profile => string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            ProfileStorageService.SaveCustomProfiles(_customProfiles);
            NotifyUser("Профиль удалён.", "info");
        }
    }

    public async Task ApplyProfileAsync(string profileId)
    {
        if (IsGlobalBusy || string.IsNullOrWhiteSpace(profileId)) return;
        EnsureDriftStateLoaded();

        var preset = GetBuiltInPresets().FirstOrDefault(item => string.Equals(item.Id, profileId, StringComparison.OrdinalIgnoreCase));
        string displayName;
        List<string> ids;
        if (preset != null)
        {
            displayName = $"Пресет «{preset.Name}»";
            ids = preset.TweakIds.ToList();
        }
        else
        {
            var custom = _customProfiles.FirstOrDefault(item => string.Equals(item.Id, profileId, StringComparison.OrdinalIgnoreCase));
            if (custom == null)
            {
                NotifyUser("Профиль не найден.", "warning");
                return;
            }
            displayName = $"Профиль «{custom.Name}»";
            ids = TweakIdMigrator.Normalize(custom.TweakIds);
        }

        var available = _allTweaks
            .Where(t => t.IsAvailable && ids.Contains(t.Id, StringComparer.OrdinalIgnoreCase))
            .ToList();
        if (available.Count == 0)
        {
            NotifyUser($"{displayName}: нет твиков, доступных на этой редакции Windows.", "warning");
            return;
        }
        var targets = available.Where(t => !t.CurrentState || !t.TargetState).ToList();
        if (targets.Count == 0)
        {
            NotifyUser($"{displayName}: все твики уже включены.", "info");
            return;
        }

        var (_, error) = await ApplyTweakSetCoreAsync(targets, "Применение профиля", $"{displayName}: применено твиков — {{count}}.");
        if (error != null)
            MessageBox.Show($"Ошибка применения профиля: {error}", "Профили", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public async Task ExportSettingsAsync()
    {
        if (IsGlobalBusy) return;
        try
        {
            var entries = _allTweaks
                .Where(t => t.CurrentState || (t.HasPendingChange && t.TargetState))
                .Select(t => new ExportedTweakEntry { Id = t.Id, Name = t.Name })
                .ToList();
            if (entries.Count == 0)
            {
                NotifyUser("Нет включённых твиков для экспорта.", "warning");
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Экспорт настроек HeroTweaker",
                Filter = "Настройки HeroTweaker (*.json)|*.json|Все файлы (*.*)|*.*",
                FileName = $"HeroTweaker-settings-{DateTime.Now:yyyyMMdd-HHmm}.json",
                DefaultExt = ".json",
                AddExtension = true,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog() != true) return;

            var file = new ExportedSettingsFile
            {
                FormatVersion = 1,
                AppVersion = AppVersionDisplay,
                ExportedAt = DateTime.Now,
                Tweaks = entries
            };
            var json = JsonSerializer.Serialize(file, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            await File.WriteAllTextAsync(dialog.FileName, json);
            NotifyUser($"Настройки экспортированы: твиков — {entries.Count}.", "success");
            MessageBox.Show($"Экспортировано твиков: {entries.Count}.\n\nФайл: {dialog.FileName}", "Экспорт настроек", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось экспортировать настройки: {ex.Message}", "Экспорт настроек", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public async Task ImportSettingsAsync()
    {
        if (IsGlobalBusy) return;
        try
        {
            var dialog = new OpenFileDialog
            {
                Title = "Импорт настроек HeroTweaker",
                Filter = "Настройки HeroTweaker (*.json)|*.json|Все файлы (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };
            if (dialog.ShowDialog() != true) return;

            ExportedSettingsFile? file;
            try
            {
                var json = await File.ReadAllTextAsync(dialog.FileName);
                file = JsonSerializer.Deserialize<ExportedSettingsFile>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Не удалось прочитать файл настроек: {ex.Message}", "Импорт настроек", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var entries = file?.Tweaks ?? new List<ExportedTweakEntry>();
            var ids = TweakIdMigrator.Normalize(entries.Select(entry => entry.Id));
            if (ids.Count == 0)
            {
                MessageBox.Show("В файле нет твиков для импорта.", "Импорт настроек", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var lookup = _allTweaks.ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
            var known = ids.Where(id => lookup.ContainsKey(id)).Select(id => lookup[id]).ToList();
            var available = known.Where(t => t.IsAvailable).ToList();
            var unavailableCount = known.Count - available.Count;
            var unknownCount = ids.Count - known.Count;
            var toEnable = available.Where(t => !t.CurrentState || !t.TargetState).ToList();
            var alreadyCount = available.Count - toEnable.Count;

            if (available.Count == 0)
            {
                var lines = new List<string> { "В файле не найдено применимых твиков." };
                if (unavailableCount > 0) lines.Add($"Недоступно на этой редакции Windows: {unavailableCount}.");
                if (unknownCount > 0) lines.Add($"Неизвестных приложению твиков: {unknownCount}.");
                MessageBox.Show(string.Join("\n", lines), "Импорт настроек", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var message = $"Найдено твиков в файле: {ids.Count}.\nПрименимо на этом ПК: {available.Count}.\nУже включено: {alreadyCount}.\nБудет включено: {toEnable.Count}." +
                (unavailableCount > 0 ? $"\nПропущено недоступных на этой редакции: {unavailableCount}." : string.Empty) +
                (unknownCount > 0 ? $"\nПропущено неизвестных ID: {unknownCount}." : string.Empty) +
                "\n\nПрименить настройки из файла?";
            var confirm = MessageBox.Show(message, "Импорт настроек", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;
            if (toEnable.Count == 0)
            {
                NotifyUser("Все применимые твики из файла уже включены.", "info");
                return;
            }

            EnsureDriftStateLoaded();
            var (_, error) = await ApplyTweakSetCoreAsync(toEnable, "Импорт настроек", "Импорт завершён: применено твиков — {count}.");
            if (error != null)
                MessageBox.Show($"Импорт завершился с ошибкой: {error}", "Импорт настроек", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось импортировать настройки: {ex.Message}", "Импорт настроек", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Экспорт журнала транзакций (аудит) в Markdown или JSON.</summary>
    public async Task ExportJournalAsync()
    {
        if (IsGlobalBusy) return;
        try
        {
            var records = TransactionManager.GetHistory().ToList();
            if (records.Count == 0)
            {
                NotifyUser("Журнал транзакций пуст — экспортировать нечего.", "warning");
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Экспорт журнала транзакций",
                Filter = "Markdown (*.md)|*.md|JSON (*.json)|*.json",
                FileName = $"HeroTweaker-журнал-{DateTime.Now:yyyyMMdd-HHmm}.md",
                DefaultExt = ".md",
                AddExtension = true,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog() != true) return;

            bool asMarkdown = dialog.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) == false;
            string content = asMarkdown ? BuildJournalMarkdown(records) : BuildJournalJson(records);
            await File.WriteAllTextAsync(dialog.FileName, content, new UTF8Encoding(false));
            NotifyUser($"Журнал экспортирован: {records.Count} записей.", "success");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось экспортировать журнал: {ex.Message}", "Экспорт журнала", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string BuildJournalMarkdown(List<TransactionRecord> records)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Журнал транзакций HeroTweaker");
        sb.AppendLine($"Экспортировано: {DateTime.Now:dd.MM.yyyy HH:mm} · записей: {records.Count}");
        sb.AppendLine();
        sb.AppendLine("| Дата (локальная) | Твик | Категория | Действие | Снимков |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var r in records)
        {
            string action = r.IsRolledBack ? "Откачен" : (r.IsApplied ? "Применен" : "Изменён");
            sb.AppendLine($"| {r.Timestamp.ToLocalTime():dd.MM.yyyy HH:mm} | {EscapeMd(r.TweakName)} | {EscapeMd(r.Category)} | {action} | {r.Snapshots.Count} |");
        }
        return sb.ToString();
    }

    private static string BuildJournalJson(List<TransactionRecord> records)
        => JsonSerializer.Serialize(records, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    /// <summary>Экспорт истории проверок и восстановлений дрейфа.</summary>
    public async Task ExportDriftReportAsync()
    {
        if (IsGlobalBusy) return;
        try
        {
            EnsureDriftStateLoaded();
            var sessions = _driftState.Sessions ?? new List<DriftSessionRecord>();
            if (sessions.Count == 0 && _driftState.ExpectedTweakIds.Count == 0)
            {
                NotifyUser("История дрейфа пуста — экспортировать нечего.", "warning");
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Экспорт истории дрейфа",
                Filter = "Markdown (*.md)|*.md|JSON (*.json)|*.json",
                FileName = $"HeroTweaker-дрейф-{DateTime.Now:yyyyMMdd-HHmm}.md",
                DefaultExt = ".md",
                AddExtension = true,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog() != true) return;

            bool asMarkdown = dialog.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) == false;
            string content = asMarkdown ? BuildDriftMarkdown(sessions) : BuildDriftJson();
            await File.WriteAllTextAsync(dialog.FileName, content, new UTF8Encoding(false));
            NotifyUser($"История дрейфа экспортирована: сессий — {sessions.Count}.", "success");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось экспортировать историю дрейфа: {ex.Message}", "Экспорт дрейфа", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private string BuildDriftMarkdown(List<DriftSessionRecord> sessions)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# История дрейфа настроек HeroTweaker");
        sb.AppendLine($"Экспортировано: {DateTime.Now:dd.MM.yyyy HH:mm}");
        sb.AppendLine();
        sb.AppendLine($"Твиков в защите (ожидаемое состояние): **{_driftState.ExpectedTweakIds.Count}**");
        sb.AppendLine($"Последняя проверка: {(_driftState.LastCheck.HasValue ? _driftState.LastCheck.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : "—")}");
        sb.AppendLine();
        sb.AppendLine("## Сессии проверки");
        if (sessions.Count == 0)
        {
            sb.AppendLine("Проверок ещё не было.");
        }
        else
        {
            sb.AppendLine();
            sb.AppendLine("| Дата | Найдено сбросов | Восстановлено | Статус |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var s in sessions.OrderByDescending(x => x.Timestamp))
            {
                sb.AppendLine($"| {s.Timestamp.ToLocalTime():dd.MM.yyyy HH:mm} | {s.FoundCount} | {s.RestoredCount} | {EscapeMd(s.Status)} |");
            }
        }
        return sb.ToString();
    }

    private string BuildDriftJson()
        => JsonSerializer.Serialize(_driftState, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    /// <summary>Экспорт сравнения бенчмарка «до/после» в Markdown или JSON.</summary>
    public async Task ExportBenchmarkReportAsync()
    {
        if (IsGlobalBusy) return;
        try
        {
            if (BenchmarkBaseline == null)
            {
                NotifyUser("Сначала снимите исходный замер бенчмарка.", "warning");
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Экспорт сравнения бенчмарка",
                Filter = "Markdown (*.md)|*.md|JSON (*.json)|*.json",
                FileName = $"HeroTweaker-бенчмарк-{DateTime.Now:yyyyMMdd-HHmm}.md",
                DefaultExt = ".md",
                AddExtension = true,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog() != true) return;

            bool asMarkdown = dialog.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) == false;
            string content = asMarkdown ? BuildBenchmarkMarkdown() : BuildBenchmarkJson();
            await File.WriteAllTextAsync(dialog.FileName, content, new UTF8Encoding(false));
            NotifyUser("Сравнение бенчмарка экспортировано.", "success");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось экспортировать бенчмарк: {ex.Message}", "Экспорт бенчмарка", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private string BuildBenchmarkMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Сравнение производительности HeroTweaker");
        sb.AppendLine($"Экспортировано: {DateTime.Now:dd.MM.yyyy HH:mm}");

        if (BenchmarkBaseline != null)
        {
            sb.AppendLine();
            sb.AppendLine("## Замер «до изменений»");
            AppendBenchmarkResult(sb, BenchmarkBaseline);
        }
        if (BenchmarkAfter != null)
        {
            sb.AppendLine();
            sb.AppendLine("## Замер «после изменений»");
            AppendBenchmarkResult(sb, BenchmarkAfter);
        }
        if (BenchmarkBaseline != null && BenchmarkAfter != null)
        {
            sb.AppendLine();
            sb.AppendLine("## Сравнение");
            sb.AppendLine($"**Средний FPS:** {BenchmarkBaseline.AverageFps:F1} → {BenchmarkAfter.AverageFps:F1} (Δ {BenchmarkAfter.AverageFps - BenchmarkBaseline.AverageFps:+0.0;-0.0;0.0} FPS)");
            sb.AppendLine($"**1% low FPS:** {BenchmarkBaseline.OnePercentLowFps:F1} → {BenchmarkAfter.OnePercentLowFps:F1}");
            sb.AppendLine($"**Вероятная причина:** {BenchmarkAfter.PrimaryDiagnosis ?? "—"}");
            if (!string.IsNullOrEmpty(BenchmarkComparisonWarnings))
            {
                sb.AppendLine();
                sb.AppendLine("### Предупреждения о сопоставимости");
                sb.AppendLine(BenchmarkComparisonWarnings);
            }
            if (BenchmarkAfter.Recommendations != null && BenchmarkAfter.Recommendations.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("### Как исправить или проверить");
                foreach (var rec in BenchmarkAfter.Recommendations)
                {
                    sb.AppendLine($"- **{EscapeMd(rec.Title)}**: {EscapeMd(rec.Details)}");
                }
            }
        }
        return sb.ToString();
    }

    private void AppendBenchmarkResult(StringBuilder sb, FrameTimeBenchmarkResult r)
    {
        sb.AppendLine($"**Приложение:** {r.ExecutableName ?? "—"} · **дата:** {r.CapturedAtLocal:dd.MM.yyyy HH:mm}");
        sb.AppendLine($"- Средний FPS: {r.AverageFps:F1}");
        sb.AppendLine($"- 1% low FPS: {r.OnePercentLowFps:F1}");
        sb.AppendLine($"- 0.1% low FPS: {r.PointOnePercentLowFps:F1}");
        sb.AppendLine($"- Среднее время кадра: {r.AverageFrameTimeMs:F2} мс");
        sb.AppendLine($"- P99 времени кадра: {r.P99FrameTimeMs:F2} мс");
        if (r.TelemetrySampleCount > 0)
        {
            sb.AppendLine($"- CPU игры: {r.AverageGameCpuPercent:F1}% · RAM игры: {r.AverageGameWorkingSetMb:F0} МБ");
            sb.AppendLine($"- CPU системы: {r.AverageSystemCpuPercent:F1}% · RAM системы: {r.AverageSystemUsedMemoryGb:F1} ГБ");
            sb.AppendLine($"- Загрузка GPU: {r.AverageGpuLoadPercent:F1}% · температура: {r.AverageGpuTemperatureC:F1} °C · мощность: {r.AverageGpuPowerWatts:F0} Вт");
        }
        if (r.AverageHeroCpuPercent.HasValue || r.AverageHeroRamMb.HasValue)
        {
            sb.AppendLine($"- HeroTweaker: ЦП ср. {r.AverageHeroCpuPercent:F1}% / пик {r.PeakHeroCpuPercent:F1}% · ОЗУ ср. {r.AverageHeroRamMb:F0} МБ / пик {r.PeakHeroRamMb:F0} МБ · потоков {r.AverageHeroThreads:F1} (пик {r.PeakHeroThreads})");
        }
        if (!string.IsNullOrEmpty(r.PrimaryDiagnosis))
            sb.AppendLine($"- Вероятная причина: {EscapeMd(r.PrimaryDiagnosis)}");
    }

    private string BuildBenchmarkJson()
        => JsonSerializer.Serialize(
            new { baseline = BenchmarkBaseline, after = BenchmarkAfter, auto = BenchmarkAutoResult },
            new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    private static string EscapeMd(string value)
        => (value ?? string.Empty).Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");

    public void EnsureDriftStateLoaded()
    {
        if (_driftStateInitialized) return;
        _driftStateInitialized = true;
        var loaded = ProfileStorageService.LoadDriftState();
        if (loaded != null)
        {
            _driftState = loaded;
        }
        else
        {
            _driftState = new DriftState
            {
                ExpectedTweakIds = _allTweaks.Where(t => t.IsAvailable && t.CurrentState).Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            };
            ProfileStorageService.SaveDriftState(_driftState);
        }

        DriftSessions.Clear();
        foreach (var session in _driftState.Sessions.OrderByDescending(s => s.Timestamp).Take(30))
            DriftSessions.Add(session);
        OnPropertyChanged(nameof(DriftBaselineCount));
    }

    private void MarkDriftExpectation(TweakViewModel tweak, bool expected)
    {
        EnsureDriftStateLoaded();
        var list = _driftState.ExpectedTweakIds;
        bool exists = list.Any(id => string.Equals(id, tweak.Id, StringComparison.OrdinalIgnoreCase));
        if (expected && tweak.IsAvailable)
        {
            if (!exists) list.Add(tweak.Id);
        }
        else if (!expected && exists)
        {
            list.RemoveAll(id => string.Equals(id, tweak.Id, StringComparison.OrdinalIgnoreCase));
        }
        ProfileStorageService.SaveDriftState(_driftState);
        OnPropertyChanged(nameof(DriftBaselineCount));
        OnPropertyChanged(nameof(EnabledTweakCount));
    }

    private void StartDriftWatcher()
    {
        EnsureDriftStateLoaded();
        if (_driftTimer == null)
        {
            _driftTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            _driftTimer.Tick += async (_, _) => await CheckDriftAsync(manual: false);
        }
        _driftTimer.Start();
        _ = CheckDriftAsync(manual: false);
    }

    public async Task CheckDriftAsync(bool manual = false)
    {
        if (IsDriftChecking) return;
        EnsureDriftStateLoaded();
        await RunDriftCheckInternalAsync();
        if (manual && _driftedTweaks.Count == 0)
            NotifyUser("Проверка завершена: сброса настроек не обнаружено.", "success");
    }

    private async Task RunDriftCheckInternalAsync()
    {
        if (IsDriftChecking) return;
        IsDriftChecking = true;
        try
        {
            var expectedIds = _driftState.ExpectedTweakIds.ToList();
            var available = _allTweaks.Where(t => t.IsAvailable).ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
            var toCheck = expectedIds.Where(id => available.ContainsKey(id)).Select(id => available[id]).ToList();
            var driftedIds = await Task.Run(() => toCheck.Where(t => !t.CheckAppliedNow()).Select(t => t.Id).ToList());
            var drifted = driftedIds.Where(id => available.ContainsKey(id))
                .Select(id => available[id])
                .Select(t => new DriftedTweakInfo(t.Id, t.Name, t.Category))
                .ToList();

            _driftedTweaks.Clear();
            _driftedTweaks.AddRange(drifted);
            _driftState.LastCheck = DateTime.Now;
            LastDriftCheckText = $"Последняя проверка: {DateTime.Now:dd.MM.yyyy HH:mm:ss} · в защите: {toCheck.Count} · сброшено: {drifted.Count}";

            var signature = string.Join("|", drifted.Select(item => item.Id).OrderBy(id => id, StringComparer.OrdinalIgnoreCase));
            if (drifted.Count > 0 && !string.Equals(signature, _lastDriftSignature, StringComparison.Ordinal))
            {
                _lastDriftSignature = signature;
                AddDriftSession(new DriftSessionRecord
                {
                    Timestamp = DateTime.Now,
                    FoundCount = drifted.Count,
                    RestoredCount = 0,
                    Status = "Обнаружен сброс настроек",
                    TweakNames = drifted.Select(item => item.Name).Take(15).ToList()
                });
                NotifyUser($"Обнаружен сброс настроек: {drifted.Count} твиков. Открой раздел «Профили», чтобы вернуть настройки.", "warning");
            }
            else if (drifted.Count == 0)
            {
                _lastDriftSignature = string.Empty;
            }
            ProfileStorageService.SaveDriftState(_driftState);
        }
        catch (Exception ex)
        {
            LastDriftCheckText = $"Ошибка проверки дрейфа: {ex.Message}";
        }
        finally
        {
            IsDriftChecking = false;
        }
    }

    private void AddDriftSession(DriftSessionRecord record)
    {
        _driftState.Sessions.Insert(0, record);
        if (_driftState.Sessions.Count > 30)
            _driftState.Sessions.RemoveRange(30, _driftState.Sessions.Count - 30);
        DriftSessions.Insert(0, record);
        while (DriftSessions.Count > 30) DriftSessions.RemoveAt(DriftSessions.Count - 1);
        ProfileStorageService.SaveDriftState(_driftState);
    }

    public async Task RestoreDriftedTweaksAsync()
    {
        if (IsGlobalBusy || IsDriftRestoring) return;
        EnsureDriftStateLoaded();
        var targets = _driftedTweaks.ToList();
        if (targets.Count == 0)
        {
            NotifyUser("Сброшенных твиков не обнаружено.", "info");
            return;
        }

        IsDriftRestoring = true;
        try
        {
            var lookup = _allTweaks.Where(t => t.IsAvailable).ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
            var tweaks = targets.Where(item => lookup.ContainsKey(item.Id)).Select(item => lookup[item.Id]).Distinct().ToList();
            if (tweaks.Count == 0)
            {
                NotifyUser("Нет доступных твиков для восстановления.", "warning");
                return;
            }

            var (applied, error) = await ApplyTweakSetCoreAsync(tweaks, "Восстановление настроек", "Настройки восстановлены: твиков — {count}.");
            AddDriftSession(new DriftSessionRecord
            {
                Timestamp = DateTime.Now,
                FoundCount = targets.Count,
                RestoredCount = applied,
                Status = error == null && applied == targets.Count ? "Настройки восстановлены" : "Восстановлено частично",
                TweakNames = targets.Select(item => item.Name).Take(15).ToList()
            });
            if (error != null)
                MessageBox.Show($"Восстановление настроек прошло с ошибкой: {error}", "Защита настроек", MessageBoxButton.OK, MessageBoxImage.Warning);
            await RunDriftCheckInternalAsync();
        }
        finally
        {
            IsDriftRestoring = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task<(int Applied, string? Error)> ApplyTweakSetCoreAsync(IReadOnlyList<TweakViewModel> tweaks, string progressPrefix, string doneStatusTemplate)
    {
        if (tweaks.Count == 0) return (0, null);
        var pendingTargets = new List<TweakViewModel>();
        foreach (var tw in tweaks)
        {
            if (!tw.IsAvailable) continue;
            tw.RefreshState();
            if (!tw.CurrentState) pendingTargets.Add(tw);
        }
        if (pendingTargets.Count == 0) return (0, null);

        IsGlobalBusy = true;
        ProgressValue = 0;
        IsProgressIndeterminate = false;
        IsTweakApplying = true;
        TweakApplyTone = "running";
        TweakApplyProgress = 0;
        TweakApplyDone = 0;
        TweakApplyTotal = pendingTargets.Count;
        TweakApplyStatus = $"{progressPrefix}: подготовка…";
        int applied = 0;
        try
        {
            foreach (var tw in pendingTargets)
            {
                if (!tw.IsAvailable) continue;
                tw.TargetState = true;
                TweakApplyStatus = $"{progressPrefix}: {tw.Name}";
                var record = await tw.CommitChangeWithTransactionAsync();
                if (record != null) await TransactionManager.CommitTransactionAsync(record);
                MarkDriftExpectation(tw, true);
                applied++;
                TweakApplyDone = applied;
                var percent = (double)applied / pendingTargets.Count * 100;
                ProgressValue = percent;
                TweakApplyProgress = percent;
                await Task.Delay(60);
            }

            foreach (var t in _allTweaks) t.RefreshState();
            RefreshAuditHistory();
            await RecalculateHealthScoreAsync();
            TweakApplyTone = "done";
            TweakApplyProgress = 100;
            TweakApplyStatus = doneStatusTemplate.Replace("{count}", applied.ToString());
            await Task.Delay(1800);
            return (applied, null);
        }
        catch (Exception ex)
        {
            TweakApplyTone = "error";
            TweakApplyStatus = $"Ошибка применения: {ex.Message}";
            return (applied, ex.Message);
        }
        finally
        {
            IsGlobalBusy = false;
            IsTweakApplying = false;
            TweakApplyStatus = string.Empty;
            TweakApplyTone = "running";
            TweakApplyProgress = 0;
            TweakApplyDone = 0;
            TweakApplyTotal = 0;
            StatusMessage = string.Empty;
            OnPropertyChanged(nameof(PendingCount));
            OnPropertyChanged(nameof(HasPendingChanges));
            OnPropertyChanged(nameof(EnabledTweakCount));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void RegisterPauseUpdatesTweak()
    {
        const string id = "wu_pause_updates";
        if (_allTweaks.Any(t => t.Id == id)) return;

        var tweak = new PauseUpdatesTweak(
            id,
            "Приостановить обновления Windows на 35 дней",
            "Приостанавливает обновления качества и функций через политики Windows Update на 35 дней с текущей даты.",
            "Обновления");
        Func<Task> revertAction = () => tweak.RollbackAsync();
        Func<TransactionRecord?> snapshotFunc = () =>
        {
            var r = new TransactionRecord { TweakId = id, TweakName = tweak.Name, Category = tweak.Category };
            foreach (var valueName in PauseUpdatesTweak.RegistryValueNames)
            {
                try
                {
                    var s = TransactionManager.CreateRegistrySnapshot(RegistryHive.LocalMachine, PauseUpdatesTweak.RegistrySubKey, valueName);
                    if (s != null) r.Snapshots.Add(s);
                }
                catch { }
            }
            return r;
        };

        var vm = new TweakViewModel(tweak, revertAction, snapshotFunc, false, RiskLevel.Advanced, unsupportedOnHome: true)
        {
            UserWhy = "При включении записывается текущая дата начала паузы: обновления качества и функций не устанавливаются 35 дней, после чего пауза истекает автоматически.",
            TechDetails = "WindowsUpdate: PauseQualityUpdatesStartTime и PauseFeatureUpdatesStartTime = текущая дата (yyyy-MM-dd). Действует 35 дней; при откате значения удаляются. Политика Pro+/Enterprise/Education.",
            RebootText = "После обновления политики (до 24 часов) или перезагрузки",
            OnPendingStateChanged = () =>
            {
                OnPropertyChanged(nameof(PendingCount));
                OnPropertyChanged(nameof(HasPendingChanges));
            }
        };
        _allTweaks.Add(vm);
    }

    private void AddExperimentalCustomTweak(
        ITweak tweak,
        Func<Task> revertAction,
        Func<TransactionRecord?> snapshotFunc,
        RiskLevel risk,
        string userWhy,
        string techDetails,
        string rebootReq,
        bool homeUnsupported = false)
    {
        if (_allTweaks.Any(t => t.Id == tweak.Id)) return;

        var vm = new TweakViewModel(tweak, revertAction, snapshotFunc, false, risk, homeUnsupported)
        {
            UserWhy = userWhy,
            TechDetails = techDetails,
            RebootText = rebootReq,
            OnPendingStateChanged = () =>
            {
                OnPropertyChanged(nameof(PendingCount));
                OnPropertyChanged(nameof(HasPendingChanges));
            }
        };
        _allTweaks.Add(vm);
    }

    private void RegisterExperimentalTweaks()
    {
        RegTweak("exp_win32_priority_separation", "Экспериментально: квант планировщика 0x28", "Устанавливает Win32PrioritySeparation = 0x28 (короткий фиксированный квант без foreground-boost). Нет подтверждённого выигрыша, возможен рост переключений контекста и энергопотребления.", "Экспериментальное",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 0x28, 2,
            risk: RiskLevel.Experimental,
            userWhy: "Экспериментальный профиль планировщика для проверки влияния на задержки и FPS. Может снизить пропускную способность CPU, повысить энергопотребление и ухудшить отзывчивость фоновых задач; сравнивай бенчмарком до и после.",
            techWhy: "HKLM\\SYSTEM\\CurrentControlSet\\Control\\PriorityControl: Win32PrioritySeparation = 0x28 (40, DWORD). Исходное значение чаще всего 2 (0x2) или 0x26; при откате возвращается 2, а при откате из журнала — сохранённый снимок. Требуется перезагрузка ПК.",
            rebootReq: "Требуется перезагрузка ПК");

        RegTweak("exp_global_timer_resolution", "Экспериментально: глобальный таймер 0.5 мс", "Включает недокументированный параметр GlobalTimerResolutionRequests = 1. Разрешает приложениям глобально запрашивать высокое разрешение таймера; повышает частоту прерываний и энергопотребление.", "Экспериментальное",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests", 1, 0,
            delKey: true,
            risk: RiskLevel.Experimental,
            userWhy: "Экспериментальный параметр ядра Windows 11 для восстановления старого глобального поведения таймера. Microsoft его не документирует; возможны рост энергопотребления, температуры и непредсказуемое влияние на разные игры.",
            techWhy: "HKLM\\SYSTEM\\CurrentControlSet\\Control\\Session Manager\\kernel: GlobalTimerResolutionRequests = 1 (DWORD). При откате значение удаляется. Требуется перезагрузка ПК.",
            rebootReq: "Требуется перезагрузка ПК");

        var hpet = new HpetPlatformClockTweak(
            "exp_hpet_platform_clock",
            "Экспериментально: принудительный platform clock (HPET)",
            "Включает BCD-опцию useplatformclock true для использования платформенного таймера. Нет подтверждённого выигрыша; возможны ухудшение задержки, рост энергопотребления и проблемы с загрузкой.",
            "Экспериментальное");
        AddExperimentalCustomTweak(
            hpet,
            () => hpet.RollbackAsync(),
            () =>
            {
                var record = new TransactionRecord { TweakId = hpet.Id, TweakName = hpet.Name, Category = hpet.Category };
                try
                {
                    var snapshot = TransactionManager.CreateBcdSnapshot(HpetPlatformClockTweak.BcdElement);
                    if (snapshot != null) record.Snapshots.Add(snapshot);
                }
                catch { }
                return record;
            },
            RiskLevel.Experimental,
            "Экспериментальная BCD-настройка таймера. HPET/platform clock может ухудшить задержки и энергопотребление на современных ПК; не включай без возможности откатить загрузку.",
            "BCD (текущая запись {current}): bcdedit /set {current} useplatformclock true. При откате выполняется bcdedit /deletevalue {current} useplatformclock; для журнала сохраняется снимок BCD. Требуется перезагрузка ПК.",
            "Требуется перезагрузка ПК");

        var tcp = new TcpAllInterfacesLowLatencyTweak(
            "exp_tcp_low_latency",
            "Экспериментально: отключить Nagle на всех интерфейсах",
            "Записывает TcpAckFrequency=1, TCPNoDelay=1 и TcpDelAckTicks=0 для всех сетевых интерфейсов TCP/IP. Нет подтверждённого выигрыша в современных играх, растёт число пакетов и прерываний.",
            "Экспериментальное");
        AddExperimentalCustomTweak(
            tcp,
            () => tcp.RollbackAsync(),
            () =>
            {
                var record = new TransactionRecord { TweakId = tcp.Id, TweakName = tcp.Name, Category = tcp.Category };
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                    using var root = baseKey.OpenSubKey(TcpAllInterfacesLowLatencyTweak.InterfacesPath);
                    if (root != null)
                    {
                        foreach (var subKeyName in root.GetSubKeyNames())
                        {
                            var subKeyPath = $@"{TcpAllInterfacesLowLatencyTweak.InterfacesPath}\{subKeyName}";
                            foreach (var valueName in TcpAllInterfacesLowLatencyTweak.ValueNames)
                            {
                                try
                                {
                                    var snapshot = TransactionManager.CreateRegistrySnapshot(RegistryHive.LocalMachine, subKeyPath, valueName);
                                    if (snapshot != null) record.Snapshots.Add(snapshot);
                                }
                                catch { }
                            }
                        }
                    }
                }
                catch { }
                return record;
            },
            RiskLevel.Experimental,
            "Экспериментальное отключение алгоритма Nagle сразу на всех сетевых интерфейсах. Может увеличить нагрузку на CPU и число пакетов; для обычного интернета и большинства современных игр выигрыш не подтверждён.",
            "HKLM\\SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces\\*: TcpAckFrequency=1, TCPNoDelay=1, TcpDelAckTicks=0 (DWORD). При откате значения удаляются; снимки всех интерфейсов сохраняются в журнале транзакций. Требуется перезагрузка ПК.",
            "Требуется перезагрузка ПК");

        MultiRegTweak("exp_prefetch_disable", "Экспериментально: отключить Prefetch и Superfetch", "Устанавливает EnablePrefetcher=0 и EnableSuperfetch=0. На SSD может ухудшить запуск часто используемых программ; параметр считается устаревшим для современных накопителей.", "Экспериментальное",
            new[]
            {
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnablePrefetcher", 0, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnableSuperfetch", 0, 0, deleteValueOnRollback: true)
            },
            risk: RiskLevel.Experimental,
            userWhy: "Экспериментальное отключение упреждающей загрузки Windows. Может немного снизить фоновую активность диска, но на SSD чаще ухудшает время запуска приложений и не даёт подтверждённого прироста FPS.",
            techWhy: "HKLM\\SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management\\PrefetchParameters: EnablePrefetcher = 0, EnableSuperfetch = 0 (DWORD). При откате значения удаляются (обычно Windows использует 3). Требуется перезагрузка ПК.",
            rebootReq: "Требуется перезагрузка ПК");

        var coreParking = new CoreParkingTweak(
            "exp_core_parking_disable",
            "Экспериментально: отключить парковку ядер",
            "Устанавливает минимальную долю незапаркованных ядер 100% для активной схемы питания через powercfg (AC и DC). Может увеличить нагрев, энергопотребление и шум, особенно на ноутбуках.",
            "Экспериментальное");
        AddExperimentalCustomTweak(
            coreParking,
            () => coreParking.RollbackAsync(),
            () =>
            {
                var record = new TransactionRecord { TweakId = coreParking.Id, TweakName = coreParking.Name, Category = coreParking.Category };
                try
                {
                    var subKeyPath = CoreParkingTweak.GetActiveSchemeSettingSubKey();
                    if (!string.IsNullOrWhiteSpace(subKeyPath))
                    {
                        foreach (var valueName in new[] { "ACSettingIndex", "DCSettingIndex" })
                        {
                            try
                            {
                                var snapshot = TransactionManager.CreateRegistrySnapshot(RegistryHive.LocalMachine, subKeyPath, valueName);
                                if (snapshot != null) record.Snapshots.Add(snapshot);
                            }
                            catch { }
                        }
                    }
                }
                catch { }
                return record;
            },
            RiskLevel.Experimental,
            "Экспериментальное отключение парковки ядер для текущей схемы питания. На ноутбуках и в простоях повышает энергопотребление и нагрев; выигрыш в играх зависит от CPU и не гарантирован.",
            "powercfg /setacvalueindex <активная схема> SUB_PROCESSOR 0cc5b647-c1df-4637-891a-dec35c318583 100, то же для dc, затем /setactive. Исходные ACSettingIndex/DCSettingIndex сохраняются в experimental-originals.json и снимках транзакций; при откате восстанавливаются и выполняется /setactive.",
            "Мгновенно");

        MultiRegTweak("exp_cpu_mitigations_disable", "Экспериментально: отключить Spectre/Meltdown-митигации", "Устанавливает FeatureSettingsOverride = 3 и FeatureSettingsOverrideMask = 3, отключая основные программные CPU-митигации. Критически снижает защиту от Spectre/Meltdown — только для тестов и изолированных систем.", "Экспериментальное",
            new[]
            {
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverride", 3, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverrideMask", 3, 0, deleteValueOnRollback: true)
            },
            risk: RiskLevel.Experimental,
            userWhy: "Экспериментальное снижение стоимости CPU-митигаций для диагностики влияния на производительность. Отключает защиту от Spectre/Meltdown и других атак по сторонним каналам; не используй на рабочей или подключённой к интернету системе.",
            techWhy: "HKLM\\SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management: FeatureSettingsOverride = 3, FeatureSettingsOverrideMask = 3 (DWORD). При откате значения удаляются. Требуется перезагрузка ПК.",
            rebootReq: "Требуется перезагрузка ПК");

        RegTweak("exp_sudo_disable", "Экспериментально: запретить Sudo for Windows", "Политика Sudo: Enabled = 0 (Disabled). Полностью запрещает sudo.exe даже при включённой настройке в параметрах Windows. Только Windows 11 24H2+ Pro/Enterprise/Education.", "Экспериментальное",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Sudo", "Enabled", 0, 0,
            delKey: true,
            risk: RiskLevel.Experimental,
            userWhy: "Экспериментальная политика для проверки поведения sudo.exe. Запрещает использование Sudo for Windows; подходит только для Windows 11 24H2+ редакций Pro+, на Home и старых сборках не действует.",
            techWhy: "HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\Sudo: Enabled = 0 (DWORD, режим Disabled по Sudo.admx). При откате значение удаляется; отсутствие политики разрешает sudo после включения в параметрах. Редакции Pro+.",
            rebootReq: "Требуется перезагрузка ПК",
            homeUnsupported: true);

        RegTweak("exp_administrator_protection", "Экспериментально: включить Administrator protection", "Устанавливает TypeOfAdminApprovalMode = 2 (Admin Approval Mode with Administrator protection). Каждое повышение прав требует подтверждения Windows Hello/PIN/пароля и перезагрузки; ломает часть сценариев Hyper-V, WSL, сетевых дисков и LAPS.", "Экспериментальное",
            RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "TypeOfAdminApprovalMode", 2, 1,
            risk: RiskLevel.Experimental,
            userWhy: "Экспериментальное включение Administrator protection из Windows 11 24H2/25H2 с KB5120998. Требуется настроенный Windows Hello или пароль; после перезагрузки каждое действие с правами администратора будет требовать подтверждения. Не включай при использовании Hyper-V, WSL под администратором, LAPS или сетевых дисков.",
            techWhy: "HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System: TypeOfAdminApprovalMode = 2 (DWORD; 1 — Legacy Admin Approval Mode, 2 — Admin Approval Mode with Administrator protection). При откате возвращается 1. Поддерживается Windows 11 Home/Pro/Enterprise/Education с KB5120998; требуется Windows Hello и перезагрузка.",
            rebootReq: "Требуется перезагрузка ПК");

        RegTweak("exp_energy_saver_always_on", "Экспериментально: Energy Saver всегда включён", "Политика EnableEnergySaver = 1 включает постоянно активный режим энергосбережения. Снижает энергопотребление, но может ограничивать фоновую производительность; политика отмечена Microsoft как Insider Preview и доступна в редакциях Pro+.", "Экспериментальное",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Power\EnergySaver", "EnableEnergySaver", 1, 0,
            delKey: true,
            risk: RiskLevel.Experimental,
            userWhy: "Экспериментальная проверка постоянно включённого Energy Saver. Продлевает автономность, но может снизить отзывчивость фоновых задач и игр; на Windows 11 24H2/25H2 требует проверки на конкретной сборке.",
            techWhy: "HKLM\\SOFTWARE\\Policies\\Microsoft\\Power\\EnergySaver: EnableEnergySaver = 1 (DWORD, политика Power/Power.admx). При откате значение удаляется. Редакции Pro+ и более; возможна пометка Windows Insider Preview. Требуется перезагрузка ПК.",
            rebootReq: "Требуется перезагрузка ПК",
            homeUnsupported: true);
    }

    private void RegisterTweaks()
    {
        _allTweaks.Clear();
        DashboardTweaks.Clear();

        // 1. ПРИВАТНОСТЬ
        RegTweak("telemetry_disable", "Отключить телеметрию Windows", "Ограничивает сбор данных диагностических служб Microsoft.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, 1,
            isFeatured: true,
            userWhy: "Windows перестает непрерывно собирать и отправлять отчеты об использовании ПК, кликах и ошибках. Разгружает диск и фоновый трафик.",
            techWhy: "Выставляет AllowTelemetry = 0 (уровень Security). Блокирует провайдер событий ETW 'Microsoft-Windows-Diagnostics-Logging' и модуль Asimov.");

        RegTweak("advertising_id_disable", "Запретить рекламный ID", "Блокирует показ персонализированной рекламы в приложениях.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1,
            userWhy: "Приложения из Microsoft Store и игры больше не смогут отслеживать ваши интересы для показа целевой рекламы.",
            techWhy: "Отключает генерацию уникального GUID пользователя AdvertisingID в подсистеме Windows.System.UserProfile.AdvertisingManager.");

        RegTweak("cortana_disable", "Отключить Cortana", "Блокирует фоновый голосовой ассистент.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana", 0, 1, delKey: true,
            userWhy: "Полностью выгружает голосовой ассистент Cortana. Освобождает оперативную память и устраняет микрофонную активность в фоне.",
            techWhy: "Политика Windows Search: AllowCortana = 0. Запрещает запуск процессов SearchUI.exe / CortanaCore в фоновых сессиях DCOM.");

        RegTweak("activity_history", "Отключить журнал активности", "Запрещает Windows сохранять историю запущенных задач.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0, 1,
            userWhy: "Очищает ленту 'Timeline' и не сохраняет историю открытых вами файлов, вкладок браузера и программ.",
            techWhy: "PublishUserActivities = 0 и UploadUserActivities = 0. Прекращает синхронизацию Connected Devices Platform Service (CDPSvc) с облаком MSGraph.");

        RegTweak("typing_telemetry", "Отключить сбор данных клавиатуры", "Блокирует отправку шаблонов рукописного и экранного ввода.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, 0,
            userWhy: "Ограничивает сбор рукописных и текстовых данных, которые Windows использует для персонализации ввода.",
            techWhy: "RestrictImplicitInkCollection = 1. Запрещает Windows использовать данные рукописного и текстового ввода для персонализации.");

        RegTweak("app_diagnostics", "Запретить приложениям доступ к диагностике", "Ограничивает фоновый доступ сторонних программ к журналу диагностики.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsGetDiagnosticInfo", 2, 0,
            userWhy: "Сторонние утилиты не смогут сканировать журнал сбоев и системные ошибки других открытых программ.",
            techWhy: "AppPrivacy: LetAppsGetDiagnosticInfo = 2 (Deny). Ограничивает права capability 'appDiagnostics' в манифестах AppX/UWP.");

        RegTweak("location_tracking", "Отключить службы геолокации", "Блокирует встроенные системные датчики местоположения.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors", "DisableLocation", 1, 0,
            userWhy: "Сайты и фоновые программы не смогут непрерывно определять ваш физический город и координаты по Wi-Fi сетям.",
            techWhy: "DisableLocation = 1. Останавливает системный провайдер Sensor and Location Platform и геолокационные вызовы Windows.Devices.Geolocation.");

        RegTweak("bing_start_search", "Отключить поиск Bing в Пуске", "Убирает веб-страницы и рекламу из поисковой строки меню Пуск.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, 0, delKey: true,
            isFeatured: true,
            userWhy: "Поиск в Пуске находит нужные программы мгновенно, не зависая на подгрузку сайтов и новостей из интернета.",
            techWhy: "DisableSearchBoxSuggestions = 1. Блокирует HTTP-запросы Cortana/SearchApp к api.bing.com при вводе символов в Editbox Проводника.");

        RegTweak("web_search_disable", "Отключить веб-поиск Windows Search", "Поиск Windows ищет файлы только на локальном накопителе.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0, 1,
            userWhy: "Исключает отправку ваших поисковых запросов в интернет-поисковик Bing.",
            techWhy: "BingSearchEnabled = 0, CortanaConsent = 0 в Search ветке реестра текущего пользователя.");

        RegTweak("lockscreen_spotlight", "Отключить рекламу на экране блокировки", "Убирает встроенные рекламные советы и ссылки на экране входа.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "RotatingLockScreenEnabled", 0, 1,
            userWhy: "Экран блокировки перестает загружать из интернета случайные рекламные фотографии и промо-ссылки Microsoft.",
            techWhy: "ContentDeliveryManager: RotatingLockScreenEnabled = 0, SubscribedContent-338387Enabled = 0.");

        RegTweak("windows_consumer_features", "Запретить установку промо-приложений", "Блокирует скрытую установку игр (Candy Crush, TikTok) после апдейтов.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1, 0, delKey: true,
            userWhy: "Windows больше никогда не установит рекламные мобильные игры и мусорный софт без вашего спроса.",
            techWhy: "CloudContent: DisableWindowsConsumerFeatures = 1. Отключает триггер SilentInstalledApps в OOBE и Component Store.");

        RegTweak("tailored_experiences", "Отключить персонализацию диагностики", "Запрещает Microsoft предлагать рекламу на основе системных логов.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CloudContent", "DisableTailoredExperiencesWithDiagnosticData", 1, 0, delKey: true,
            userWhy: "Microsoft не сможет анализировать сбои ваших программ для подбора целевых подсказок в ОС.",
            techWhy: "DisableTailoredExperiencesWithDiagnosticData = 1. Отключает фоновый сопоставитель профилей в CloudContentManager.");

        RegTweak("feedback_notifications", "Отключить всплывающие опросы отчетов", "Windows больше не будет запрашивать обратную связь и оценки.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0, 1, delKey: true,
            userWhy: "Навсегда убирает всплывающие окна вида 'Насколько вероятно, что вы порекомендуете Windows 11 другу?'.",
            techWhy: "NumberOfSIUFInPeriod = 0. Полностью отключает периодический опрос подсистемы SIUF (System In-line User Feedback).");

        RegTweak("edge_prelaunch", "Запретить фоновый предзапуск Edge", "Предотвращает предварительную загрузку Edge в память при старте ОС.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\MicrosoftEdge\Main", "AllowPrelaunch", 0, 1, delKey: true,
            userWhy: "Браузер Microsoft Edge не будет висеть в памяти и тратить 200–300 МБ ОЗУ, пока вы его сами не откроете.",
            techWhy: "AllowPrelaunch = 0, AllowTabPreloading = 0. Запрещает системному планировщику запускать скрытые инстансы msedge.exe.");

        RegTweak("ceip_telemetry", "Отключить программу улучшения ПО (CEIP)", "Блокирует службу сбора отзывов о работе программ Windows.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\SQMClient\Windows", "CEIPEnable", 0, 1, delKey: true,
            userWhy: "Устраняет фоновый опрос установленного ПО и экономит процессорное время.",
            techWhy: "SQMClient: CEIPEnable = 0, StudyId = 0. Блокирует генерацию SQM-пакетов библиотекой sqmapi.dll.");

        RegTweak("clipboard_cloud_sync", "Отключить синхронизацию буфера обмена", "Отключает синхронизацию содержимого буфера обмена между устройствами.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Clipboard", "AllowCrossDeviceClipboard", 0, 1,
            userWhy: "Отключает передачу содержимого буфера обмена через функцию синхронизации Windows между устройствами.",
            techWhy: "AllowCrossDeviceClipboard = 0. Запрещает синхронизацию буфера обмена между устройствами через Windows.");

        RegTweak("remote_assistance_disable", "Запретить удалённую помощь Windows", "Отключает встроенную функцию Remote Assistance для входящих приглашений.", "Приватность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", 0, 1,
            risk: RiskLevel.Advanced,
            userWhy: "Подходит, если вы не используете удалённую помощь Windows. На сторонние программы удалённого доступа не влияет.",
            techWhy: "Remote Assistance: fAllowToGetHelp = 0. Отключает входящие сессии Windows Remote Assistance.");

        RegTweak("uac_disable", "Полностью отключить UAC", "Отключает Admin Approval Mode для всей системы. Это более радикальный режим; обычно достаточно убрать запросы администратору.", "Экспериментальное",
            RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 0, 1,
            risk: RiskLevel.Experimental,
            userWhy: "Отключает UAC целиком. Все процессы администратора получают полный токен без разделения на обычный и повышенный. Включай только если понимаешь последствия.",
            techWhy: "EnableLUA = 0 отключает Admin Approval Mode и связанные настройки UAC; Windows Security сообщает о снижении общей безопасности системы.",
            rebootReq: "Требуется перезагрузка ПК");

        RegTweak("smartscreen_disable", "Отключить фильтр SmartScreen", "Отключает проверку запускаемых файлов в интернете. Ускоряет запуск софта, но убирает предупреждения.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", 0, 1,
            risk: RiskLevel.Advanced,
            userWhy: "Убирает синее предупреждающее окно при первом запуске скачанных exe-файлов и устраняет задержку запуска программ без цифровой подписи.",
            techWhy: "EnableSmartScreen = 0. Отключает отправку хешей исполняемых файлов (SHA-256) в сервис SmartScreen Reputation Service.");

        RegTweak("tips_suggestions_off", "Отключить подсказки и предложения Windows", "Убирает всплывающие советы и рекомендации Windows, которые появляются во время работы.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338389Enabled", 0, 1,
            userWhy: "Windows перестаёт показывать периодические подсказки, советы и предложения по использованию системы.",
            techWhy: "ContentDeliveryManager: SubscribedContent-338389Enabled = 0. Отключает подписку на подсказки и предложения для текущего пользователя; не затрагивает персонализацию по диагностическим данным (DisableTailoredExperiencesWithDiagnosticData).");

        RegTweak("suggested_apps_off", "Запретить автоматическую установку предлагаемых приложений", "Отключает тихую установку рекомендованных приложений из Microsoft Store в фоне.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SilentInstalledAppsEnabled", 0, 1,
            userWhy: "Windows больше не будет автоматически скачивать и устанавливать предложенные приложения без вашего участия.",
            techWhy: "ContentDeliveryManager: SilentInstalledAppsEnabled = 0. Запрещает тихую установку рекомендованных приложений для текущего пользователя; дополняет политику DisableWindowsConsumerFeatures.");

        RegTweak("clipboard_history_off", "Отключить историю буфера обмена", "Выключает журнал буфера обмена Windows (Win+V).", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Clipboard", "EnableClipboardHistory", 0, 1,
            userWhy: "Скопированные данные больше не накапливаются в истории буфера обмена. Обычное копирование и вставка продолжают работать.",
            techWhy: "Clipboard: EnableClipboardHistory = 0. Отключает локальный журнал буфера обмена; синхронизация между устройствами управляется отдельным параметром AllowCrossDeviceClipboard.");

        RegTweak("explorer_sync_ads_off", "Отключить рекламные уведомления в Проводнике", "Убирает сервисные и рекламные уведомления облачных провайдеров в Проводнике.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", 0, 1,
            userWhy: "В Проводнике перестают появляться баннеры и подсказки облачных сервисов, например предложения OneDrive и Office.",
            techWhy: "Explorer\\Advanced: ShowSyncProviderNotifications = 0. Отключает уведомления sync provider в оболочке Проводника.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("recent_docs_off", "Отключить недавние файлы в Пуске и Jump List", "Убирает список недавно открытых документов из меню Пуск, списков перехода и Проводника.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackDocs", 0, 1,
            userWhy: "Windows перестаёт учитывать и показывать недавно открытые файлы. Настройки приватности и существующие файлы при этом не удаляются.",
            techWhy: "Explorer\\Advanced: Start_TrackDocs = 0. Отключает учёт недавних документов в меню Пуск, Jump List и Проводнике для текущего пользователя.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("copilot_disable", "Отключить Windows Copilot", "Отключает встроенного помощника Copilot в Windows 11. На старых сборках политика может не действовать.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, 0,
            delKey: true,
            userWhy: "Встроенный Copilot перестаёт открываться в интерфейсе Windows. Требуется Windows 11 23H2 или новее; на старых сборках параметр не используется.",
            techWhy: "WindowsCopilot: TurnOffWindowsCopilot = 1 (DWORD). Политика отключает Windows Copilot для текущего пользователя; при откате значение удаляется.",
            rebootReq: "После выхода из сеанса или перезагрузки",
            homeUnsupported: true);

        RegTweak("recall_disable", "Отключить Windows Recall", "Отключает сохранение снимков Recall в Windows 11 24H2+ на устройствах Copilot+.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1, 0,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "Политика запрещает Windows Recall сохранять периодические снимки активности. На устройствах без поддержки Recall или на старых сборках параметр не действует.",
            techWhy: "WindowsAI: DisableAIDataAnalysis = 1 (DWORD). Отключает анализ данных и снимки Recall для устройства; при откате значение удаляется.",
            rebootReq: "Требуется перезагрузка ПК",
            homeUnsupported: true);

        RegTweak("camera_apps_deny", "Запретить приложениям доступ к камере", "Запрещает приложениям использовать камеру через политику конфиденциальности Windows.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessCamera", 2, 0,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "Все приложения теряют доступ к камере на уровне политики Windows. Это может нарушить работу видеозвонков, камеры и приложений записи видео.",
            techWhy: "AppPrivacy: LetAppsAccessCamera = 2 (Force Deny). Политика действует для приложений Windows; при откате значение удаляется и возвращается управление пользователем.",
            rebootReq: "После перезапуска приложения или перезагрузки");

        RegTweak("microphone_apps_deny", "Запретить приложениям доступ к микрофону", "Запрещает приложениям использовать микрофон через политику конфиденциальности Windows.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessMicrophone", 2, 0,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "Все приложения теряют доступ к микрофону на уровне политики Windows. Это может нарушить работу звонков, Discord, OBS и голосового ввода.",
            techWhy: "AppPrivacy: LetAppsAccessMicrophone = 2 (Force Deny). Политика действует для приложений Windows; при откате значение удаляется и возвращается управление пользователем.",
            rebootReq: "После перезапуска приложения или перезагрузки");

        RegTweak("recent_programs_off", "Отключить недавние программы в Пуске", "Убирает список недавно запущенных приложений из меню «Пуск».", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackProgs", 0, 1,
            userWhy: "Windows перестаёт учитывать и показывать недавно запущенные программы в меню «Пуск».",
            techWhy: "Explorer\\Advanced: Start_TrackProgs = 0. Отключает учёт недавних приложений в меню «Пуск» для текущего пользователя; не затрагивает список недавних документов Start_TrackDocs.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("privacy_online_speech_policy", "Отключить онлайн-распознавание речи (политика)", "Запрещает Windows отправлять голосовой ввод в облачную службу распознавания речи. Не влияет на обычный ввод с клавиатуры.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\InputPersonalization", "AllowInputPersonalization", 0, 1,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "Онлайн-диктовка и голосовой ввод перестанут использовать облачное распознавание. Клавиатура, мышь и обычные приложения продолжат работать как раньше.",
            techWhy: "InputPersonalization: AllowInputPersonalization = 0 (DWORD). Политика отключает онлайн-персонализацию ввода и облачную речь; при откате значение удаляется. Редакции Pro+/Enterprise/Education.",
            rebootReq: "После выхода из сеанса или перезагрузки",
            homeUnsupported: true);

        RegTweak("privacy_online_speech_user", "Отключить онлайн-распознавание речи (для Home)", "Пользовательский параметр отключения онлайн-распознавания речи, доступный и в Windows Home.", "Приватность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0, 1,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "Онлайн-диктовка перестаёт отправлять голос в облако; настройка действует для текущего пользователя и работает в домашней редакции.",
            techWhy: "HKCU\\Software\\Microsoft\\Speech_OneCore\\Settings\\OnlineSpeechPrivacy: HasAccepted = 0 (DWORD). Пользовательский переключатель согласия на онлайн-распознавание речи; при откате значение удаляется.",
            rebootReq: "После выхода из сеанса или перезагрузки");

        RegTweak("privacy_notifications_access", "Запретить приложениям доступ к уведомлениям", "Запрещает всем приложениям читать уведомления Windows через политику AppPrivacy.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessNotifications", 2, 0,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "Приложения теряют доступ к уведомлениям: помощники, виджеты и часть фоновых сервисов могут работать иначе.",
            techWhy: "AppPrivacy: LetAppsAccessNotifications = 2 (Force Deny). Политика запрещает приложениям доступ к уведомлениям; при откате значение удаляется.",
            rebootReq: "После перезапуска приложения или перезагрузки",
            homeUnsupported: true);

        RegTweak("privacy_background_apps_policy", "Запретить приложениям работать в фоне (политика)", "Запрещает приложениям Windows работать в фоне через политику AppPrivacy. Отдельно от пользовательского твика фоновых приложений.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground", 2, 0,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "Почта, мессенджеры, синхронизация и другие приложения перестанут обновляться в фоне, пока вы их не открыли.",
            techWhy: "AppPrivacy: LetAppsRunInBackground = 2 (Force Deny). Политика запрещает фоновую активность приложений Windows; при откате значение удаляется.",
            rebootReq: "После перезапуска приложения или перезагрузки",
            homeUnsupported: true);

        MultiRegTweak("privacy_voice_activation", "Запретить голосовую активацию приложений", "Запрещает приложениям активироваться по голосовой команде, в том числе на экране блокировки.", "Приватность",
            new[]
            {
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsActivateWithVoice", 2, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsActivateWithVoiceAboveLock", 2, 0, deleteValueOnRollback: true)
            },
            risk: RiskLevel.Advanced,
            userWhy: "Приложения не смогут активироваться по ключевому слову, в том числе на экране блокировки; обычный доступ к микрофону это не отключает.",
            techWhy: "AppPrivacy: LetAppsActivateWithVoice = 2 и LetAppsActivateWithVoiceAboveLock = 2 (Force Deny). Политики запрещают голосовую активацию приложений; при откате значения удаляются.",
            rebootReq: "После перезапуска приложения или перезагрузки",
            homeUnsupported: true);

        MultiRegTweak("privacy_personal_data_pack", "Запретить приложениям доступ к личным данным", "Запрещает приложениям доступ к контактам, календарю, почте, сообщениям, журналу звонков и данным учётной записи.", "Приватность",
            new[]
            {
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessContacts", 2, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessCalendar", 2, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessEmail", 2, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessMessaging", 2, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessCallHistory", 2, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessAccountInfo", 2, 0, deleteValueOnRollback: true)
            },
            risk: RiskLevel.Advanced,
            userWhy: "Приложения теряют доступ к контактам, календарю, почте, сообщениям, журналу звонков и данным учётной записи; сценарии интеграции с почтой и календарём могут нарушиться.",
            techWhy: "AppPrivacy: LetAppsAccessContacts, LetAppsAccessCalendar, LetAppsAccessEmail, LetAppsAccessMessaging, LetAppsAccessCallHistory, LetAppsAccessAccountInfo = 2 (Force Deny). Политики запрещают доступ приложений к личным данным; при откате значения удаляются.",
            rebootReq: "После перезапуска приложения или перезагрузки",
            homeUnsupported: true);

        RegTweak("privacy_wer_disabled", "Отключить отчёты об ошибках Windows (WER)", "Запрещает Windows Error Reporting собирать и отправлять отчёты о сбоях.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled", 1, 0,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "Windows перестаёт собирать и отправлять отчёты о сбоях; диагностировать проблемы приложений станет сложнее.",
            techWhy: "Windows Error Reporting: Disabled = 1 (DWORD, политика WerDisable_2). Отключает сбор и отправку отчётов WER; при откате значение удаляется.",
            rebootReq: "После перезагрузки ПК");

        RegTweak("privacy_find_my_device", "Отключить поиск устройства (Find My Device)", "Запрещает поиск потерянного устройства через учётную запись Microsoft.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\FindMyDevice", "AllowFindMyDevice", 0, 1,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "Функция «Найти моё устройство» перестанет определять местоположение ПК по запросу из учётной записи Microsoft.",
            techWhy: "FindMyDevice: AllowFindMyDevice = 0 (DWORD). Политика отключает Find My Device; при откате значение удаляется. Редакции Pro+/Enterprise/Education.",
            rebootReq: "После перезагрузки ПК",
            homeUnsupported: true);

        RegTweak("ai_click_to_do_disable", "Отключить Click to Do", "Отключает функцию Click to Do в Windows 11 24H2/25H2 на устройствах Copilot+ PC.", "Приватность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo", 1, 0,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "Сочетание Ctrl+Win/Q и действия Click to Do перестанут открываться. Требуется Windows 11 24H2+ и Copilot+ PC; на обычных ПК параметр может не действовать.",
            techWhy: "WindowsAI: DisableClickToDo = 1 (DWORD). Политика отключает Click to Do; при откате значение удаляется. Редакции Pro+/Enterprise/Education, Copilot+ PC.",
            rebootReq: "После выхода из сеанса или перезагрузки",
            homeUnsupported: true);

        MultiRegTweak("ai_paint_disable", "Отключить ИИ-функции Paint", "Убирает Cocreator, Generative Fill и Image Creator в Paint.", "Приватность",
            new[]
            {
                new MultiRegistryValue(RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Policies\Paint", "DisableCocreator", 1, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Policies\Paint", "DisableGenerativeFill", 1, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Policies\Paint", "DisableImageCreator", 1, 0, deleteValueOnRollback: true)
            },
            risk: RiskLevel.Safe,
            userWhy: "ИИ-кнопки Paint перестанут работать; обычные инструменты рисования не затрагиваются.",
            techWhy: "Paint: DisableCocreator = 1, DisableGenerativeFill = 1, DisableImageCreator = 1 (DWORD). Политики отключают ИИ-функции Paint; при откате значения удаляются.",
            rebootReq: "После перезапуска Paint или перезагрузки",
            homeUnsupported: true);

        RegTweak("ai_recall_remove", "Удалить компонент Windows Recall", "Отключает и удаляет компонент Recall на устройствах Copilot+ в Windows 11 24H2+. Существующие снимки удаляются безвозвратно.", "Экспериментальное",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "AllowRecallEnablement", 0, 1,
            delKey: true,
            risk: RiskLevel.Experimental,
            userWhy: "Компонент Recall удаляется, а сохранённые снимки стираются. Возврат может потребовать переустановки компонента и перезагрузки; на устройствах без Copilot+ параметр не действует.",
            techWhy: "WindowsAI: AllowRecallEnablement = 0 (DWORD). Запрещает включение и удаляет компонент Recall; при откате значение удаляется. Редакции Pro+/Enterprise/Education.",
            rebootReq: "Требуется перезагрузка ПК",
            homeUnsupported: true);

        // 2. ПРОИЗВОДИТЕЛЬНОСТЬ И ИГРЫ
        RegTweak("uac_silent_admin", "Убирать запрос UAC для администратора", "Автоматически одобряет запрос повышения прав от приложений. Обычные программы без запроса не принудительно запускаются от администратора.", "Экспериментальное",
            RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "ConsentPromptBehaviorAdmin", 0, 5,
            risk: RiskLevel.Experimental,
            userWhy: "Если учётная запись входит в группу администраторов, приложения, которым нужны права администратора, смогут запускаться без постоянного окна подтверждения. UAC остаётся включённым, но проверка согласия для таких запусков отключается.",
            techWhy: "ConsentPromptBehaviorAdmin = 0 (Elevate without prompting), значение по умолчанию — 5 (Prompt for consent for non-Windows binaries). Это меняет только поведение elevation prompt для администраторов в Admin Approval Mode; не принуждает обычные приложения запускаться с повышенными правами. Источник: политика Microsoft User Account Control.");

        RegTweak("anim_disable", "Отключить анимации окон", "Мгновенный отклик интерфейса без задержек при сворачивании окон.", "Производительность",
            RegistryHive.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1",
            isFeatured: true,
            userWhy: "Окна распахиваются и сворачиваются со скоростью клика, без медленного эффекта скольжения. Визуально система ощущается гораздо быстрее.",
            techWhy: "Control Panel\\Desktop\\WindowMetrics: MinAnimate = '0'. Отключает интерполяцию кадров анимации в Desktop Window Manager (DWM).");

        RegTweak("system_responsiveness", "Максимальная отзывчивость системы", "Снимает скрытый 20% резерв тактов CPU для фоновых задач.", "Производительность",
            RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", 0, 20,
            isFeatured: true,
            userWhy: "Windows отдает 100% мощности процессора активной игре или программе вместо искусственного резервирования 20% под фоновые службы.",
            techWhy: "SystemResponsiveness = 0 (DWORD). Отключает резервирование квантов CPU планировщиком Multimedia Class Scheduler Service (MMCSS).");

        RegTweak("network_throttling", "Отключить сетевое дросселирование", "Устраняет задержку сетевого стека, снижая пинг в играх.", "Производительность",
            RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF), 10,
            isFeatured: true,
            userWhy: "Устраняет скрытый лимит Windows, сдерживающий передачу сетевых пакетов во время прослушивания музыки, стриминга в Discord или видео.",
            techWhy: "NetworkThrottlingIndex = 0xFFFFFFFF (Disabled). Отключает драйверное ограничение стека NDIS на 10 пакетов/мс для мультимедийных сессий.");

        MultiRegTweak("game_scheduler_priority", "Повысить приоритет GPU в играх", "Назначает играм максимальный приоритет планировщика графики.", "Производительность",
            new[]
            {
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "GPU Priority", 8, 8),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority", 6, 2),
                new MultiRegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Scheduling Category", "High", "Medium")
            },
            userWhy: "Видеокарта в первую очередь обрабатывает кадры запущенной игры, уменьшая статтеры и микрофризы от фоновых окон.",
            techWhy: "Tasks\\Games: GPU Priority = 8, Priority = 6, Scheduling Category = High. Переводит D3D/Vulkan контекст в приоритетный планировщик WDDM; при откате возвращаются 8 / 2 / Medium.");

        RegTweak("gamedvr_disable", "Отключить Xbox Game DVR", "Выключает фоновый захват экрана в играх, устраняя статтеры.", "Производительность",
            RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 0, 1,
            userWhy: "Устраняет периодические микрофризы в сетевых играх, вызванные скрытой фоновой записью геймплея.",
            techWhy: "GameDVR_Enabled = 0, GameDVR_FSEBehaviorMode = 2. Отключает фоновые буферы кодировщика NVENC/AMF в GameBarFT.dll.");

        RegTweak("game_bar_fts", "Отключить оверлей Game Bar", "Снимает оверлей Xbox и освобождает видеопамять.", "Производительность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, 1,
            userWhy: "Отключает тяжелый всплывающий интерфейс Xbox Game Bar (Win+G) и освобождает ресурсы GPU.",
            techWhy: "AppCaptureEnabled = 0. Запрещает внедрение оверлейных хуков bcastdvr.exe в полноэкранные пайплайны DirectX.");

        RegTweak("hags_gpu", "Аппаратное ускорение планирования GPU (HAGS)", "Снижает задержки графического конвейера видеокарты.", "Производительность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, 1,
            userWhy: "Позволяет современной видеокарте напрямую управлять своей видеопамятью, разгружая процессор и повышая 1% Low FPS.",
            techWhy: "HwSchMode = 2. Включает Hardware-Accelerated GPU Scheduling в модели драйверов WDDM 2.7+.",
            rebootReq: "Требуется перезагрузка ПК");

        RegTweak("menu_show_delay", "Ускорить раскрытие меню (0 мс)", "Убирает задержку 400 мс при нажатии на контекстные меню и списки.", "Производительность",
            RegistryHive.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "0", "400",
            userWhy: "Контекстные меню открываются мгновенно, без стандартной задержки в полсекунды.",
            techWhy: "Control Panel\\Desktop: MenuShowDelay = '0' (вместо '400' мс). Устраняет системный таймер ожидания Win32 TrackPopupMenu.");

        RegTweak("mouse_hover_time", "Сократить задержку подсказок при наведении", "Меняет задержку события наведения интерфейса. Не ускоряет опрос мыши, клики или игровой Raw Input.", "Интерфейс",
            RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseHoverTime", "10", "400",
            userWhy: "Подсказки и hover-состояния появляются быстрее. На задержку регистрации клика и движение указателя в играх не влияет.",
            techWhy: "MouseHoverTime = '10' мс задаёт время неподвижности курсора до генерации WM_MOUSEHOVER через TrackMouseEvent. Не меняет частоту опроса устройства или WM_INPUT.");

        RegTweak("auto_end_tasks", "Автоматически закрывать зависшие задачи", "При выключении ПК не ждет ручного подтверждения закрытия программ.", "Производительность",
            RegistryHive.CurrentUser, @"Control Panel\Desktop", "AutoEndTasks", "1", "0",
            userWhy: "При выключении система больше не будет показывать экран 'Это приложение мешает выключению' и ждать клика.",
            techWhy: "AutoEndTasks = '1'. Предписывает подсистеме CSRSS завершать зависшие процессы без вывода диалогового окна EndTask.");

        RegTweak("wait_to_kill", "Ускорить выключение ПК (WaitToKill = 2с)", "Сокращает время ожидания ответа от служб перед завершением работы.", "Производительность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", "2000", "5000",
            userWhy: "Компьютер выключается и перезагружается ощутимо быстрее — система ждет зависшие службы всего 2 секунды.",
            techWhy: "WaitToKillServiceTimeout = '2000' (мс). Лимит ожидания диспетчера служб (SCM) перед отправкой сигнала принудительного завершения.");

        RegTweak("hung_app_timeout", "Быстрое завершение сбойных программ", "Сокращает тайм-аут распознавания зависших окон до 1 сек.", "Производительность",
            RegistryHive.CurrentUser, @"Control Panel\Desktop", "HungAppTimeout", "1000", "5000",
            userWhy: "Если программа намертво зависла, Windows сразу предложит ее закрыть, не дожидаясь нескольких минут.",
            techWhy: "HungAppTimeout = '1000' (мс). Тайм-аут отправки оконного сообщения WM_NULL перед пометкой процесса как 'Не отвечает'.");

        RegTweak("transparency_disable", "Отключить эффекты прозрачности", "Убирает эффекты размытия и акрила, разгружая видеопамять.", "Производительность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, 1,
            userWhy: "Разгружает встроенные видеокарты и старые GPU, экономя видеопамять за счет отключения эффектов акрила.",
            techWhy: "EnableTransparency = 0. Выключает сложные пиксельные шейдеры размытия фона Acrylic/Mica в конвейере DWM.");

        RegTweak("large_system_cache", "Включить большой системный кэш ОЗУ", "Выделяет больше оперативной памяти под дисковый кэш чтения/записи.", "Производительность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "LargeSystemCache", 1, 0,
            userWhy: "Подходит для ПК с 16+ ГБ оперативной памяти: ускоряет повторное открытие тяжелых программ и чтение файлов.",
            techWhy: "LargeSystemCache = 1. Переводит дисковый кэш файловой системы в серверный режим, увеличивая рабочий набор System Working Set.",
            rebootReq: "Требуется перезагрузка ПК");

        RegTweak("llmnr_disable", "Отключить протокол LLMNR", "Ускоряет разрешение локальных DNS-запросов и убирает лишний трафик.", "Производительность",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "EnableMulticast", 0, 1, delKey: true,
            userWhy: "Снижает задержки сетевого резолвера и защищает от перехвата учетных данных в локальных сетях.",
            techWhy: "DNSClient: EnableMulticast = 0. Блокирует широковещательные UDP 5355 запросы протокола Link-Local Multicast Name Resolution.");

        RegTweak("netbios_disable", "Ограничить запросы NetBIOS over TCP", "Снижает сетевой оверхед и закрывает устаревшие порты NetBIOS.", "Производительность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\NetBT\Parameters", "NoNameReleaseOnDemand", 1, 0,
            risk: RiskLevel.Advanced,
            userWhy: "Закрывает уязвимости устаревшего сетевого протокола NetBIOS и убирает мусорный фоновый трафик.",
            techWhy: "NoNameReleaseOnDemand = 1. Запрещает сетевым узлам принудительно запрашивать освобождение NetBIOS-имен через NetBT.sys.");

        RegTweak("paging_executive", "Удерживать ядро Windows полностью в RAM", "Запрещает сброс исполняемых файлов ядра ОС в файл подкачки на диск.", "Производительность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "DisablePagingExecutive", 1, 0,
            risk: RiskLevel.Advanced,
            userWhy: "Ядро Windows и системные драйверы всегда находятся в оперативной памяти, исключая задержки чтения с накопителя.",
            techWhy: "DisablePagingExecutive = 1. Запрещает подсистеме Memory Manager сбрасывать код ntoskrnl.exe и системных драйверов в pagefile.sys.",
            rebootReq: "Требуется перезагрузка ПК");

        RegTweak("power_throttling", "Отключить энергосберегающий троттлинг CPU", "Запрещает системе искусственно занижать тактовую частоту для фоновых задач.", "Производительность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1, 0,
            risk: RiskLevel.Advanced,
            userWhy: "Процессор не сбрасывает частоту фоновых игровых потоков, античитов и Discord. Идеально для стационарных ПК.",
            techWhy: "PowerThrottlingOff = 1. Отключает механизм EcoQoS планировщика потоков Windows для фоновых потоков исполнения.");

        RegTweak("fse_fullscreen_optimizations", "Переопределить режим полноэкранных оптимизаций", "Меняет системный параметр совместимости для игр. Результат зависит от конкретной игры и режима окна.", "Производительность",
            RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 2, 0,
            risk: RiskLevel.Advanced,
            userWhy: "Это не настройка мыши и не универсальный способ снизить input lag. Включай только для проверки конкретной игры и сравнивай результат.",
            techWhy: "GameDVR_FSEBehaviorMode = 2 в HKCU\\System\\GameConfigStore. Переопределяет поведение полноэкранной совместимости Windows; сам параметр не отключает DWM для всех игр и не меняет путь мышиного ввода.");

        RegTweak("vbs_disable", "Отключить VBS и Core Isolation", "Отключает изоляцию ядра. Дает чистый прирост FPS до 10% в играх, но ослабляет защиту ядра ОС.", "Производительность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 0, 1,
            risk: RiskLevel.Advanced,
            userWhy: "Дает мгновенный прирост 5–10% FPS в процессорозависимых играх, убирая оверхед постоянной виртуализации ядра Windows.",
            techWhy: "EnableVirtualizationBasedSecurity = 0. Выключает виртуализационную изоляцию HyperGuard и целостность кода гипервизора (HVCI).",
            rebootReq: "Требуется перезагрузка ПК");

        RegTweak("ipv6_disable", "Отключить протокол IPv6", "Отключает IPv6 на уровне системы. Снижает задержки в ряде игр, но может затронуть сервисы Microsoft.", "Производительность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters", "DisabledComponents", 0xFF, 0x00,
            risk: RiskLevel.Advanced,
            userWhy: "Устраняет задержки двойного опроса DNS (IPv4/IPv6) у провайдеров, которые не поддерживают нативно IPv6.",
            techWhy: "DisabledComponents = 0xFF. Полностью отключает биндинги сетевого стека Tcpip6.sys для всех физических адаптеров.");

        RegTweak("ntfs_disable_last_access", "Отключить запись времени доступа NTFS", "Устраняет постоянную перезапись метаданных файлов при каждом чтении с диска.", "Производительность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate", 1, 0,
            isFeatured: true,
            userWhy: "Каждый раз, когда Windows или игра открывает файл, система больше не тратит ресурсы на запись времени 'Когда файл был прочитан'. Увеличивает ресурс SSD и отзывчивость диска.",
            techWhy: "FileSystem: NtfsDisableLastAccessUpdate = 1 (DWORD). Отключает обновление временных меток $STANDARD_INFORMATION в файловой записи MFT при операциях IRP_MJ_READ.");

        RegTweak("ntfs_disable_8dot3", "Отключить генерацию имен 8.3 (MS-DOS)", "Ускоряет создание и поиск файлов в папках с десятками тысяч файлов.", "Производительность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisable8dot3NameCreation", 1, 0,
            userWhy: "Windows перестает создавать для каждого файла устаревшие короткие дубликаты имен времен DOS. Значительно ускоряет работу с тяжелыми каталогами и кэшами программ.",
            techWhy: "FileSystem: NtfsDisable8dot3NameCreation = 1. Исключает коллизии хэшей коротких имен в директориях и снижает нагрузку на драйвер Ntfs.sys.");

        RegTweak("disable_dynamic_ticks", "Отключить Dynamic Ticking таймера CPU", "Стабилизирует интервалы системных прерываний, снижая разброс кадровой задержки (frametime).", "Производительность",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "DisableDynamicTick", 1, 0,
            risk: RiskLevel.Advanced,
            userWhy: "Устраняет плавающие микростаттеры в играх, запрещая процессору произвольно объединять такты системного таймера для энергосбережения.",
            techWhy: "DisableDynamicTick = 1 (эквивалент bcdedit /set disabledynamictick yes). Обеспечивает строгую периодичность системного тика APIC таймера.",
            rebootReq: "Требуется перезагрузка ПК");

        RegTweak("background_apps_disable", "Ограничить фоновые приложения", "Запрещает фоновую работу приложений там, где Windows учитывает этот параметр.", "Производительность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, 0,
            risk: RiskLevel.Advanced,
            userWhy: "Может уменьшить активность Store-приложений, но также повлиять на уведомления и синхронизацию. Гарантированного прироста FPS нет.",
            techWhy: "GlobalUserDisabled = 1 для BackgroundAccessApplications. Классические Win32-программы этим параметром не управляются.");

        RegTweak("disable_hibernation", "Отключить гибернацию (Файл hiberfil.sys)", "Удаляет скрытый системный файл hiberfil.sys, мгновенно освобождая от 8 до 64 ГБ на диске C:.", "Диск",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", 0, 1,
            isFeatured: true,
            userWhy: "Если вы не пользуетесь режимом 'Гибернация', отключение мгновенно освобождает на системном диске гигабайты памяти, равные объему вашей оперативной памяти.",
            techWhy: "HibernateEnabled = 0 (эквивалент powercfg -h off). Удаляет файл сброса состояния ядра C:\\hiberfil.sys и выключает гибридный спящий режим Fast Startup.");

        RegTweak("disable_mmcss_audio_throttling", "Снять ограничение тактов аудиопотока", "Устраняет хрипы звука и рассинхрон при пиковых нагрузках на CPU.", "Производительность",
            RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Audio", "Background Only", "False", "True",
            userWhy: "Звук в Discord, играх и наушниках не будет заикаться или трещать, когда процессор нагружен на 100% тяжелой игрой или компиляцией.",
            techWhy: "Tasks\\Audio: Background Only = 'False', Scheduling Category = 'High'. Гарантирует повышенный приоритет потокам аудио-движка WASAPI в планировщике.");

        RegTweak("startup_delay_disable", "Убрать задержку запуска автозагрузки", "Отключает стандартную задержку перед запуском программ из автозагрузки после входа в Windows.", "Производительность",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0, 0,
            delKey: true,
            userWhy: "Программы автозагрузки запускаются сразу после входа в систему, без начальной задержки Explorer.",
            techWhy: "Explorer\\Serialize: StartupDelayInMSec = 0 (DWORD). Убирает стандартную задержку планировщика автозагрузки; при откате значение удаляется, чтобы вернуть поведение по умолчанию.",
            rebootReq: "После выхода из сеанса или перезапуска Проводника");

        MultiRegTweak("mouse_accel_disable", "Отключить ускорение мыши", "Отключает ускорение указателя и функцию «Повысить точность установки указателя».", "Производительность",
            new[]
            {
                new MultiRegistryValue(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "0", "1"),
                new MultiRegistryValue(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1", "0", "6"),
                new MultiRegistryValue(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2", "0", "10")
            },
            userWhy: "Указатель движется линейно в зависимости от перемещения мыши, без программного ускорения Windows. В играх с Raw Input параметр не влияет на прицеливание.",
            techWhy: "Control Panel\\Mouse: MouseSpeed = '0', MouseThreshold1 = '0', MouseThreshold2 = '0' (REG_SZ). Отключает Enhance Pointer Precision; при откате возвращаются значения 1/6/10.",
            rebootReq: "После выхода из сеанса или перезагрузки");

        RegTweak("wait_to_kill_app_timeout", "Ускорить закрытие приложений при выключении", "Сокращает ожидание ответа приложений перед завершением работы до 2 секунд.", "Производительность",
            RegistryHive.CurrentUser, @"Control Panel\Desktop", "WaitToKillAppTimeout", "2000", "5000",
            risk: RiskLevel.Advanced,
            userWhy: "Windows быстрее завершает приложения при выключении и перезагрузке, не ожидая стандартные 5 секунд. Несохранённые данные в зависших программах могут быть потеряны.",
            techWhy: "Control Panel\\Desktop: WaitToKillAppTimeout = '2000' (мс, вместо '5000'). Уменьшает тайм-аут завершения приложений; не меняет WaitToKillServiceTimeout для служб.",
            rebootReq: "Применяется при следующем выключении ПК");

        RegTweak("drag_full_windows_off", "Отключить отображение содержимого окон при перетаскивании", "При перемещении окна показывается только его рамка, без перерисовки содержимого.", "Производительность",
            RegistryHive.CurrentUser, @"Control Panel\Desktop", "DragFullWindows", "0", "1",
            userWhy: "Перетаскивание окон требует меньше ресурсов GPU и CPU, что заметнее на слабых ПК и в виртуальных машинах.",
            techWhy: "Control Panel\\Desktop: DragFullWindows = '0' (REG_SZ). Отключает полную перерисовку содержимого окна при перемещении; применяется после входа в сеанс.",
            rebootReq: "После выхода из сеанса");

        RegTweak("maintenance_disable", "Отключить автоматическое обслуживание Windows", "Запрещает запуск плановых задач обслуживания Windows (Maintenance).", "Производительность",
            RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance", "MaintenanceDisabled", 1, 0,
            risk: RiskLevel.Advanced,
            userWhy: "Windows перестаёт запускать автоматическое обслуживание в простое: плановую оптимизацию и обслуживающие задачи. Подходит не всем; отключайте осознанно.",
            techWhy: "Schedule\\Maintenance: MaintenanceDisabled = 1 (DWORD). Отключает выполнение задач автоматического обслуживания; при откате возвращается 0.",
            rebootReq: "Требуется перезагрузка ПК");

        MultiRegTweak("game_mode_on", "Включить игровой режим Windows", "Включает игровой режим Windows и разрешает автоматическое переключение для запущенных игр.", "Производительность",
            new[]
            {
                new MultiRegistryValue(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, 0),
                new MultiRegistryValue(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1, 0)
            },
            userWhy: "Игровой режим Windows помогает системе меньше отвлекаться на фоновые задачи во время игры и автоматически включается для запущенных игр. Влияние зависит от игры; параметр можно вернуть в любой момент.",
            techWhy: "HKCU\\Software\\Microsoft\\GameBar: AutoGameModeEnabled = 1, AllowAutoGameMode = 1 (DWORD). При откате возвращаются значения 0 (игровой режим и авто-переключение выключены).",
            rebootReq: "Применяется при следующем запуске игры");

        // 3. СЛУЖБЫ
        SrvTweak("service_diagtrack", "Отключить службу телеметрии (DiagTrack)", "Останавливает службу сбора и фоновой отправки телеметрии.", "DiagTrack", 2,
            isFeatured: false,
            userWhy: "Служба сбора данных телеметрии перестает нагружать процессор и накопитель в фоновом режиме.",
            techWhy: "Служба 'Connected User Experiences and Telemetry'. Занимается сбором трассировок ETW и агрегацией пользовательских событий.");

        SrvTweak("service_sysmain", "Отключить службу SysMain (Superfetch)", "Отключает лишнее кэширование, снижая нагрузку на SSD и RAM.", "SysMain", 2,
            isFeatured: true,
            userWhy: "Устраняет внезапные 100% всплески нагрузки на SSD-накопитель, продлевая ресурс его ячеек памяти.",
            techWhy: "Служба предвыборки Superfetch/SysMain. Создает непрерывные фоновые операции чтения/записи в C:\\Windows\\Prefetch.");

        SrvTweak("service_wsearch", "Отключить поиск Windows Search", "Останавливает непрерывную фоновую индексацию накопителей.", "WSearch", 2,
            userWhy: "Полностью прекращает скрытый нагрев диска и непрерывную перезапись поисковых баз данных Windows.",
            techWhy: "Служба индексатора SearchIndexer.exe. Освобождает файл базы данных Windows.edb, достигающий десятков гигабайт.");

        SrvTweak("service_wersvc", "Отключить регистрацию ошибок (WerSvc)", "Блокирует сбор дампов и отправку отчетов о сбоях в Microsoft.", "WerSvc", 3,
            userWhy: "При вылете программы система больше не висит по несколько минут, собирая тяжелые файлы отчетов на диск.",
            techWhy: "Служба Windows Error Reporting (WerSvc). Предотвращает сохранение минидампов и обращение к серверам Watson.");

        SrvTweak("service_spooler", "Отключить диспетчер печати (Spooler)", "Если у вас нет принтера, служба не нужна и только занимает память.", "Spooler", 2,
            userWhy: "Если к компьютеру не подключен принтер, служба печати абсолютно бесполезна и только потребляет оперативную память.",
            techWhy: "Диспетчер очереди печати spoolsv.exe. Закрывает локальные RPC-пайпы печати и устраняет уязвимости PrintNightmare.");

        SrvTweak("service_fax", "Отключить службу факса (Fax)", "Служба факсимильной связи полностью бесполезна на современных ПК.", "Fax", 3,
            userWhy: "Факсимильная связь на современных игровых и рабочих ПК не используется и является мертвым грузом в памяти.",
            techWhy: "Служба fxssvc.exe. Полностью деактивирует системную очередь TAPI/факсимильных заданий.");

        SrvTweak("service_dmwappush", "Отключить WAP-маршрутизацию телеметрии", "Блокирует фоновую службу доставки push-сообщений телеметрии.", "dmwappushservice", 3,
            userWhy: "Убирает скрытый канал фонового получения системных push-команд от диагностических сервисов.",
            techWhy: "dmwappushservice (Device Management Wireless Application Protocol). Используется Microsoft для удаленной конфигурации телеметрии.");

        SrvTweak("service_touch_keyboard", "Отключить службу сенсорной клавиатуры", "Служба ввода TabletInputService не нужна для обычных ПК и мышей.", "TabletInputService", 3,
            userWhy: "Если у вас стандартный монитор без сенсорного экрана, сенсорная экранная клавиатура и рукописный ввод не нужны.",
            techWhy: "TabletInputService (Touch Keyboard and Handwriting Panel Service). Освобождает фоновый поток TabTip.exe.");

        SrvTweak("service_sensor", "Отключить службу системных датчиков", "Датчики освещения и поворота экрана (SensrSvc) не требуются десктопам.", "SensrSvc", 3,
            userWhy: "Стационарным компьютерам не требуются датчики автоповорота экрана и датчики освещенности.",
            techWhy: "SensrSvc (Sensor Service). Управляет подсистемой датчиков ориентации и люксметров в Windows Sensor API.");

        SrvTweak("service_retaildemo", "Отключить службу демонстрации RetailDemo", "Фоновый компонент демонстрации Windows в торговых сетях.", "RetailDemo", 3,
            userWhy: "Магазинный демонстрационный режим не нужен для домашнего или офисного ПК.",
            techWhy: "RetailDemo (Retail Demo Service). Фоновый агент витринных стендов розничных магазинов.");

        SrvTweak("service_alljoyn", "Отключить маршрутизатор AllJoyn Router", "Служба маршрутизации умных IoT устройств AllJoyn.", "AJRouter", 3,
            userWhy: "Если вы не управляете умным домом с этого компьютера через протокол AllJoyn, служба висит вхолостую.",
            techWhy: "AJRouter (AllJoyn Router Service). Занимается D-Bus маршрутизацией открытого протокола умного дома AllSeen Alliance.");

        SrvTweak("service_mapsbroker", "Отключить диспетчер карт (MapsBroker)", "Отключает фоновую синхронизацию системных карт MapsBroker.", "MapsBroker", 2,
            userWhy: "Встроенные офлайн-карты Windows перестанут выходить в интернет и обновлять кэш дорог в фоне.",
            techWhy: "MapsBroker (Downloaded Maps Manager). Управляет загруженными тайлами векторных карт картографического движка Bing Maps.");

        SrvTweak("service_xblauth", "Отключить диспетчер авторизации Xbox Live", "Останавливает сервис авторизации игр Xbox (если играете только в Steam/Epic).", "XblAuthManager", 3,
            risk: RiskLevel.Advanced,
            userWhy: "Полезно, если вы играете только в Steam, Epic Games или Riot. Внимание: отключит вход в игры из Microsoft Store и Xbox Game Pass.",
            techWhy: "XblAuthManager (Xbox Live Auth Manager). Обеспечивает тихую аутентификацию токенов XSTS в сетевом стеке Xbox Live.");

        SrvTweak("service_biometrics", "Отключить биометрию (Windows Hello)", "Служба сканирования отпечатков пальцев и распознавания лиц.", "WbioSrvc", 3,
            risk: RiskLevel.Advanced,
            userWhy: "Если вы входите в систему по обычному паролю или PIN-коду без сканера отпечатка пальца и камеры распознавания лица.",
            techWhy: "WbioSrvc (Windows Biometric Service). Управляет биометрическими адаптерами WBF (Windows Biometric Framework).");

        SrvTweak("service_wisvc", "Отключить службу Windows Insider", "Останавливает службу Windows Insider, если вы не участвуете в программе предварительной оценки.", "wisvc", 3,
            userWhy: "Служба проверки участия в программе Windows Insider не нужна, если вы не получаете предварительные сборки Windows.",
            techWhy: "Служба Win32: wisvc (Windows Insider Service). Режим запуска переводится в Disabled (Start=4, по умолчанию Manual/3).");

        SrvTweak("service_xblgamesave", "Отключить сохранение игр Xbox (XblGameSave)", "Отключает службу облачных сохранений Xbox. Нужна для Xbox App и Game Pass.", "XblGameSave", 3,
            risk: RiskLevel.Advanced,
            userWhy: "Если вы не играете через Xbox App и Microsoft Store, служба облачных сохранений Xbox не используется.",
            techWhy: "Служба Win32: XblGameSave (Xbox Live Game Save). Переводится в Disabled (Start=4, по умолчанию Manual/3).");

        SrvTweak("service_xboxgipsvc", "Отключить службу аксессуаров Xbox (XboxGipSvc)", "Отключает поддержку аксессуаров Xbox через USB и Bluetooth. Нужна для геймпадов Xbox.", "XboxGipSvc", 3,
            risk: RiskLevel.Advanced,
            userWhy: "Служба нужна только при использовании геймпадов и аксессуаров Xbox; без них её можно отключить.",
            techWhy: "Служба Win32: XboxGipSvc (Xbox Accessory Management Service). Переводится в Disabled (Start=4, по умолчанию Manual/3).");

        SrvTweak("service_xboxnetapisvc", "Отключить сетевую службу Xbox (XboxNetApiSvc)", "Отключает сетевые функции Xbox Live. Может нарушить работу Xbox App, Game Pass и игр с Xbox Live.", "XboxNetApiSvc", 3,
            risk: RiskLevel.Advanced,
            userWhy: "Если вы не используете Xbox App, Game Pass и сетевые функции Xbox Live, служба не требуется.",
            techWhy: "Служба Win32: XboxNetApiSvc (Xbox Live Networking Service). Переводится в Disabled (Start=4, по умолчанию Manual/3).");

        SrvTweak("service_wmpnetworksvc", "Отключить сетевой обмен Media Player", "Отключает DLNA-сервер Windows Media Player, если вы не раздаёте медиа на ТВ и консоли.", "WMPNetworkSvc", 3,
            risk: RiskLevel.Advanced,
            userWhy: "Служба сетевого обмена Media Player нужна только для DLNA-раздачи музыки и видео на телевизоры, приставки и консоли.",
            techWhy: "Служба Win32: WMPNetworkSvc (Windows Media Player Network Sharing Service). Переводится в Disabled (Start=4, по умолчанию Manual/3).");

        RegTweak("defender_disable", "Отключить Windows Defender", "Блокирует встроенный защитник. ВНИМАНИЕ: Требует ручного отключения 'Защиты от подделки' в настройках безопасности!", "Экспериментальное",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", 1, 0,
            risk: RiskLevel.Experimental,
            userWhy: "Полностью отключает фоновые проверки Windows Defender. Освобождает ОЗУ и процессор, но требует осторожности в интернете.",
            techWhy: "DisableAntiSpyware = 1, DisableRealtimeMonitoring = 1. Блокирует загрузку драйвера фильтрации файлов WdFilter.sys.");

        SrvTweak("service_wuauserv", "Остановить Центр Обновлений Windows", "Блокирует службу апдейтов (wuauserv). Вы перестанете получать системные патчи безопасности.", "wuauserv", 3,
            risk: RiskLevel.Experimental,
            userWhy: "Windows гарантированно перестанет скачивать обновления и перезагружать ПК во время вашей работы или каток.",
            techWhy: "wuauserv (Windows Update). Останавливает обработку очередей агента обновления WUAU (Windows Update Automatic Updates).",
            category: "Экспериментальное");

        SrvTweak("service_waasmedic", "Остановить службу WaaSMedicSvc", "Блокирует встроенного агента автоматического восстановления Windows Update.", "WaaSMedicSvc", 3,
            risk: RiskLevel.Experimental,
            userWhy: "Не дает операционной системе самостоятельно снова включить службу обновлений Windows в обход ваших настроек.",
            techWhy: "WaaSMedicSvc (Windows Remediation Service). Встроенный компонент самовосстановления поврежденных файлов и служб апдейтов.",
            category: "Экспериментальное");

        RegTweak("disable_delivery_optimization_service", "Полностью отключить службу Delivery Optimization", "Запрещает использование интернет-канала для скрытой раздачи обновлений.", "Службы",
            RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\DoSvc", "Start", 4, 2,
            userWhy: "Служба DoSvc больше не сможет нагружать процессор и забивать интернет-канал незаметной фоновой P2P-раздачей системных файлов другим компьютерам.",
            techWhy: "Служба Win32: DoSvc (Delivery Optimization). Полный перевод в Disabled (Start=4). Исключает захват порта 7680 TCP.");

        // 4. ИНТЕРФЕЙС И ПРОВОДНИК (НЕ ВЛИЯЮТ НА ЗДОРОВЬЕ СИСТЕМЫ)
        RegTweak("classic_context_menu", "Классическое меню (Windows 10)", "Возвращает классическое меню без кнопки «Показать дополнительные параметры».", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "", "", "",
            delKey: true,
            isFeatured: true,
            userWhy: "Возвращает быстрое и удобное меню Windows 10 по правому клику. Больше не нужно каждый раз нажимать Shift+F10 или 'Показать дополнительные параметры'.",
            techWhy: "Переопределяет COM-объект CLSID {86ca1aa0-34aa-4e8b-a509-50c905bae2a2} пустым InprocServer32, отключая XAML Context Menu в Проводнике.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("show_file_extensions", "Показывать расширения файлов", "Отображает реальные расширения файлов (.exe, .zip, .txt).", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 0, 1,
            isFeatured: true,
            userWhy: "Защищает от вирусов: вы всегда будете видеть настоящее расширение файла (например, document.pdf.exe) и никогда не ошибетесь.",
            techWhy: "Explorer\\Advanced: HideFileExt = 0. Заставляет оболочку Shell32 отображать расширения имен зарегистрированных типов файлов.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("this_pc_default", "Открывать «Этот компьютер» в Проводнике", "Вместо стартового экрана «Главная» или «Быстрый доступ».", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo", 1, 2,
            userWhy: "При открытии Проводника (Win+E) сразу открывается список ваших дисков (C:, D:), а не список последних открытых файлов.",
            techWhy: "LaunchTo = 1 (вместо 2 - Quick Access / Home). Задает начальный PIDL для корневого окна explorer.exe.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("taskbar_seconds", "Отображать секунды в часах Windows 11", "Выводит точное системное время с секундами в трее.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSecondsInSystemClock", 1, 0,
            userWhy: "В часах в правом нижнем углу экрана отображаются точные секунды — удобно для фиксации времени и синхронизации.",
            techWhy: "ShowSecondsInSystemClock = 1. Включает секундный таймер обновления в XAML-контроле часов панели задач Windows 11.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("taskbar_widgets", "Скрыть виджеты с панели задач", "Убирает кнопку погоды и новостей «Виджеты» в левом углу панели задач.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 0, 1,
            userWhy: "Убирает назойливую панель новостей и погоды, освобождая место на панели задач и выгружая фоновый процесс Widgets.exe.",
            techWhy: "TaskbarDa = 0. Отключает отображение и фоновую инициализацию Windows Widget Board.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("taskbar_chat", "Скрыть значок «Чат» (Microsoft Teams)", "Убирает ненужную системную кнопку чата с панели задач.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarMn", 0, 1,
            userWhy: "Убирает встроенную иконку чата Teams из панели задач Windows 11.",
            techWhy: "TaskbarMn = 0. Отключает интеграцию персональной версии Microsoft Teams в панели задач.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("explorer_compact_mode", "Компактный режим папок в Проводнике", "Уменьшает отступы между строками файлов для отображения большего списка.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "UseCompactMode", 1, 0,
            userWhy: "Делает списки файлов компактными, как в Windows 10: на одном экране помещается в полтора раза больше строк без пустых отступов.",
            techWhy: "UseCompactMode = 1. Уменьшает отступы в элементах управления WinUI ItemsView в современном Проводнике.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("show_hidden_files", "Показывать скрытые файлы и папки", "Делает видимыми скрытые системные папки (AppData, ProgramData).", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden", 1, 2,
            userWhy: "Позволяет быстро находить скрытые системные папки, сохранения игр в AppData и конфигурационные файлы программ.",
            techWhy: "Advanced: Hidden = 1. Предписывает оболочке Shell отображать объекты с атрибутом FILE_ATTRIBUTE_HIDDEN.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("sticky_keys_disable", "Отключить залипание клавиш (Shift 5 раз)", "Предотвращает сворачивание игр при частом нажатии клавиши Shift.", "Интерфейс",
            RegistryHive.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510",
            userWhy: "В сетевых играх и шутерах частое нажатие на клавишу Shift больше не свернет игру с назойливым пищащим окном.",
            techWhy: "StickyKeys: Flags = '506'. Снимает бит SKF_HOTKEYACTIVE (0x04) в подсистеме специальных возможностей user32.dll.");

        RegTweak("explorer_full_path_title", "Показывать полный путь в заголовке Проводника", "Отображает путь открытой папки в строке заголовка окна.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\CabinetState", "FullPath", 1, 0,
            userWhy: "Удобно, когда открыто несколько каталогов с одинаковыми именами. Может потребовать перезапуска Проводника.",
            techWhy: "CabinetState: FullPath = 1. Включает отображение полного пути в заголовке окон Explorer.", rebootReq: "Перезапуск Проводника");

        RegTweak("explorer_expand_nav_folder", "Раскрывать текущую папку в дереве Проводника", "Автоматически раскрывает выбранный каталог в навигационной панели.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "NavPaneExpandToCurrentFolder", 1, 0,
            userWhy: "Помогает видеть положение текущего каталога в дереве дисков и папок.",
            techWhy: @"Explorer\Advanced: NavPaneExpandToCurrentFolder = 1. Включает раскрытие текущего пути в навигационной области.", rebootReq: "Перезапуск Проводника");

        RegTweak("search_highlights_disable", "Отключить динамические выделения поиска", "Убирает графические подсказки и тематический контент из поиска Windows.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0, 1,
            userWhy: "Поиск файлов и приложений остаётся доступен, но динамические выделения отключаются.",
            techWhy: "SearchSettings: IsDynamicSearchBoxEnabled = 0. Отключает динамические highlights поиска для текущего пользователя.");

        RegTweak("filter_keys_disable", "Отключить фильтрацию ввода клавиш", "Устраняет задержки отклика клавиатуры при длительном удержании.", "Интерфейс",
            RegistryHive.CurrentUser, @"Control Panel\Accessibility\Keyboard Response", "Flags", "122", "126",
            userWhy: "Исключает случайную задержку реакции клавиатуры при многократных и быстрых нажатиях в играх.",
            techWhy: "Keyboard Response: Flags = '122'. Деактивирует флаг FKF_HOTKEYACTIVE для предотвращения активации фильтрации ввода.");

        RegTweak("snap_assist_flyout", "Отключить всплывающие подсказки Snap Assist", "Убирает всплывающие подсказки компоновки окон при наведении на крестик.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "SnapAssist", 0, 1,
            userWhy: "При наведении мыши на кнопку развертывания окна больше не выскакивает назойливая панель макетов экранов.",
            techWhy: "SnapAssist = 0. Отключает появление оверлея Win32 Flyout подсказок компоновщика Snap Layouts в Проводнике.");

        RegTweak("autoplay_disable", "Отключить автовоспроизведение", "Запрещает Windows автоматически открывать окно автовоспроизведения и запускать обработчик подключённого носителя.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay", 1, 0,
            delKey: true,
            userWhy: "При подключении флешки, внешнего диска или телефона не появляется окно автовоспроизведения и не запускается обработчик содержимого.",
            techWhy: "Explorer\\AutoplayHandlers: DisableAutoplay = 1 (DWORD). Отключает автовоспроизведение для съёмных носителей и MTP-устройств в оболочке Explorer.");

        RegTweak("taskbar_align_left", "Выровнять панель задач по левому краю (Windows 11)", "Переносит кнопки панели задач из центра к левому краю экрана. Только Windows 11.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl", 0, 1,
            userWhy: "Панель задач располагается привычным образом слева, как в Windows 10. На Windows 10 параметр не используется.",
            techWhy: "Explorer\\Advanced: TaskbarAl = 0 (DWORD). Переключает выравнивание панели задач Windows 11 с центрального (1) на левое (0).",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("taskview_button_off", "Скрыть кнопку «Представление задач»", "Убирает кнопку представления задач с панели задач. Сочетание Win+Tab продолжает работать.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowTaskViewButton", 0, 1,
            userWhy: "Освобождает место на панели задач, если вы не пользуетесь кнопкой представления задач.",
            techWhy: "Explorer\\Advanced: ShowTaskViewButton = 0 (DWORD). Скрывает кнопку Task View на панели задач; окно задач остаётся доступно по Win+Tab.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("aero_shake_disable", "Отключить Aero Shake", "Запрещает сворачивать все остальные окна встряхиванием активного окна.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "DisallowShaking", 1, 0,
            userWhy: "Случайное движение мышью больше не сворачивает остальные открытые окна.",
            techWhy: "Explorer\\Advanced: DisallowShaking = 1 (DWORD). Отключает жест Aero Shake в оболочке Проводника; при откате возвращается 0.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("navpane_all_folders", "Показывать все папки в панели навигации Проводника", "Показывает в левой панели Проводника все папки, а не только избранные.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "NavPaneShowAllFolders", 1, 0,
            userWhy: "В дереве папок Проводника отображаются все каталоги, что удобно при частой работе с файлами.",
            techWhy: "Explorer\\Advanced: NavPaneShowAllFolders = 1 (DWORD). Включает отображение всех папок в навигационной панели; при откате возвращается 0.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("quick_access_cloud_off", "Скрыть облачные файлы в «Быстром доступе»", "Убирает облачные файлы OneDrive из блока «Быстрый доступ» Проводника Windows 11.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowCloudFilesInQuickAccess", 0, 1,
            userWhy: "В верхнем блоке Проводника перестают отображаться облачные файлы OneDrive. На Windows 10 параметр не используется.",
            techWhy: "Explorer\\Advanced: ShowCloudFilesInQuickAccess = 0 (DWORD). Скрывает облачное содержимое в «Быстром доступе» Windows 11; при откате возвращается 1.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("start_iris_recommendations_off", "Убрать рекомендации в меню «Пуск»", "Скрывает блок рекомендованных файлов и приложений в меню «Пуск» Windows 11.", "Интерфейс",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations", 0, 1,
            userWhy: "В меню «Пуск» перестают показываться персональные рекомендации и предложенные элементы.",
            techWhy: "Explorer\\Advanced: Start_IrisRecommendations = 0 (DWORD). Отключает блок рекомендаций меню «Пуск» в Windows 11 22H2+; при откате возвращается 1.",
            rebootReq: "Требуется перезапуск Проводника");

        RegTweak("ink_workspace_disable", "Отключить Windows Ink Workspace", "Убирает рабочую область Windows Ink, если вы не пользуетесь пером или графическим планшетом.", "Интерфейс",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\WindowsInkWorkspace", "AllowWindowsInkWorkspace", 0, 0,
            delKey: true,
            userWhy: "Если у вас нет пера или графического планшета, рабочая область Windows Ink не нужна.",
            techWhy: "WindowsInkWorkspace: AllowWindowsInkWorkspace = 0 (Disabled). Политика отключает Windows Ink Workspace; при откате значение удаляется.",
            rebootReq: "После выхода из сеанса или перезагрузки");

        RegTweak("window_snap_disable", "Отключить прилипание окон Aero Snap", "Запрещает автоматическое прилипание окон к краям и половинам экрана.", "Интерфейс",
            RegistryHive.CurrentUser, @"Control Panel\Desktop", "WindowArrangementActive", "0", "1",
            risk: RiskLevel.Advanced,
            userWhy: "Окна перестают автоматически занимать половину экрана при перетаскивании к краю. На Windows 11 поведение зависит от сборки и может не отключить новые Snap Layouts.",
            techWhy: "Control Panel\\Desktop: WindowArrangementActive = '0' (REG_SZ). Отключает классическое прилипание окон Aero Snap; при откате возвращается '1'.",
            rebootReq: "После выхода из сеанса");

        RegTweak("screen_saver_disable", "Отключить заставку", "Запрещает запуск экранной заставки в Windows.", "Интерфейс",
            RegistryHive.CurrentUser, @"Control Panel\Desktop", "ScreenSaveActive", "0", "1",
            userWhy: "Заставка не запускается и не прерывает работу за компьютером.",
            techWhy: "Control Panel\\Desktop: ScreenSaveActive = '0' (REG_SZ). Отключает запуск заставки; при откате возвращается '1'.",
            rebootReq: "После выхода из сеанса");

        RegTweak("lock_screen_disable", "Отключить экран блокировки", "Убирает экран блокировки Windows. Подходит в основном для киосков и сценариев автозапуска.", "Интерфейс",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Personalization", "NoLockScreen", 1, 0,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "После блокировки или выхода из сеанса экран блокировки не показывается. Для обычного домашнего ПК это чаще не нужно.",
            techWhy: "Personalization: NoLockScreen = 1 (DWORD). Политика отключает экран блокировки; при откате значение удаляется.",
            rebootReq: "После выхода из сеанса или перезагрузки");

        // 5. ОБНОВЛЕНИЯ WINDOWS
        RegTweak("disable_driver_updates", "Запретить замену драйверов через WU", "Предотвращает автоматическую замену ваших драйверов GPU более старыми версиями от Microsoft.", "Обновления",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1, 0, delKey: true,
            isFeatured: true,
            userWhy: "Windows Update больше никогда не заменит ваш свежий драйвер видеокарты (NVIDIA/AMD) старой урезанной версией из каталога Microsoft.",
            techWhy: "WindowsUpdate: ExcludeWUDriversInQualityUpdate = 1. Исключает класс драйверов из поиска обновлений качества Windows Update Client.",
            homeUnsupported: true);

        RegTweak("delivery_opt_p2p", "Запретить P2P раздачу обновлений (Delivery)", "Windows больше не будет отдавать скачанные обновления другим ПК через интернет.", "Обновления",
            RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization", "SystemSettingsDownloadMode", 0, 1,
            userWhy: "Экономит ваш интернет-трафик и пинг: ваш компьютер не будет использоваться как торрент-раздатчик системных обновлений для чужих ПК.",
            techWhy: "DeliveryOptimization: DODownloadMode = 0. Переводит службу доставки обновлений DoSvc в режим 'Только HTTP без P2P-пиринга'.");

        RegTweak("no_auto_reboot_users", "Запретить перезагрузку ПК при работе пользователя", "Блокирует принудительный рестарт после апдейтов, пока в системе есть активный пользователь.", "Обновления",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers", 1, 0, delKey: true,
            userWhy: "Компьютер никогда внезапно не перезагрузится посреди вашей важной работы или игры из-за скачанного обновления.",
            techWhy: "WindowsUpdate\\AU: NoAutoRebootWithLoggedOnUsers = 1. Блокирует таймер принудительной перезагрузки сессии Winlogon.",
            homeUnsupported: true);

        RegTweak("disable_speech_model_updates", "Отключить автообновление голосовых моделей", "Запрещает загрузку языковых пакетов распознавания речи в фоновом режиме.", "Обновления",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Speech", "AllowSpeechModelUpdate", 0, 1, delKey: true,
            userWhy: "Предотвращает внезапное скачивание многогигабайтных языковых баз распознавания речи в фоновом режиме.",
            techWhy: "Policies\\Microsoft\\Speech: AllowSpeechModelUpdate = 0. Запрещает системному планировщику фоновую синхронизацию SpeechModelUpdateTask.");

        RegTweak("disable_auto_update_download", "Только уведомлять о наличии обновлений", "Запрещает автоматическую загрузку тяжелых апдейтов без вашего согласия.", "Обновления",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "AUOptions", 2, 0, delKey: true,
            userWhy: "Windows Update найдет обновление, но не начнет скачивать его втихаря, забивая ваш интернет-канал. Вы сами решаете, когда нажать 'Скачать'.",
            techWhy: "AUOptions = 2 (Notify for download and notify for install). Переводит режим работы агента автоматических обновлений в ручной режим оповещения.",
            homeUnsupported: true);

        const string windowsUpdateKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        string displayVersion = "24H2";
        string productVersion = "Windows 11";
        try
        {
            using var currentVersionKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var displayValue = currentVersionKey?.GetValue("DisplayVersion")?.ToString();
            if (!string.IsNullOrWhiteSpace(displayValue)) displayVersion = displayValue.Trim();
            if (displayVersion.Length > 4) displayVersion = displayVersion[..4];
            if (int.TryParse(currentVersionKey?.GetValue("CurrentBuild")?.ToString(), out var currentBuild) && currentBuild < 22000)
                productVersion = "Windows 10";
        }
        catch { }

        RegTweak("wu_allow_optional_content", "Отключить необязательные обновления и ранние CFR", "Запрещает Windows Update получать необязательные обновления и ранние функции (gradual feature rollouts).", "Обновления",
            RegistryHive.LocalMachine, windowsUpdateKey, "SetAllowOptionalContent", 0, 1,
            delKey: true,
            risk: RiskLevel.Safe,
            userWhy: "Windows перестанет автоматически забирать необязательные обновления и ранние функции. Обычные обновления безопасности продолжат приходить.",
            techWhy: "WindowsUpdate: SetAllowOptionalContent = 0 (DWORD, политика AllowOptionalContent в состоянии Disabled). Отключает необязательный контент; при откате значение удаляется. Windows 10 21H2+/Windows 11 22H2+, редакции Pro+.",
            rebootReq: "После обновления политики (до 24 часов) или перезагрузки",
            homeUnsupported: true);

        MultiRegTweak("wu_defer_quality_updates", "Отложить обновления качества на 30 дней", "Задерживает установку обновлений качества и исправлений безопасности на 30 дней после выпуска.", "Обновления",
            new[]
            {
                new MultiRegistryValue(RegistryHive.LocalMachine, windowsUpdateKey, "DeferQualityUpdates", 1, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, windowsUpdateKey, "DeferQualityUpdatesPeriodInDays", 30, 0, deleteValueOnRollback: true)
            },
            risk: RiskLevel.Advanced,
            userWhy: "Обновления качества, включая исправления безопасности, будут устанавливаться с задержкой до 30 дней. Это даёт время проверить обновление, но задерживает патчи безопасности.",
            techWhy: "WindowsUpdate: DeferQualityUpdates = 1, DeferQualityUpdatesPeriodInDays = 30 (DWORD, допустимо 0–30). Политика DeferQualityUpdates; при откате значения удаляются. Редакции Pro+/Enterprise/Education.",
            rebootReq: "После обновления политики (до 24 часов) или перезагрузки",
            homeUnsupported: true);

        RegisterPauseUpdatesTweak();

        MultiRegTweak("wu_pin_feature_version", "Закрепить текущую версию Windows", "Не даёт Windows Update переходить на более новую версию функций; качественные обновления безопасности продолжают устанавливаться.", "Обновления",
            new[]
            {
                new MultiRegistryValue(RegistryHive.LocalMachine, windowsUpdateKey, "TargetReleaseVersion", 1, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, windowsUpdateKey, "ProductVersion", productVersion, productVersion, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, windowsUpdateKey, "TargetReleaseVersionInfo", displayVersion, displayVersion, deleteValueOnRollback: true)
            },
            risk: RiskLevel.Advanced,
            userWhy: $"Фиксирует ветку Windows {displayVersion} и отключает автоматический переход на следующую версию функций. После окончания срока поддержки версии обновления безопасности перестанут устанавливаться.",
            techWhy: $"WindowsUpdate: TargetReleaseVersion = 1, ProductVersion = '{productVersion}', TargetReleaseVersionInfo = '{displayVersion}'. Политика TargetReleaseVersion; при откате значения удаляются. Редакции Pro+/Enterprise/Education.",
            rebootReq: "После обновления политики (до 24 часов) или перезагрузки",
            homeUnsupported: true);

        RegTweak("wu_allow_mu_updates", "Запретить обновления других продуктов Microsoft через WU", "Windows Update перестанет обновлять другие продукты Microsoft (Office и другие).", "Обновления",
            RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "AllowMUUpdateService", 0, 1,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "Windows Update перестанет получать обновления для продуктов Microsoft, кроме Windows. Уже подключённую службу Microsoft Update может потребоваться удалить вручную.",
            techWhy: "WindowsUpdate\\AU: AllowMUUpdateService = 0 (DWORD). Отключает обновления других продуктов Microsoft через Windows Update; при откате значение удаляется. Возврат может не удалить уже подключённую службу Microsoft Update.",
            rebootReq: "После обновления политики (до 24 часов) или перезагрузки",
            homeUnsupported: true);

        MultiRegTweak("wu_notifications_disable", "Отключить уведомления Windows Update", "Убирает уведомления Windows Update, включая предупреждения о перезагрузке. На скачивание и установку обновлений не влияет.", "Обновления",
            new[]
            {
                new MultiRegistryValue(RegistryHive.LocalMachine, windowsUpdateKey, "SetUpdateNotificationLevel", 1, 0, deleteValueOnRollback: true),
                new MultiRegistryValue(RegistryHive.LocalMachine, windowsUpdateKey, "UpdateNotificationLevel", 2, 0, deleteValueOnRollback: true)
            },
            risk: RiskLevel.Advanced,
            userWhy: "Windows перестанет показывать уведомления об обновлениях и предупреждения о перезагрузке; скачивание и установка продолжат работать по политикам Windows.",
            techWhy: "WindowsUpdate: SetUpdateNotificationLevel = 1, UpdateNotificationLevel = 2 (DWORD; 2 — отключить все уведомления, включая предупреждения о перезагрузке). При откате значения удаляются. Редакции Pro+/Enterprise/Education.",
            rebootReq: "После обновления политики (до 24 часов) или перезагрузки",
            homeUnsupported: true);

        RegTweak("wu_hide_wu_access", "Скрыть ручной доступ к Windows Update", "Убирает кнопку «Проверить обновления» в параметрах Windows. Фоновые обновления продолжают работать.", "Обновления",
            RegistryHive.LocalMachine, windowsUpdateKey, "SetDisableUXWUAccess", 1, 0,
            delKey: true,
            risk: RiskLevel.Advanced,
            userWhy: "В параметрах Windows пропадёт ручная проверка обновлений; фоновые механизмы Windows Update продолжат работать.",
            techWhy: "WindowsUpdate: SetDisableUXWUAccess = 1 (DWORD, политика DisableUXWUAccess). Скрывает доступ к Windows Update в интерфейсе; при откате значение удаляется. Редакции Pro+/Enterprise/Education.",
            rebootReq: "После обновления политики (до 24 часов) или перезагрузки",
            homeUnsupported: true);

        RegisterExperimentalTweaks();

        var orderedTweaks = _allTweaks
            .GroupBy(t => t.Category)
            .SelectMany(group => group.OrderBy(t => t.Risk switch
            {
                RiskLevel.Safe => 0,
                RiskLevel.Advanced => 1,
                RiskLevel.Experimental => 2,
                _ => 3
            }))
            .ToList();
        _allTweaks.Clear();
        foreach (var tweak in orderedTweaks) _allTweaks.Add(tweak);
        FilteredTweaks?.Refresh();
    }
}
