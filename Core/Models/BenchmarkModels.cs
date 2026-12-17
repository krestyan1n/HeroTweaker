namespace HeroTweaker.Core.Models;

public sealed class FrameTimeBenchmarkResult
{
    public string SourceFileName { get; init; } = string.Empty;
    public int SampleCount { get; init; }
    public double AverageFps { get; init; }
    public double OnePercentLowFps { get; init; }
    public double PointOnePercentLowFps { get; init; }
    public double AverageFrameTimeMs { get; init; }
    public double MedianFps { get; init; }
    public double P95FrameTimeMs { get; init; }
    public double P99FrameTimeMs { get; init; }
    public double P999FrameTimeMs { get; init; }
    public double FrameTimeStdDevMs { get; init; }
    public int StutterFrameCount { get; init; }
    public double StutterPercent { get; init; }
    public DateTime CapturedAtLocal { get; init; } = DateTime.Now;
    public string? ExecutableName { get; init; }
    public int? ProcessId { get; init; }
    public string? TelemetryFilePath { get; init; }
    public int DurationSeconds { get; init; }
    public int RunsCount { get; init; } = 1;
    public double? RunSpreadPercent { get; init; }
    public double? MinRunFps { get; init; }
    public double? MaxRunFps { get; init; }
    public string? GpuAdapterName { get; init; }
    public string? ScreenResolution { get; init; }
    public int? RefreshRateHz { get; init; }
    public string? WindowsVersion { get; init; }
    public string? PrimaryDiagnosis { get; init; }
    public string? DiagnosisCategory { get; init; }
    public IReadOnlyList<string>? AnalysisFindings { get; init; }
    public string? DiagnosisExplanation { get; init; }
    public string? DiagnosisConfidence { get; init; }
    public IReadOnlyList<BenchmarkRecommendation>? Recommendations { get; init; }
    public IReadOnlyList<string>? TelemetryFilePaths { get; init; }
    public double? AverageHeroCpuPercent { get; init; }
    public double? PeakHeroCpuPercent { get; init; }
    public double? AverageHeroRamMb { get; init; }
    public double? PeakHeroRamMb { get; init; }
    public double? AverageHeroThreads { get; init; }
    public int? PeakHeroThreads { get; init; }
    public double? AverageGameCpuPercent { get; init; }
    public double? AverageGameWorkingSetMb { get; init; }
    public double? AverageGamePrivateMemoryMb { get; init; }
    public double? AverageSystemCpuPercent { get; init; }
    public double? AverageSystemMemoryPercent { get; init; }
    public double? AverageSystemUsedMemoryGb { get; init; }
    public double? AverageGameGpuBusyMs { get; init; }
    public double? AverageGameGpuEnginePercent { get; init; }
    public double? AverageSystemGpuBusyPercent { get; init; }
    public double? AverageGameDedicatedGpuMemoryMb { get; init; }
    public double? AverageGameSharedGpuMemoryMb { get; init; }
    public double? AverageGpuTemperatureC { get; init; }
    public double? AverageGpuHotspotTemperatureC { get; init; }
    public double? AverageGpuMemoryTemperatureC { get; init; }
    public double? AverageGpuPowerWatts { get; init; }
    public double? AverageGpuClockMhz { get; init; }
    public double? AverageGpuFanPercent { get; init; }
    public double? AverageGpuLoadPercent { get; init; }
    public int TelemetrySampleCount { get; init; }
    public IReadOnlyList<string> DiagnosticFindings => BuildDiagnosticFindings();
    public string AverageFpsText => $"{AverageFps:F1} FPS";
    public string OnePercentLowText => $"{OnePercentLowFps:F1} FPS";
    public string PointOnePercentLowText => $"{PointOnePercentLowFps:F1} FPS";
    public string AverageFrameTimeText => $"{AverageFrameTimeMs:F2} мс";
    public string P99FrameTimeText => $"{P99FrameTimeMs:F2} мс";

    public string RunSummaryText => RunsCount > 1
        ? $"{RunsCount} прогона · разброс {RunSpreadPercent ?? 0:F1}%"
        : "1 прогон";

