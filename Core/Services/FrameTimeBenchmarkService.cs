using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Text.RegularExpressions;
using HeroTweaker.Core.Models;

namespace HeroTweaker.Core.Services;

/// <summary>Imports measured PresentMon frame-time data; it never estimates FPS.</summary>
public static class FrameTimeBenchmarkService
{
    private static readonly string[] FrameTimeColumns = ["MsBetweenPresents", "MsBetweenDisplayChange", "MsBetweenDisplayChange_", "CPUFrameTime"];
    private static readonly string[] GpuBusyColumns = ["MsGPUBusy"];
    private static readonly object PresentMonLock = new();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private sealed class MemoryStatus
    {
        public uint Length = (uint)Marshal.SizeOf<MemoryStatus>();
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(MemoryStatus buffer);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out System.Runtime.InteropServices.ComTypes.FILETIME idle, out System.Runtime.InteropServices.ComTypes.FILETIME kernel, out System.Runtime.InteropServices.ComTypes.FILETIME user);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Ansi)]
    private static extern bool EnumDisplaySettingsA(string? deviceName, int modeNum, ref DevMode devMode);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    private static (string? Resolution, int? RefreshRateHz, string? WindowsVersion) GetEnvironmentPassport()
    {
        string? resolution = null;
        int? refreshRate = null;
        try
        {
            var mode = new DevMode { dmSize = (short)Marshal.SizeOf(typeof(DevMode)) };
            if (EnumDisplaySettingsA(null, -1, ref mode) && mode.dmPelsWidth > 0 && mode.dmPelsHeight > 0)
            {
                resolution = $"{mode.dmPelsWidth}×{mode.dmPelsHeight}";
                if (mode.dmDisplayFrequency > 1) refreshRate = mode.dmDisplayFrequency;
            }
        }
        catch { }
        if (resolution == null)
        {
            try
            {
                int width = GetSystemMetrics(0);
                int height = GetSystemMetrics(1);
                if (width > 0 && height > 0) resolution = $"{width}×{height}";
            }
            catch { }
        }

        string? windowsVersion = null;
        try
        {
            windowsVersion = RuntimeInformation.OSDescription
                .Replace("Microsoft Windows", "Windows", StringComparison.Ordinal)
                .Trim();
        }
        catch { }
        return (resolution, refreshRate, windowsVersion);
    }

    public static int? GetForegroundProcessId()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out var processId) == 0 || processId == 0)
            return null;
        return processId <= int.MaxValue ? (int)processId : null;
    }

    public static BenchmarkRunningProcess? GetRunningProcess(int processId)
    {
        if (processId <= 4 || processId == Environment.ProcessId) return null;
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.HasExited) return null;
            var executablePath = process.MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath)) return null;
            var title = process.MainWindowTitle?.Trim() ?? string.Empty;
            if (title.Length == 0) title = "Активное окно";
            return new BenchmarkRunningProcess(process.Id, Path.GetFileNameWithoutExtension(executablePath), executablePath,
                title, process.WorkingSet64 / 1024d / 1024d);
        }
        catch { return null; }
    }

    public static string? FindPresentMon()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "Tools", "PresentMon-x64.exe"),
            Path.Combine(AppContext.BaseDirectory, "PresentMon-x64.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AMD", "CNext", "CNext", "PresentMon-x64.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Intel", "PresentMon", "PresentMon.exe")
        };
        var installed = candidates.FirstOrDefault(File.Exists);
        if (installed != null) return installed;

        lock (PresentMonLock)
        {
            var bundledPath = candidates[0];
            if (File.Exists(bundledPath)) return bundledPath;
            using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("HeroTweaker.PresentMon-x64.exe");
            if (resource == null) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(bundledPath)!);
            var temporaryPath = bundledPath + ".tmp";
            using (var output = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
                resource.CopyTo(output);
            File.Move(temporaryPath, bundledPath, overwrite: true);
            return bundledPath;
        }
    }

    public static IReadOnlyList<BenchmarkRunningProcess> GetRunningProcesses()
    {
        var processes = new List<BenchmarkRunningProcess>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id <= 4 || process.Id == Environment.ProcessId || process.HasExited) continue;
                if (process.MainWindowHandle == IntPtr.Zero) continue;
                var title = process.MainWindowTitle?.Trim() ?? string.Empty;
                if (title.Length == 0) title = "Окно без заголовка";
                var executablePath = process.MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath)) continue;
                processes.Add(new BenchmarkRunningProcess(
                    process.Id,
                    Path.GetFileNameWithoutExtension(executablePath),
                    executablePath,
                    title,
                    process.WorkingSet64 / 1024d / 1024d));
            }
            catch
            {
                // Защищённые и завершившиеся процессы пропускаются; пользовательские игры остаются в списке.
            }
            finally
            {
                process.Dispose();
            }
        }

        return processes
            .OrderByDescending(process => process.WorkingSetMb)
            .ThenBy(process => process.Name, StringComparer.OrdinalIgnoreCase)
            .Take(80)
            .ToArray();
    }

    public static async Task<FrameTimeBenchmarkResult> CaptureAsync(int processId, string outputPath, int seconds, string? gpuAdapterName = null, IProgress<BenchmarkTelemetrySample>? telemetryProgress = null, CancellationToken cancellationToken = default, bool collectTelemetry = true)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var presentMon = FindPresentMon() ?? throw new FileNotFoundException("PresentMon не найден. Установите PresentMon или используйте CSV импорт.");
        if (processId <= 0) throw new ArgumentOutOfRangeException(nameof(processId), "Выберите работающую игру или приложение.");
        string processName;
        try
        {
            using var selected = Process.GetProcessById(processId);
            if (selected.HasExited) throw new InvalidOperationException("Выбранное приложение уже завершилось. Обновите список процессов.");
            processName = selected.ProcessName;
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("Выбранное приложение уже завершилось. Обновите список процессов.");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        if (File.Exists(outputPath)) File.Delete(outputPath);
        using var capture = new Process
        {
            StartInfo = new ProcessStartInfo { FileName = presentMon, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true }
        };
        capture.StartInfo.ArgumentList.Add("--process_id");
        capture.StartInfo.ArgumentList.Add(processId.ToString(CultureInfo.InvariantCulture));
        capture.StartInfo.ArgumentList.Add("--output_file");
        capture.StartInfo.ArgumentList.Add(outputPath);
        capture.StartInfo.ArgumentList.Add("--delay");
        capture.StartInfo.ArgumentList.Add("5");
        capture.StartInfo.ArgumentList.Add("--timed");
        capture.StartInfo.ArgumentList.Add(Math.Clamp(seconds, 15, 600).ToString(CultureInfo.InvariantCulture));
        capture.StartInfo.ArgumentList.Add("--terminate_after_timed");
        capture.StartInfo.ArgumentList.Add("--no_console_stats");
        capture.StartInfo.ArgumentList.Add("--v1_metrics");
        var captureStartLocal = DateTime.Now;
        if (!capture.Start()) throw new InvalidOperationException("Не удалось запустить PresentMon.");
        using var cancellationRegistration = cancellationToken.Register(() =>
        {
            try { if (!capture.HasExited) capture.Kill(entireProcessTree: true); }
            catch { }
        });
        var errorTask = capture.StandardError.ReadToEndAsync();
        using var telemetryCancellation = new CancellationTokenSource();
        var telemetryPath = Path.ChangeExtension(outputPath, ".telemetry.json");
        var captureExit = capture.WaitForExitAsync();
        var timedSeconds = Math.Clamp(seconds, 15, 600);
        var telemetryWarmup = Task.Delay(TimeSpan.FromSeconds(5));
        var warmupResult = await Task.WhenAny(captureExit, telemetryWarmup);
        var telemetryTask = warmupResult == telemetryWarmup
            ? Task.Run(() => CollectTelemetryAsync(processId, gpuAdapterName, telemetryPath, telemetryCancellation.Token, telemetryProgress, collectTelemetry))
            : Task.FromResult(new List<BenchmarkTelemetrySample>());
        var timeoutTask = Task.Delay(TimeSpan.FromSeconds(timedSeconds + 30));
        var captureResult = await Task.WhenAny(captureExit, timeoutTask);
        if (captureResult == timeoutTask)
        {
            telemetryCancellation.Cancel();
            try { if (!capture.HasExited) capture.Kill(entireProcessTree: true); } catch { }
            try { await captureExit; } catch { }
            try { await telemetryTask; } catch { }
            if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException(cancellationToken);
            throw new TimeoutException($"PresentMon не завершил захват за {timedSeconds + 30} секунд. Процесс остановлен; повтори замер.");
        }
        await captureExit;
        if (capture.ExitCode != 0)
        {
            telemetryCancellation.Cancel();
            try { await telemetryTask; } catch (OperationCanceledException) { }
            if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException(cancellationToken);
            var error = await errorTask;
            if (error.Contains("access denied", StringComparison.OrdinalIgnoreCase) || error.Contains("access is denied", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Windows запретила ETW-захват. Запустите HeroTweaker от администратора или добавьте пользователя в группу «Performance Log Users» и войдите в Windows заново.");
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? $"PresentMon завершился с кодом {capture.ExitCode}." : error.Trim());
        }
        if (!File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
        {
            telemetryCancellation.Cancel();
            try { await telemetryTask; } catch (OperationCanceledException) { }
            throw new InvalidDataException("PresentMon не записал кадры. Убедитесь, что игра запущена, и повторите замер в сцене с отрисовкой.");
        }
        telemetryCancellation.Cancel();
        var telemetry = await telemetryTask;
        var frames = ReadPresentMonFrames(outputPath);
        var frameTimes = frames.Select(frame => frame.FrameTimeMs).ToList();
        var medianFrameTime = Percentile(frameTimes.OrderBy(value => value).ToArray(), 0.5);
        var diagnosisTelemetry = collectTelemetry ? telemetry : new List<BenchmarkTelemetrySample>();
        var diagnosis = BenchmarkDiagnosisEngine.Analyze(frames, diagnosisTelemetry, medianFrameTime, captureStartLocal);
        var imported = CreateFrameTimeResult(frameTimes, Path.GetFileName(outputPath), diagnosis.PrimaryDiagnosis, diagnosis.Evidence);
        var gpuBusy = ReadAverageGpuBusy(outputPath);
        var enriched = new FrameTimeBenchmarkResult
        {
            SourceFileName = imported.SourceFileName,
            SampleCount = imported.SampleCount,
            AverageFps = imported.AverageFps,
            OnePercentLowFps = imported.OnePercentLowFps,
            PointOnePercentLowFps = imported.PointOnePercentLowFps,
            AverageFrameTimeMs = imported.AverageFrameTimeMs,
            MedianFps = imported.MedianFps,
            P95FrameTimeMs = imported.P95FrameTimeMs,
            P99FrameTimeMs = imported.P99FrameTimeMs,
            P999FrameTimeMs = imported.P999FrameTimeMs,
            FrameTimeStdDevMs = imported.FrameTimeStdDevMs,
            StutterFrameCount = imported.StutterFrameCount,
            StutterPercent = imported.StutterPercent,
            PrimaryDiagnosis = imported.PrimaryDiagnosis,
            DiagnosisCategory = diagnosis.Category,
            AnalysisFindings = imported.AnalysisFindings,
            DiagnosisExplanation = diagnosis.Explanation,
            DiagnosisConfidence = diagnosis.Confidence,
            Recommendations = diagnosis.Recommendations,
            ExecutableName = processName,
            ProcessId = processId,
            TelemetryFilePath = collectTelemetry ? telemetryPath : null,
            TelemetryFilePaths = collectTelemetry ? new[] { telemetryPath } : null,
            DurationSeconds = timedSeconds,
            RunsCount = 1,
            GpuAdapterName = gpuAdapterName,
            ScreenResolution = imported.ScreenResolution,
            RefreshRateHz = imported.RefreshRateHz,
            WindowsVersion = imported.WindowsVersion,
            AverageGameCpuPercent = Average(telemetry.Select(sample => sample.GameCpuPercent)),
            AverageGameWorkingSetMb = Average(telemetry.Select(sample => sample.GameWorkingSetMb)),
            AverageGamePrivateMemoryMb = Average(telemetry.Select(sample => sample.GamePrivateMemoryMb)),
            AverageSystemCpuPercent = Average(telemetry.Select(sample => sample.SystemCpuPercent)),
            AverageSystemMemoryPercent = Average(telemetry.Select(sample => sample.SystemMemoryPercent)),
            AverageSystemUsedMemoryGb = Average(telemetry.Select(sample => sample.SystemUsedMemoryGb)),
            AverageGameGpuBusyMs = gpuBusy,
            AverageGameGpuEnginePercent = Average(telemetry.Select(sample => sample.GameGpuEnginePercent)),
            AverageSystemGpuBusyPercent = Average(telemetry.Select(sample => sample.SystemGpuBusyPercent)),
            AverageGameDedicatedGpuMemoryMb = Average(telemetry.Select(sample => sample.GameDedicatedGpuMemoryMb)),
            AverageGameSharedGpuMemoryMb = Average(telemetry.Select(sample => sample.GameSharedGpuMemoryMb)),
            AverageGpuTemperatureC = Average(telemetry.Select(sample => sample.GpuTemperatureC)),
            AverageGpuHotspotTemperatureC = Average(telemetry.Select(sample => sample.GpuHotspotTemperatureC)),
            AverageGpuMemoryTemperatureC = Average(telemetry.Select(sample => sample.GpuMemoryTemperatureC)),
            AverageGpuPowerWatts = Average(telemetry.Select(sample => sample.GpuPowerWatts)),
            AverageGpuClockMhz = Average(telemetry.Select(sample => sample.GpuClockMhz)),
            AverageGpuFanPercent = Average(telemetry.Select(sample => sample.GpuFanPercent)),
            AverageGpuLoadPercent = Average(telemetry.Select(sample => sample.GpuLoadPercent)),
            AverageHeroCpuPercent = Average(telemetry.Select(sample => sample.HeroCpuPercent)),
            PeakHeroCpuPercent = MaxNullable(telemetry.Select(sample => sample.HeroCpuPercent)),
            AverageHeroRamMb = Average(telemetry.Select(sample => sample.HeroRamMb)),
            PeakHeroRamMb = MaxNullable(telemetry.Select(sample => sample.HeroRamMb)),
            AverageHeroThreads = Average(telemetry.Select(sample => sample.HeroThreads.HasValue ? (double?)sample.HeroThreads.Value : null)),
            PeakHeroThreads = MaxNullableInt(telemetry.Select(sample => sample.HeroThreads)),
            TelemetrySampleCount = collectTelemetry ? telemetry.Count : 0
        };
        return enriched;
    }

    private static async Task<List<BenchmarkTelemetrySample>> CollectTelemetryAsync(int processId, string? gpuAdapterName, string outputPath, CancellationToken cancellationToken, IProgress<BenchmarkTelemetrySample>? progress = null, bool collectSystemTelemetry = true)
    {
        var samples = new List<BenchmarkTelemetrySample>();
        var previousProcessTimes = new Dictionary<int, (TimeSpan Cpu, long Tick)>();
        GetSystemTimes(out var previousIdle, out var previousKernel, out var previousUser);
        using var gpuCounters = collectSystemTelemetry ? new WindowsGpuCounterReader() : null;
        using var gpuSensors = collectSystemTelemetry ? new BenchmarkGpuSensorReader(gpuAdapterName) : null;
        var selfProcess = Process.GetCurrentProcess();
        var previousSelfCpu = selfProcess.TotalProcessorTime;
        var previousSelfTick = Environment.TickCount64;
        while (true)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }

            double? heroCpu = null, heroRam = null;
            int? heroThreads = null;
            try
            {
                selfProcess.Refresh();
                var selfCpu = selfProcess.TotalProcessorTime;
                var nowSelfTick = Environment.TickCount64;
                var selfSeconds = Math.Max(0.001, (nowSelfTick - previousSelfTick) / 1000d);
                heroCpu = Math.Clamp(100d * (selfCpu - previousSelfCpu).TotalSeconds / (selfSeconds * Environment.ProcessorCount), 0, 100);
                heroRam = selfProcess.WorkingSet64 / 1024d / 1024d;
                heroThreads = selfProcess.Threads.Count;
                previousSelfCpu = selfCpu;
                previousSelfTick = nowSelfTick;
            }
            catch { }

            if (!collectSystemTelemetry)
            {
                samples.Add(new BenchmarkTelemetrySample
                {
                    TimestampLocal = DateTime.Now,
                    HeroCpuPercent = heroCpu,
                    HeroRamMb = heroRam,
                    HeroThreads = heroThreads,
                    GpuSensorStatus = "Телеметрия отключена (только PresentMon)"
                });
                progress?.Report(samples[^1]);
                continue;
            }

            double? systemCpu = null;
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                var idleDelta = FileTime(idle) - FileTime(previousIdle);
                var kernelDelta = FileTime(kernel) - FileTime(previousKernel);
                var userDelta = FileTime(user) - FileTime(previousUser);
                var total = kernelDelta + userDelta;
                if (total > 0) systemCpu = Math.Clamp(100d * (total - idleDelta) / total, 0, 100);
                previousIdle = idle; previousKernel = kernel; previousUser = user;
            }

            double? memoryPercent = null, usedMemoryGb = null;
            var memory = new MemoryStatus();
            if (GlobalMemoryStatusEx(memory))
            {
                memoryPercent = memory.MemoryLoad;
                usedMemoryGb = (memory.TotalPhysical - memory.AvailablePhysical) / 1024d / 1024d / 1024d;
            }

            int? pid = null;
            double? gameCpu = null, workingSet = null, privateMemory = null;
            try
            {
                var candidate = Process.GetProcessById(processId);
                if (!candidate.HasExited)
                {
                    using (candidate)
                    {
                        pid = candidate.Id;
                        workingSet = candidate.WorkingSet64 / 1024d / 1024d;
                        privateMemory = candidate.PrivateMemorySize64 / 1024d / 1024d;
                        var cpu = candidate.TotalProcessorTime;
                        var nowTicks = Environment.TickCount64;
                        if (previousProcessTimes.TryGetValue(candidate.Id, out var prior))
                        {
                            var secondsDelta = Math.Max(0.001, (nowTicks - prior.Tick) / 1000d);
                            gameCpu = Math.Clamp(100d * (cpu - prior.Cpu).TotalSeconds / (secondsDelta * Environment.ProcessorCount), 0, 100);
                        }
                        previousProcessTimes[candidate.Id] = (cpu, nowTicks);
                    }
                }
            }
            catch { /* Процесс мог завершиться между перечислением и чтением счётчиков. */ }

            var gpuMetrics = gpuCounters!.Read(pid);
            var gpuSensor = gpuSensors!.Read();

            samples.Add(new BenchmarkTelemetrySample
            {
                TimestampLocal = DateTime.Now, ProcessId = pid, GameCpuPercent = gameCpu,
                GameWorkingSetMb = workingSet, GamePrivateMemoryMb = privateMemory,
                SystemCpuPercent = systemCpu, SystemMemoryPercent = memoryPercent, SystemUsedMemoryGb = usedMemoryGb,
                GameGpuEnginePercent = gpuMetrics.GameEnginePercent, SystemGpuBusyPercent = gpuMetrics.SystemBusyPercent,
                GameDedicatedGpuMemoryMb = gpuMetrics.GameDedicatedMb, GameSharedGpuMemoryMb = gpuMetrics.GameSharedMb,
                GpuTemperatureC = gpuSensor.TemperatureC, GpuHotspotTemperatureC = gpuSensor.HotspotTemperatureC,
                GpuMemoryTemperatureC = gpuSensor.MemoryTemperatureC, GpuPowerWatts = gpuSensor.PowerWatts,
                GpuClockMhz = gpuSensor.ClockMhz, GpuFanPercent = gpuSensor.FanPercent,
                GpuLoadPercent = gpuSensor.LoadPercent, GpuSensorStatus = gpuSensor.Status,
                HeroCpuPercent = heroCpu, HeroRamMb = heroRam, HeroThreads = heroThreads
            });
            progress?.Report(samples[^1]);
        }

        if (collectSystemTelemetry)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            string tempFile = outputPath + ".tmp";
            await File.WriteAllTextAsync(tempFile, JsonSerializer.Serialize(samples, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tempFile, outputPath, overwrite: true);
        }
        return samples;
    }

    private static double? ReadAverageGpuBusy(string filePath)
    {
        using var reader = new StreamReader(filePath);
        var headerLine = reader.ReadLine();
        if (headerLine == null) return null;
        var separator = headerLine.Count(character => character == ';') > headerLine.Count(character => character == ',') ? ';' : ',';
        var headers = headerLine.Split(separator).Select(header => header.Trim().Trim('"')).ToArray();
        var index = Array.FindIndex(headers, header => GpuBusyColumns.Any(candidate => string.Equals(candidate, header, StringComparison.OrdinalIgnoreCase)));
        if (index < 0) return null;
        var values = new List<double>();
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var cells = line.Split(separator);
            if (index < cells.Length && double.TryParse(cells[index].Trim().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value >= 0)
                values.Add(value);
        }
        return values.Count == 0 ? null : values.Average();
    }

    private static double? Average(IEnumerable<double?> values)
    {
        var available = values.Where(value => value.HasValue).Select(value => value!.Value).ToArray();
        return available.Length == 0 ? null : available.Average();
    }

    private static long FileTime(System.Runtime.InteropServices.ComTypes.FILETIME value) => ((long)value.dwHighDateTime << 32) | (uint)value.dwLowDateTime;

    private sealed class WindowsGpuCounterReader : IDisposable
    {
        private const uint PdhFmtDouble = 0x00000200;
        private static readonly Regex PidRegex = new(@"(?:^|_)pid_(\d+)(?:_|$)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex EngineRegex = new(@"pid_\d+_(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private IntPtr _query;
        private IntPtr _engineCounter;
        private IntPtr _memoryCounter;
        private IntPtr _sharedMemoryCounter;

        [StructLayout(LayoutKind.Sequential)]
        private struct CounterValue
        {
            public uint Status;
            public double DoubleValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CounterItem
        {
            public IntPtr Name;
            public CounterValue Value;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQueryW(string? dataSource, UIntPtr userData, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, UIntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
        private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, ref uint itemCount, IntPtr items);
        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr query);

        public WindowsGpuCounterReader()
        {
            try
            {
                if (PdhOpenQueryW(null, UIntPtr.Zero, out _query) != 0) return;
                _ = PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", UIntPtr.Zero, out _engineCounter);
                _ = PdhAddEnglishCounterW(_query, @"\GPU Process Memory(*)\Dedicated Usage", UIntPtr.Zero, out _memoryCounter);
                _ = PdhAddEnglishCounterW(_query, @"\GPU Process Memory(*)\Shared Usage", UIntPtr.Zero, out _sharedMemoryCounter);
                if (_engineCounter == IntPtr.Zero && _memoryCounter == IntPtr.Zero && _sharedMemoryCounter == IntPtr.Zero)
                {
                    PdhCloseQuery(_query);
                    _query = IntPtr.Zero;
                }
            }
            catch (DllNotFoundException) { _query = IntPtr.Zero; }
            catch (EntryPointNotFoundException) { _query = IntPtr.Zero; }
        }

        public (double? GameEnginePercent, double? SystemBusyPercent, double? GameDedicatedMb, double? GameSharedMb) Read(int? gamePid)
        {
            if (_query == IntPtr.Zero || PdhCollectQueryData(_query) != 0) return (null, null, null, null);
            var engineValues = ReadCounter(_engineCounter);
            var gameEngines = engineValues.Where(item => gamePid.HasValue && GetPid(item.Name) == gamePid).ToArray();
            var systemBusy = engineValues
                .Select(item => (Engine: GetEngineKey(item.Name), item.Value))
                .Where(item => item.Engine != null)
                .GroupBy(item => item.Engine!, StringComparer.OrdinalIgnoreCase)
                .Select(group => Math.Min(100d, group.Sum(item => item.Value)))
                .DefaultIfEmpty().Max();

            var memoryValues = ReadCounter(_memoryCounter);
            var gameMemory = memoryValues.Where(item => gamePid.HasValue && GetPid(item.Name) == gamePid).ToArray();
            var dedicated = gameMemory.Length == 0 ? (double?)null : gameMemory.Sum(item => item.Value) / 1024d / 1024d;
            var sharedValues = ReadCounter(_sharedMemoryCounter);
            var sharedItems = sharedValues.Where(item => gamePid.HasValue && GetPid(item.Name) == gamePid).ToArray();
            var shared = sharedItems.Length == 0 ? (double?)null : sharedItems.Sum(item => item.Value) / 1024d / 1024d;
            var gameBusy = gameEngines.Length == 0 ? (double?)null : gameEngines.Max(item => item.Value);
            return (gameBusy, engineValues.Count == 0 ? null : systemBusy, dedicated, shared);
        }

        private static List<(string Name, double Value)> ReadCounter(IntPtr counter)
        {
            var result = new List<(string, double)>();
            if (counter == IntPtr.Zero) return result;
            uint bytes = 0, count = 0;
            var status = PdhGetFormattedCounterArray(counter, PdhFmtDouble, ref bytes, ref count, IntPtr.Zero);
            if (bytes == 0 || count == 0 || (status != 0 && status != 0x800007D2)) return result;
            var buffer = Marshal.AllocHGlobal((int)bytes);
            try
            {
                status = PdhGetFormattedCounterArray(counter, PdhFmtDouble, ref bytes, ref count, buffer);
                if (status != 0) return result;
                var itemSize = Marshal.SizeOf<CounterItem>();
                for (var index = 0; index < count; index++)
                {
                    var item = Marshal.PtrToStructure<CounterItem>(IntPtr.Add(buffer, index * itemSize));
                    if (item.Name == IntPtr.Zero || item.Value.Status > 1 || !double.IsFinite(item.Value.DoubleValue)) continue;
                    result.Add((Marshal.PtrToStringUni(item.Name) ?? string.Empty, item.Value.DoubleValue));
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
            return result;
        }

        private static int? GetPid(string instance)
        {
            var match = PidRegex.Match(instance);
            return match.Success && int.TryParse(match.Groups[1].Value, out var pid) ? pid : null;
        }

        private static string? GetEngineKey(string instance)
        {
            var match = EngineRegex.Match(instance);
            return match.Success ? match.Groups[1].Value : null;
        }

        public void Dispose()
        {
            if (_query != IntPtr.Zero) PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
    }

    public static FrameTimeBenchmarkResult ImportPresentMonCsv(string filePath)
    {
        var frameTimes = ReadPresentMonFrames(filePath).Select(frame => frame.FrameTimeMs).ToList();
        return CreateFrameTimeResult(frameTimes, Path.GetFileName(filePath));
    }

    public static IReadOnlyList<BenchmarkFrameSample> LoadFramesFromFile(string filePath) => ReadPresentMonFrames(filePath);

    public static IReadOnlyList<BenchmarkTelemetrySample> LoadTelemetryFromFile(string? filePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return Array.Empty<BenchmarkTelemetrySample>();
            return JsonSerializer.Deserialize<List<BenchmarkTelemetrySample>>(File.ReadAllText(filePath)) ?? new List<BenchmarkTelemetrySample>();
        }
        catch
        {
            return Array.Empty<BenchmarkTelemetrySample>();
        }
    }

    private static List<BenchmarkFrameSample> ReadPresentMonFrames(string filePath)
    {
        using var reader = new StreamReader(filePath);
        var headerLine = reader.ReadLine() ?? throw new InvalidDataException("CSV не содержит заголовок.");
        var separator = headerLine.Count(character => character == ';') > headerLine.Count(character => character == ',') ? ';' : ',';
        var headers = headerLine.Split(separator).Select(header => header.Trim().Trim('"')).ToArray();
        var columnIndex = Array.FindIndex(headers, header => FrameTimeColumns.Any(candidate => string.Equals(candidate, header, StringComparison.OrdinalIgnoreCase)));
        if (columnIndex < 0)
            throw new InvalidDataException("В CSV не найден столбец времени кадра PresentMon (MsBetweenPresents).");
        var timeColumnIndex = Array.FindIndex(headers, header => string.Equals(header, "TimeInSeconds", StringComparison.OrdinalIgnoreCase));

        var frames = new List<BenchmarkFrameSample>();
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var cells = line.Split(separator);
            if (columnIndex >= cells.Length) continue;
            var raw = cells[columnIndex].Trim().Trim('"');
            if (!TryParseInvariantOrRussian(raw, out var value)) continue;
            // Длинные кадры (фризы > 1000 мс) — часть реального замера, их нельзя отбрасывать.
            if (!double.IsFinite(value) || value <= 0 || value > 600_000) continue;

            double? timeSeconds = null;
            if (timeColumnIndex >= 0 && timeColumnIndex < cells.Length)
            {
                var rawTime = cells[timeColumnIndex].Trim().Trim('"');
                if (TryParseInvariantOrRussian(rawTime, out var parsedTime) && double.IsFinite(parsedTime) && parsedTime >= 0)
                    timeSeconds = parsedTime;
            }
            frames.Add(new BenchmarkFrameSample(value, timeSeconds));
        }

        if (frames.Count < 120)
            throw new InvalidDataException("Недостаточно валидных кадров: нужно минимум 120 строк замера.");
        return frames;
    }

    private static bool TryParseInvariantOrRussian(string raw, out double value)
    {
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.GetCultureInfo("ru-RU"), out value);
    }

    private static FrameTimeBenchmarkResult CreateFrameTimeResult(
        IReadOnlyList<double> frameTimes,
        string sourceFileName,
        string? primaryDiagnosis = null,
        IReadOnlyList<string>? analysisFindings = null)
    {
        if (frameTimes.Count < 120)
            throw new InvalidDataException("Недостаточно валидных кадров: нужно минимум 120 строк замера.");

        var sorted = frameTimes.OrderBy(value => value).ToArray();
        var averageFrameTime = sorted.Average();
        var medianFrameTime = Percentile(sorted, 0.5);
        var p95FrameTime = Percentile(sorted, 0.95);
        var p99FrameTime = Percentile(sorted, 0.99);
        var p999FrameTime = Percentile(sorted, 0.999);
        var variance = sorted.Sum(value => (value - averageFrameTime) * (value - averageFrameTime)) / sorted.Length;
        var stdDev = Math.Sqrt(Math.Max(0, variance));
        var stutterThreshold = medianFrameTime * 2d;
        var stutterCount = sorted.Count(value => value > stutterThreshold);
        var stutterPercent = sorted.Length == 0 ? 0 : 100d * stutterCount / sorted.Length;
        var environment = GetEnvironmentPassport();
        return new FrameTimeBenchmarkResult
        {
            SourceFileName = sourceFileName,
            SampleCount = sorted.Length,
            AverageFps = 1000d / averageFrameTime,
            OnePercentLowFps = 1000d / p99FrameTime,
            PointOnePercentLowFps = 1000d / p999FrameTime,
            MedianFps = 1000d / medianFrameTime,
            AverageFrameTimeMs = averageFrameTime,
            P95FrameTimeMs = p95FrameTime,
            P99FrameTimeMs = p99FrameTime,
            P999FrameTimeMs = p999FrameTime,
            FrameTimeStdDevMs = stdDev,
            StutterFrameCount = stutterCount,
            StutterPercent = stutterPercent,
            PrimaryDiagnosis = primaryDiagnosis,
            AnalysisFindings = analysisFindings,
            ScreenResolution = environment.Resolution,
            RefreshRateHz = environment.RefreshRateHz,
            WindowsVersion = environment.WindowsVersion
        };
    }

    private static (string? PrimaryDiagnosis, List<string> Findings) AnalyzeSlowdowns(
        IReadOnlyList<double> frameTimes,
        IReadOnlyList<BenchmarkTelemetrySample> telemetry,
        double medianFrameTime)
    {
        var findings = new List<string>();
        if (telemetry.Count == 0 || frameTimes.Count == 0 || medianFrameTime <= 0)
            return (null, findings);

        double threshold = Math.Max(medianFrameTime * 2.0, 1.0);
        var counts = new int[telemetry.Count];
        var sums = new double[telemetry.Count];
        var maxes = new double[telemetry.Count];
        double elapsedSeconds = 0;
        foreach (double frameMs in frameTimes)
        {
            int bucket = (int)Math.Floor(elapsedSeconds);
            elapsedSeconds += frameMs / 1000d;
            if (bucket < 0 || bucket >= telemetry.Count) continue;
            counts[bucket]++;
            sums[bucket] += frameMs;
            if (frameMs > maxes[bucket]) maxes[bucket] = frameMs;
        }

        var slowSeconds = new List<(int Index, int Frames, double AverageMs, double MaxMs)>();
        for (int i = 0; i < telemetry.Count; i++)
        {
            if (counts[i] == 0) continue;
            double avg = sums[i] / counts[i];
            if (maxes[i] >= threshold || (counts[i] >= 5 && avg >= medianFrameTime * 1.5))
                slowSeconds.Add((i, counts[i], avg, maxes[i]));
        }

        if (slowSeconds.Count == 0)
            return ($"Выраженных секундных просадок не обнаружено (медиана кадра {medianFrameTime:F1} мс, порог {threshold:F1} мс).", findings);

        double? avgGameCpu = Average(telemetry.Select(sample => sample.GameCpuPercent));
        double? avgSystemCpu = Average(telemetry.Select(sample => sample.SystemCpuPercent));
        double? avgGameGpu = Average(telemetry.Select(sample => sample.GameGpuEnginePercent));
        double? avgSystemGpu = Average(telemetry.Select(sample => sample.SystemGpuBusyPercent));
        double? avgGpuLoad = Average(telemetry.Select(sample => sample.GpuLoadPercent));
        double? avgGpuClock = Average(telemetry.Select(sample => sample.GpuClockMhz));
        double? avgGpuPower = Average(telemetry.Select(sample => sample.GpuPowerWatts));

        var entries = new List<(string Category, string Evidence, double MaxMs, int Second)>();
        foreach (var slow in slowSeconds)
        {
            var sample = telemetry[slow.Index];
            double gameCpu = sample.GameCpuPercent ?? 0;
            double systemCpu = sample.SystemCpuPercent ?? 0;
            double gameGpu = sample.GameGpuEnginePercent ?? 0;
            double systemGpu = sample.SystemGpuBusyPercent ?? 0;
            double gpuLoad = sample.GpuLoadPercent ?? 0;
            double gpuTemperature = sample.GpuTemperatureC ?? 0;
            double hotspot = sample.GpuHotspotTemperatureC ?? 0;
            double gpuClock = sample.GpuClockMhz ?? 0;
            double gpuPower = sample.GpuPowerWatts ?? 0;
            double systemMemory = sample.SystemMemoryPercent ?? 0;

            bool gpuHot = gpuTemperature >= 88 || hotspot >= 102;
            bool clockDrop = avgGpuClock.HasValue && gpuClock > 0 && gpuClock < avgGpuClock.Value * 0.88
                && (gpuHot || (avgGpuPower.HasValue && gpuPower > 0 && gpuPower < avgGpuPower.Value * 0.85));
            bool gpuHigh = gameGpu >= 90 || systemGpu >= 90 || gpuLoad >= 90
                || (avgGameGpu.HasValue && gameGpu >= avgGameGpu.Value + 12 && gameGpu >= 60)
                || (avgSystemGpu.HasValue && systemGpu >= avgSystemGpu.Value + 12 && systemGpu >= 60);
            bool cpuHigh = systemCpu >= 85
                || (avgSystemCpu.HasValue && systemCpu >= avgSystemCpu.Value + 15 && systemCpu >= 50)
                || (gameCpu >= 20 && avgGameCpu.HasValue && gameCpu >= avgGameCpu.Value * 1.25 + 3)
                || gameCpu >= 75;
            bool memoryHigh = systemMemory >= 90;

            string category;
            if (clockDrop || gpuHot) category = "нагрев или снижение частоты GPU";
            else if (gpuHigh) category = "загрузка GPU";
            else if (cpuHigh) category = "загрузка CPU или фоновый процесс";
            else if (memoryHigh) category = "давление на ОЗУ";
            else category = "неопределённо";

            var evidence = new List<string>();
            if (gameGpu > 0) evidence.Add($"GPU игры {gameGpu:F0}%");
            if (systemGpu > 0 && Math.Abs(systemGpu - gameGpu) > 0.5) evidence.Add($"GPU системы {systemGpu:F0}%");
            if (gpuTemperature > 0) evidence.Add($"температура GPU {gpuTemperature:F0} °C");
            if (hotspot > 0) evidence.Add($"hotspot {hotspot:F0} °C");
            if (gpuClock > 0) evidence.Add($"частота {gpuClock:F0} МГц");
            if (gameCpu > 0) evidence.Add($"CPU игры {gameCpu:F0}%");
            if (systemCpu > 0) evidence.Add($"CPU системы {systemCpu:F0}%");
            if (systemMemory > 0) evidence.Add($"ОЗУ {systemMemory:F0}%");
            if (evidence.Count == 0) evidence.Add("явного скачка доступных счётчиков нет");
            entries.Add((category, string.Join(", ", evidence), slow.MaxMs, slow.Index + 1));
        }

        foreach (var entry in entries.OrderByDescending(item => item.MaxMs).Take(3))
            findings.Add($"Просадка около {entry.Second} с: кадр {entry.MaxMs:F1} мс при медиане {medianFrameTime:F1} мс; {entry.Evidence}.");

        var dominant = entries
            .Where(entry => entry.Category != "неопределённо")
            .GroupBy(entry => entry.Category)
            .OrderByDescending(group => group.Count())
            .ThenByDescending(group => group.Max(item => item.MaxMs))
            .FirstOrDefault();
        if (dominant == null)
            return ("Просадки есть, но доступные секундные счётчики не показали явной причины. Проверьте загрузку отдельного ядра CPU, диск, сеть, компиляцию шейдеров и фоновые процессы.", findings);

        return ($"Вероятная причина просадок: {dominant.Key} — совпало с {dominant.Count()} из {entries.Count} медленных секунд. Это корреляция по доступным секундным счётчикам, а не доказательство.", findings);
    }

    public static FrameTimeBenchmarkResult AggregateRuns(IReadOnlyList<FrameTimeBenchmarkResult> results)
    {
        if (results == null || results.Count == 0)
            throw new ArgumentException("Нет прогонов для объединения.", nameof(results));
        if (results.Count == 1)
            return results[0];

        var runFps = results.Select(result => result.AverageFps).Where(double.IsFinite).ToArray();
        var medianRunFps = runFps.Length == 0 ? 0 : Percentile(runFps.OrderBy(value => value).ToArray(), 0.5);
        var spread = runFps.Length > 1 && medianRunFps > 0
            ? (runFps.Max() - runFps.Min()) / medianRunFps * 100d
            : 0d;
        var first = results[0];
        var last = results[results.Count - 1];
        var totalSamples = results.Sum(result => result.SampleCount);
        var totalStutter = results.Sum(result => result.StutterFrameCount);
        var analysisFindings = new List<string>();
        for (int index = 0; index < results.Count; index++)
        {
            var runFindings = results[index].AnalysisFindings;
            if (runFindings == null) continue;
            foreach (var finding in runFindings.Take(3))
                analysisFindings.Add($"Прогон {index + 1}: {finding}");
        }
        analysisFindings = analysisFindings.Take(9).ToList();

        // Группируем диагнозы по категории причины, а не по точной строке с количествами:
        // иначе одинаковые причины с разными счётчиками считались бы разными.
        var diagnosisGroups = results
            .Select(result => (Result: result, Category: ResolveDiagnosisCategory(result)))
            .Where(item => !string.IsNullOrWhiteSpace(item.Category))
            .GroupBy(item => item.Category, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .ToList();
        var dominantDiagnosis = diagnosisGroups.FirstOrDefault();
        string? diagnosisCategory = dominantDiagnosis?.Key;

        var diagnosisCandidates = dominantDiagnosis?.Select(item => item.Result).ToList() ?? results.ToList();
        string? primaryDiagnosis = diagnosisCandidates
            .Select(result => result.PrimaryDiagnosis)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .GroupBy(value => value!, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .Select(group => group.Key)
            .FirstOrDefault();
        string? diagnosisExplanation = diagnosisCandidates
            .Select(result => result.DiagnosisExplanation)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .GroupBy(value => value!, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .Select(group => group.Key)
            .FirstOrDefault();
        string? diagnosisConfidence = diagnosisCandidates
            .Select(result => result.DiagnosisConfidence)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .OrderBy(value => value == "высокая" ? 0 : value == "средняя" ? 1 : 2)
            .FirstOrDefault();
        var dominantRecommendations = dominantDiagnosis != null
            ? dominantDiagnosis.SelectMany(item => item.Result.Recommendations ?? Array.Empty<BenchmarkRecommendation>())
            : Enumerable.Empty<BenchmarkRecommendation>();
        var allRecommendations = results.SelectMany(result => result.Recommendations ?? Array.Empty<BenchmarkRecommendation>());
        var recommendations = dominantRecommendations
            .Concat(allRecommendations)
            .GroupBy(recommendation => recommendation.Title, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .Take(6)
            .ToList();

        var telemetryFilePaths = results
            .SelectMany(result => result.TelemetryFilePaths ?? (string.IsNullOrWhiteSpace(result.TelemetryFilePath)
                ? Array.Empty<string>()
                : new[] { result.TelemetryFilePath! }))
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new FrameTimeBenchmarkResult
        {
            SourceFileName = $"{first.SourceFileName} (+{results.Count - 1})",
            SampleCount = totalSamples,
            AverageFps = medianRunFps,
            OnePercentLowFps = MedianOf(results.Select(result => result.OnePercentLowFps)),
            PointOnePercentLowFps = MedianOf(results.Select(result => result.PointOnePercentLowFps)),
            MedianFps = MedianOf(results.Select(result => result.MedianFps)),
            AverageFrameTimeMs = MedianOf(results.Select(result => result.AverageFrameTimeMs)),
            P95FrameTimeMs = MedianOf(results.Select(result => result.P95FrameTimeMs)),
            P99FrameTimeMs = MedianOf(results.Select(result => result.P99FrameTimeMs)),
            P999FrameTimeMs = MedianOf(results.Select(result => result.P999FrameTimeMs)),
            FrameTimeStdDevMs = MedianOf(results.Select(result => result.FrameTimeStdDevMs)),
            StutterFrameCount = totalStutter,
            StutterPercent = totalSamples > 0 ? 100d * totalStutter / totalSamples : 0d,
            CapturedAtLocal = last.CapturedAtLocal,
            ExecutableName = last.ExecutableName,
            ProcessId = last.ProcessId,
            TelemetryFilePath = telemetryFilePaths.LastOrDefault() ?? last.TelemetryFilePath,
            TelemetryFilePaths = telemetryFilePaths.Count > 0 ? telemetryFilePaths : null,
            DurationSeconds = last.DurationSeconds,
            RunsCount = results.Count,
            RunSpreadPercent = spread,
            MinRunFps = runFps.Length > 0 ? runFps.Min() : null,
            MaxRunFps = runFps.Length > 0 ? runFps.Max() : null,
            GpuAdapterName = last.GpuAdapterName ?? first.GpuAdapterName,
            ScreenResolution = last.ScreenResolution ?? first.ScreenResolution,
            RefreshRateHz = last.RefreshRateHz ?? first.RefreshRateHz,
            WindowsVersion = last.WindowsVersion ?? first.WindowsVersion,
            PrimaryDiagnosis = primaryDiagnosis,
            DiagnosisCategory = diagnosisCategory,
            AnalysisFindings = analysisFindings.Count > 0 ? analysisFindings : null,
            DiagnosisExplanation = diagnosisExplanation,
            DiagnosisConfidence = diagnosisConfidence,
            Recommendations = recommendations.Count > 0 ? recommendations : null,
            AverageGameCpuPercent = MedianNullable(results.Select(result => result.AverageGameCpuPercent)),
            AverageGameWorkingSetMb = MedianNullable(results.Select(result => result.AverageGameWorkingSetMb)),
            AverageGamePrivateMemoryMb = MedianNullable(results.Select(result => result.AverageGamePrivateMemoryMb)),
            AverageSystemCpuPercent = MedianNullable(results.Select(result => result.AverageSystemCpuPercent)),
            AverageSystemMemoryPercent = MedianNullable(results.Select(result => result.AverageSystemMemoryPercent)),
            AverageSystemUsedMemoryGb = MedianNullable(results.Select(result => result.AverageSystemUsedMemoryGb)),
            AverageGameGpuBusyMs = MedianNullable(results.Select(result => result.AverageGameGpuBusyMs)),
            AverageGameGpuEnginePercent = MedianNullable(results.Select(result => result.AverageGameGpuEnginePercent)),
            AverageSystemGpuBusyPercent = MedianNullable(results.Select(result => result.AverageSystemGpuBusyPercent)),
            AverageGameDedicatedGpuMemoryMb = MedianNullable(results.Select(result => result.AverageGameDedicatedGpuMemoryMb)),
            AverageGameSharedGpuMemoryMb = MedianNullable(results.Select(result => result.AverageGameSharedGpuMemoryMb)),
            AverageGpuTemperatureC = MedianNullable(results.Select(result => result.AverageGpuTemperatureC)),
            AverageGpuHotspotTemperatureC = MedianNullable(results.Select(result => result.AverageGpuHotspotTemperatureC)),
            AverageGpuMemoryTemperatureC = MedianNullable(results.Select(result => result.AverageGpuMemoryTemperatureC)),
            AverageGpuPowerWatts = MedianNullable(results.Select(result => result.AverageGpuPowerWatts)),
            AverageGpuClockMhz = MedianNullable(results.Select(result => result.AverageGpuClockMhz)),
            AverageGpuFanPercent = MedianNullable(results.Select(result => result.AverageGpuFanPercent)),
            AverageGpuLoadPercent = MedianNullable(results.Select(result => result.AverageGpuLoadPercent)),
            AverageHeroCpuPercent = MedianNullable(results.Select(result => result.AverageHeroCpuPercent)),
            PeakHeroCpuPercent = MaxNullable(results.Select(result => result.PeakHeroCpuPercent)),
            AverageHeroRamMb = MedianNullable(results.Select(result => result.AverageHeroRamMb)),
            PeakHeroRamMb = MaxNullable(results.Select(result => result.PeakHeroRamMb)),
            AverageHeroThreads = MedianNullable(results.Select(result => result.AverageHeroThreads)),
            PeakHeroThreads = MaxNullableInt(results.Select(result => result.PeakHeroThreads)),
            TelemetrySampleCount = results.Sum(result => result.TelemetrySampleCount)
        };
    }

    private static string ResolveDiagnosisCategory(FrameTimeBenchmarkResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.DiagnosisCategory))
            return result.DiagnosisCategory!.Trim();
        string primary = result.PrimaryDiagnosis ?? string.Empty;
        int index = primary.IndexOf(" — совпало с ", StringComparison.Ordinal);
        return (index > 0 ? primary.Substring(0, index) : primary).Trim();
    }

    private static double MedianOf(IEnumerable<double> values)
    {
        var array = values.Where(double.IsFinite).OrderBy(value => value).ToArray();
        return array.Length == 0 ? 0 : Percentile(array, 0.5);
    }

    private static double? MedianNullable(IEnumerable<double?> values)
    {
        var array = values.Where(value => value.HasValue && double.IsFinite(value.Value))
            .Select(value => value!.Value)
            .OrderBy(value => value)
            .ToArray();
        return array.Length == 0 ? null : Percentile(array, 0.5);
    }

    private static double? MaxNullable(IEnumerable<double?> values)
    {
        var array = values.Where(value => value.HasValue && double.IsFinite(value.Value))
            .Select(value => value!.Value)
            .ToArray();
        return array.Length == 0 ? null : array.Max();
    }

    private static int? MaxNullableInt(IEnumerable<int?> values)
    {
        var array = values.Where(value => value.HasValue).Select(value => value!.Value).ToArray();
        return array.Length == 0 ? null : array.Max();
    }

    private static double Percentile(IReadOnlyList<double> values, double percentile)
    {
        var index = (values.Count - 1) * percentile;
        var lower = (int)Math.Floor(index);
        var upper = (int)Math.Ceiling(index);
        return lower == upper ? values[lower] : values[lower] + (values[upper] - values[lower]) * (index - lower);
    }
}
