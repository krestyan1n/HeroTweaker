using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using HeroTweaker.Core.Models;
using HeroTweaker.Core.Models.Transactions;
using HeroTweaker.ViewModels;

namespace HeroTweaker.Core.Services;

public class SystemHealthReport
{
    /// <summary>Оценка оптимизации по 100-балльной шкале.</summary>
    public int Score { get; set; } = 60;
    /// <summary>Краткое описание текущего состояния системы.</summary>
    public string StatusText { get; set; } = "Анализ состояния системы...";
    /// <summary>Количество активных твиков (показывается отдельно от оценки).</summary>
    public int ActiveTweaksCount { get; set; }
    /// <summary>Количество отключённых служб (показывается отдельно от оценки).</summary>
    public int DisabledServicesCount { get; set; }
    /// <summary>Объём временных файлов и кэша.</summary>
    public string CleanableSpaceFormatted { get; set; } = "0 МБ";
    public List<RecommendationModel> Recommendations { get; set; } = new();
}

public static class SystemHealthService
{
    public static async Task<SystemHealthReport> AnalyzeSystemHealthAsync(IEnumerable<TweakViewModel> allTweaks)
    {
        return await Task.Run(async () =>
        {
            var report = new SystemHealthReport();
            var tweaksList = allTweaks
                .Where(t => !string.Equals(t.Category, "Интерфейс", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(t.Category, "Экспериментальное", StringComparison.OrdinalIgnoreCase)
                    && t.Risk != RiskLevel.Experimental)
                .ToList();

            // Количество твиков и служб выводится отдельно и не влияет на оценку.
            int activeTweaks = tweaksList.Count(t => t.CurrentState);
            int disabledServices = tweaksList.Count(t => t.Category == "Службы" && t.CurrentState);
            report.ActiveTweaksCount = activeTweaks;
            report.DisabledServicesCount = disabledServices;

            // --- Измеренные показатели ---
            long tempBytes = CalculateTempFolderBytes();
            report.CleanableSpaceFormatted = DiskItemModel.FormatBytes(tempBytes);

            MemoryState memory = ReadMemoryState();
            double cpuUsage = SampleCpuUsagePercent();
            DriveState systemDrive = ReadSystemDriveState();
            int heavyStartupCount = await CountHeavyStartupItemsAsync();

            // --- Оценка оптимизации (100 баллов) ---
            // Автозагрузка — до 30
            int autoScore = ScoreAutostart(heavyStartupCount);
            // Свободная ОЗУ в простое — до 25
            int ramScore = ScoreFreeMemory(memory.AvailRatio);
            // Загрузка CPU в простое — до 15
            int cpuScore = ScoreIdleCpu(cpuUsage);
            // Свободное место на системном диске — до 20
            int diskScore = ScoreFreeDisk(systemDrive.FreeRatio);
            // Временные файлы и кэш — до 10
            int tempScore = ScoreTempBytes(tempBytes);

            int finalScore = Math.Clamp(autoScore + ramScore + cpuScore + diskScore + tempScore, 0, 100);
            report.Score = finalScore;

            // --- Статус по самой проблемной области ---
            report.StatusText = ComposeStatusText(
                finalScore,
                autoScore, ramScore, cpuScore, diskScore, tempScore,
                heavyStartupCount, memory, cpuUsage, systemDrive, report.CleanableSpaceFormatted);

            // --- Рекомендации по реальным узким местам ---
            report.Recommendations.AddRange(BuildResourceRecommendations(
                autoScore, heavyStartupCount,
                ramScore, memory.AvailRatio,
                cpuScore, cpuUsage,
                diskScore, systemDrive.FreeRatio,
                tempScore, tempBytes));

            return report;
        });
    }

    // --- Автозагрузка (30) ---
    private static int ScoreAutostart(int heavyCount)
    {
        if (heavyCount <= 0) return 30;
        if (heavyCount == 1) return 24;
        if (heavyCount == 2) return 18;
        if (heavyCount == 3) return 12;
        if (heavyCount == 4) return 6;
        return 3;
    }

    // --- Свободная ОЗУ (25) ---
    private static int ScoreFreeMemory(double availRatio)
    {
        if (availRatio >= 0.40) return 25;
        if (availRatio >= 0.30) return 21;
        if (availRatio >= 0.20) return 16;
        if (availRatio >= 0.12) return 10;
        return 4;
    }

    // --- Загрузка CPU в простое (15) ---
    private static int ScoreIdleCpu(double cpuUsage)
    {
        if (cpuUsage <= 5) return 15;
        if (cpuUsage <= 10) return 13;
        if (cpuUsage <= 20) return 10;
        if (cpuUsage <= 35) return 6;
        return 2;
    }

    // --- Свободное место на системном диске (20) ---
    private static int ScoreFreeDisk(double freeRatio)
    {
        if (double.IsNaN(freeRatio)) return 10;
        if (freeRatio >= 0.30) return 20;
        if (freeRatio >= 0.20) return 16;
        if (freeRatio >= 0.10) return 10;
        if (freeRatio >= 0.05) return 5;
        return 2;
    }

    // --- Временные файлы и кэш (10) ---
    private static int ScoreTempBytes(long tempBytes)
    {
        double tempMb = tempBytes / (1024.0 * 1024.0);
        if (tempMb < 150) return 10;
        if (tempMb < 800) return 8;
        if (tempMb < 2500) return 5;
        return 2;
    }

    private static string ComposeStatusText(
        int score,
        int autoScore, int ramScore, int cpuScore, int diskScore, int tempScore,
        int heavyStartup, MemoryState memory, double cpuUsage, DriveState drive, string cleanable)
    {
        if (score >= 90)
            return $"Отличная оптимизация: {score} из 100. Автозагрузка лёгкая, ресурсы в простоте свободны.";

        // Находим самую проблемную область.
        var parts = new List<string>();
        if (autoScore <= 12) parts.Add($"в автозагрузке {heavyStartup} ресурсоёмких пунктов");
        if (ramScore <= 10) parts.Add($"занято {FormatPercent(memory.UsedPercent)} ОЗУ");
        if (cpuScore <= 6) parts.Add($"загрузка CPU {cpuUsage:F0}%");
        if (diskScore <= 5) parts.Add($"на системном диске свободно {FormatPercent(drive.FreeRatio)}");
        if (tempScore <= 5) parts.Add($"накоплено {cleanable} временных файлов");
        if (parts.Count == 0)
            return $"Хорошая оптимизация: {score} из 100. Есть небольшие резервы для улучшения.";

        return $"Оценка оптимизации {score} из 100: {string.Join("; ", parts.Take(2))}.";
    }

    private static IEnumerable<RecommendationModel> BuildResourceRecommendations(
        int autoScore, int heavyStartup,
        int ramScore, double availRatio,
        int cpuScore, double cpuUsage,
        int diskScore, double freeRatio,
        int tempScore, long tempBytes)
    {
        if (autoScore <= 12)
        {
            yield return new RecommendationModel
            {
                Id = "startup-heavy",
                Title = $"В автозагрузке {heavyStartup} ресурсоёмких программ",
                Description = $"Освободите автозагрузку: отключите автозапуск приложений с высоким влиянием в разделе «Автозагрузка».",
                Why = "Меньше программ в автозагрузке — быстрее старт системы и больше свободных ресурсов.",
                Category = "Автозагрузка",
                Risk = RiskLevel.Safe,
                ImpactScore = 6
            };
        }

        if (ramScore <= 10)
        {
            yield return new RecommendationModel
            {
                Id = "memory-low",
                Title = $"Мало свободной ОЗУ (свободно {FormatPercent(availRatio)})",
                Description = "Закройте фоновые приложения и отключите тяжёлые автозагрузчные программы, чтобы освободить оперативную память.",
                Why = "Недостаток свободной ОЗУ вызывает подкачку на диск и снижение отзывчивости системы.",
                Category = "Память",
                Risk = RiskLevel.Safe,
                ImpactScore = 5
            };
        }

        if (cpuScore <= 6)
        {
            yield return new RecommendationModel
            {
                Id = "cpu-busy",
                Title = $"Высокая фоновая нагрузка на CPU ({cpuUsage:F0}%)",
                Description = "Проверьте фоновые процессы: обновления, индексацию, антивирус или лишние службы, которые грузят процессор в простое.",
                Why = "Постоянная фоновая нагрузка снижает FPS и отзывчивость системы.",
                Category = "Производительность",
                Risk = RiskLevel.Safe,
                ImpactScore = 5
            };
        }

        if (diskScore <= 5)
        {
            yield return new RecommendationModel
            {
                Id = "disk-full",
                Title = $"Почти заполнен системный диск (свободно {FormatPercent(freeRatio)})",
                Description = "Освободите системный диск: очистите временные файлы, удалите неиспользуемые программы и перенесите тяжёлые данные на другой накопитель.",
                Why = "Мало свободного места на системном диске мешает обновлениям, гибернации и увеличивает фрагментацию.",
                Category = "Диск",
                Risk = RiskLevel.Safe,
                ImpactScore = 5
            };
        }

        if (tempScore <= 5)
        {
            yield return new RecommendationModel
            {
                Id = "temp-heavy",
                Title = $"Много временных файлов ({FormatMb(tempBytes)})",
                Description = "Очистите временные файлы и кэш через раздел очистки, чтобы освободить место на диске.",
                Why = "Переполненные временные папки занимают место и могут замедлять работу программ.",
                Category = "Очистка",
                Risk = RiskLevel.Safe,
                ImpactScore = 3
            };
        }
    }

    // --- Измерения ---
    private static long CalculateTempFolderBytes()
    {
        long bytes = 0;
        var paths = new[] { Path.GetTempPath(), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp") };

        foreach (var p in paths)
        {
            if (!Directory.Exists(p)) continue;
            try
            {
                var di = new DirectoryInfo(p);
                foreach (var fi in di.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                {
                    try { bytes += fi.Length; } catch { }
                }
            }
            catch { }
        }

        return bytes;
    }

    private static async Task<int> CountHeavyStartupItemsAsync()
    {
        try
        {
            var items = await StartupService.GetStartupItemsAsync();
            return items.Count(i => i.IsEnabled && i.Impact == StartupImpact.High);
        }
        catch
        {
            return 0;
        }
    }

    private static MemoryState ReadMemoryState()
    {
        var state = new MemoryState();
        try
        {
            var mem = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(mem) && mem.ullTotalPhys > 0)
            {
                state.TotalBytes = mem.ullTotalPhys;
                state.AvailBytes = mem.ullAvailPhys;
                state.AvailRatio = (double)mem.ullAvailPhys / mem.ullTotalPhys;
                state.UsedPercent = 1.0 - state.AvailRatio;
            }
            else
            {
                state.AvailRatio = 0.3;
                state.UsedPercent = 0.7;
            }
        }
        catch
        {
            state.AvailRatio = 0.3;
            state.UsedPercent = 0.7;
        }
        return state;
    }

    private static double SampleCpuUsagePercent()
    {
        try
        {
            if (!GetSystemTimes(out var i1, out var k1, out var u1)) return 20;
            var idle1 = FileTimeToUInt64(i1);
            var kernel1 = FileTimeToUInt64(k1);
            var user1 = FileTimeToUInt64(u1);

            System.Threading.Thread.Sleep(900);

            if (!GetSystemTimes(out var i2, out var k2, out var u2)) return 20;
            var idle2 = FileTimeToUInt64(i2);
            var kernel2 = FileTimeToUInt64(k2);
            var user2 = FileTimeToUInt64(u2);

            ulong idle = idle2 - idle1;
            ulong kernel = kernel2 - kernel1;
            ulong user = user2 - user1;
            ulong total = kernel + user;
            if (total == 0) return 20;

            double busy = (double)(total - idle) / total * 100.0;
            return Math.Clamp(busy, 0, 100);
        }
        catch
        {
            return 20;
        }
    }

    private static DriveState ReadSystemDriveState()
    {
        var state = new DriveState { FreeRatio = double.NaN };
        try
        {
            string root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var di = new DriveInfo(root);
            if (di.IsReady && di.TotalSize > 0)
            {
                state.TotalBytes = di.TotalSize;
                state.FreeBytes = di.AvailableFreeSpace;
                state.FreeRatio = (double)di.AvailableFreeSpace / di.TotalSize;
            }
        }
        catch { }
        return state;
    }

    // --- Helpers ---
    private static string FormatPercent(double ratio, int decimals = 0)
        => (ratio * 100.0).ToString(decimals == 0 ? "F0" : "F1") + "%";

    private static string FormatMb(long bytes)
    {
        double mb = bytes / (1024.0 * 1024.0);
        if (mb < 1024) return $"{mb:F0} МБ";
        return $"{mb / 1024.0:F1} ГБ";
    }

    private struct MemoryState
    {
        public ulong TotalBytes;
        public ulong AvailBytes;
        public double AvailRatio;
        public double UsedPercent;
    }

    private struct DriveState
    {
        public long TotalBytes;
        public long FreeBytes;
        public double FreeRatio;
    }

    // --- P/Invoke ---
#pragma warning disable CS0649 // Поля заполняются кодом P/Invoke (GlobalMemoryStatusEx), а не назначением.
    [StructLayout(LayoutKind.Sequential)]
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
#pragma warning restore CS0649

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(
        out System.Runtime.InteropServices.ComTypes.FILETIME lpIdleTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME lpKernelTime,
        out System.Runtime.InteropServices.ComTypes.FILETIME lpUserTime);

    private static ulong FileTimeToUInt64(System.Runtime.InteropServices.ComTypes.FILETIME ft)
        => ((ulong)ft.dwHighDateTime << 32) | (uint)ft.dwLowDateTime;
}