    public string ConditionsSummary
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(GpuAdapterName)) parts.Add(GpuAdapterName);
            if (!string.IsNullOrWhiteSpace(ScreenResolution))
                parts.Add(RefreshRateHz.HasValue ? $"{ScreenResolution} @ {RefreshRateHz.Value} Гц" : ScreenResolution);
            else if (RefreshRateHz.HasValue)
                parts.Add($"{RefreshRateHz.Value} Гц");
            if (!string.IsNullOrWhiteSpace(WindowsVersion)) parts.Add(WindowsVersion);
            if (DurationSeconds > 0) parts.Add($"{DurationSeconds} с");
            return string.Join(" · ", parts);
        }
    }

    private IReadOnlyList<string> BuildDiagnosticFindings()
    {
        var findings = new List<string>();
        if (AnalysisFindings != null && AnalysisFindings.Count > 0)
            findings.AddRange(AnalysisFindings);
        if (AverageSystemMemoryPercent >= 90)
            findings.Add("Высокая занятость ОЗУ системы во время замера — возможное давление памяти. Проверьте фоновые процессы и файл подкачки.");
        if (AverageSystemCpuPercent >= 90)
            findings.Add("Общая загрузка CPU большую часть замера была высокой. Это может ограничивать стабильность кадров, но средняя загрузка не показывает занятость отдельного ядра.");
        if ((AverageGameGpuEnginePercent ?? AverageSystemGpuBusyPercent) >= 95)
            findings.Add("Счётчик GPU был близок к полной загрузке — вероятно ограничение со стороны графического процессора в этой сцене.");
        if (AverageGpuTemperatureC >= 88 || AverageGpuHotspotTemperatureC >= 102)
            findings.Add("Датчики GPU показали высокую температуру. Сверьте пределы именно вашей модели карты и проверьте охлаждение.");
        if (AverageFps > 0 && OnePercentLowFps > 0 && OnePercentLowFps < AverageFps * 0.55)
            findings.Add("1% low заметно ниже среднего FPS: в захвате есть длинные кадры. Причину следует сверить с графиками телеметрии и повторить замер на той же сцене.");
        if (StutterPercent >= 1.0)
            findings.Add($"Доля кадров медленнее 2× медианы составила {StutterPercent:F1}% ({StutterFrameCount} шт.). Проверьте, не попали ли в захват загрузка, меню или переключение окна.");
        if (RunSpreadPercent.HasValue && RunSpreadPercent.Value >= 5.0)
            findings.Add($"Разброс среднего FPS между прогонами {RunSpreadPercent.Value:F1}% — сцена или фоновые условия недостаточно стабильны. Повторите замер на одной и той же сцене.");
        if (findings.Count == 0 && SampleCount > 0 && TelemetrySampleCount == 0)
            findings.Add("Получены только данные кадров PresentMon; системной телеметрии для поиска причины в этом захвате нет.");
        else if (findings.Count == 0 && SampleCount > 0)
            findings.Add("По доступным средним счётчикам выраженная системная перегрузка не обнаружена. Это не исключает ограничение отдельного ядра, диска, сети или самой игры.");
        return findings;
    }
}

public sealed class BenchmarkRecommendation
{
    public string Title { get; init; } = string.Empty;
    public string Details { get; init; } = string.Empty;
}

public sealed record BenchmarkRunningProcess(int ProcessId, string Name, string ExecutablePath, string WindowTitle, double WorkingSetMb);

public sealed record BenchmarkCaptureRequest(string Kind, int ProcessId);

public sealed class BenchmarkTelemetrySample
{
    public DateTime TimestampLocal { get; init; }
    public int? ProcessId { get; init; }
    public double? GameCpuPercent { get; init; }
    public double? GameWorkingSetMb { get; init; }
    public double? GamePrivateMemoryMb { get; init; }
    public double? SystemCpuPercent { get; init; }
    public double? SystemMemoryPercent { get; init; }
    public double? SystemUsedMemoryGb { get; init; }
    public double? GameGpuEnginePercent { get; init; }
    public double? SystemGpuBusyPercent { get; init; }
    public double? GameDedicatedGpuMemoryMb { get; init; }
    public double? GameSharedGpuMemoryMb { get; init; }
    public double? GpuTemperatureC { get; init; }
    public double? GpuHotspotTemperatureC { get; init; }
    public double? GpuMemoryTemperatureC { get; init; }
    public double? GpuPowerWatts { get; init; }
    public double? GpuClockMhz { get; init; }
    public double? GpuFanPercent { get; init; }
    public double? GpuLoadPercent { get; init; }
    public string GpuSensorStatus { get; init; } = "Датчики не обнаружены или недоступны";
    public double? HeroCpuPercent { get; init; }
    public double? HeroRamMb { get; init; }
    public int? HeroThreads { get; init; }
}

public sealed record BenchmarkFrameSample(double FrameTimeMs, double? TimeInSeconds = null);

public sealed class BenchmarkOverheadTestResult
{
    public FrameTimeBenchmarkResult? Normal { get; init; }
    public FrameTimeBenchmarkResult? Minimized { get; init; }
    public FrameTimeBenchmarkResult? PresentMonOnly { get; init; }
    public string SummaryText { get; init; } = string.Empty;
    public bool NoticeableImpact { get; init; }
    public DateTime CompletedAtLocal { get; init; } = DateTime.Now;
}
