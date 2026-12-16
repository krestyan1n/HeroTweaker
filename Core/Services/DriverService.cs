using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using HeroTweaker.Core.Models;

namespace HeroTweaker.Core.Services;

public record DriverUpdateItem(string Id, string Title, string Description, long Size, object RawUpdate);

public enum DriverInstallPhase
{
    Idle,
    Preparing,
    Downloading,
    Installing,
    Completed,
    Failed,
    Cancelled
}

public record DriverProgressUpdate(
    DriverInstallPhase Phase,
    int UpdateIndex,
    int UpdateCount,
    int CurrentUpdatePercent,
    int PercentComplete,
    string Message);

public record DriverInstallOutcome(
    bool Success,
    bool Cancelled,
    bool RebootRequired,
    int InstalledCount,
    int FailedCount,
    string Message,
    IReadOnlyList<int> UpdateResultCodes);

public record PowerState(bool HasBattery, bool OnAcPower, int BatteryPercent);

public static class DriverService
{
    private static readonly HashSet<uint> TransientHRResults = new()
    {
        0x8024402C, 0x8024401C, 0x80244022, 0x8024402F, 0x80244019, 0x8024A105, 0x8024A106, 0x8024A000,
        0x80072EE2, 0x80072EE7, 0x80072EFD, 0x80072F78, 0x80072EFE, 0x80072F8F,
        0x800704C6, 0x800706BA, 0x800706BE
    };

    public static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "размер не указан";
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / 1024d / 1024d / 1024d:F1} ГБ";
        if (bytes >= 1024L * 1024) return $"{bytes / 1024d / 1024d:F1} МБ";
        return $"{Math.Max(1, bytes / 1024d):F0} КБ";
    }

    public static async Task<List<DriverUpdateItem>> SearchDriverUpdatesAsync(Action<string, LogLevel> logAction)
    {
        return await Task.Run(() =>
        {
            var list = new List<DriverUpdateItem>();

            // 1. Инициализация подсистемы PnP
            logAction("[SYS_INIT] Инициализация подсистемы управления драйверами Windows PnP...", LogLevel.Info);

            // 2. Аудит OEM-драйверов в хранилище драйверов Windows
            int oemCount = GetOemDriversCount();
            logAction($"[DISM] В хранилище Windows найдено OEM-INF драйверов: {oemCount}.", LogLevel.Info);

            // 3. Определение установленной видеокарты и ее текущей версии
            var (gpuName, gpuVersion) = GetGpuInfo();
            logAction($"[HARDWARE] {gpuName}: текущая версия драйвера {gpuVersion}.", LogLevel.Info);

            // 4. Проверка системной политики блокировки драйверов
            CheckDriverPolicy(logAction);

            // 5. Поиск драйверов, которые Windows Update предлагает для этого компьютера
            try
            {
                Type? sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (sessionType == null)
                {
                    logAction("[WU_CHECK] Служба Microsoft.Update.Session недоступна.", LogLevel.Error);
                    throw new InvalidOperationException("Служба Microsoft.Update.Session недоступна.");
                }

                dynamic session = Activator.CreateInstance(sessionType)!;
                dynamic searcher = session.CreateUpdateSearcher();
                searcher.ServerSelection = 2; // Windows Update (ssWindowsUpdate)

                logAction("[WU_CHECK] Запрос Windows Update: обязательные и необязательные драйверы для этого ПК...", LogLevel.Info);

                var foundDict = new Dictionary<string, DriverUpdateItem>();

                void AddResult(dynamic result, string fallbackTitle)
                {
                    for (int i = 0; i < result.Updates.Count; i++)
                    {
                        dynamic u = result.Updates.Item(i);
                        string title = u.Title?.ToString() ?? fallbackTitle;
                        string desc = u.Description?.ToString() ?? string.Empty;
                        string id = u.Identity?.UpdateID?.ToString() ?? title;
                        long size = ReadUpdateSize(u);
                        foundDict[id] = new DriverUpdateItem(id, title, desc, size, u);
                    }
                }

                // Поиск стандартных драйверов (BrowseOnly=0)
                try
                {
                    dynamic mandatoryResult = searcher.Search("IsInstalled=0 and Type='Driver' and BrowseOnly=0");
                    AddResult(mandatoryResult, "Системный драйвер");
                }
                catch (Exception ex)
                {
                    logAction($"[WU_CHECK] Не удалось проверить обязательные драйверы: {ex.Message}", LogLevel.Error);
                    throw;
                }

                // Поиск драйверов производителей оборудования (BrowseOnly=1 - опциональные)
                try
                {
                    dynamic optionalResult = searcher.Search("IsInstalled=0 and Type='Driver' and BrowseOnly=1");
                    AddResult(optionalResult, "Драйвер оборудования");
                }
                catch (Exception ex)
                {
                    logAction($"[WU_CHECK] Не удалось проверить необязательные драйверы: {ex.Message}", LogLevel.Error);
                    throw;
                }

                list.AddRange(foundDict.Values);

                if (list.Count > 0)
                {
                    long totalSize = list.Sum(item => item.Size);
                    logAction($"[WU_CHECK] Поиск завершен. Обнаружено обновлений: {list.Count} (общий размер: {FormatSize(totalSize)}).", LogLevel.Success);
                    foreach (var drv in list)
                    {
                        logAction($"[ДОСТУПНО] {drv.Title} — {FormatSize(drv.Size)}", LogLevel.Warning);
                    }
                }
                else
                {
                    logAction("[WU_CHECK] Windows Update не предложил обновлений драйверов для этого ПК.", LogLevel.Info);
                }
            }
            catch (Exception ex)
            {
                if (ex is not InvalidOperationException)
                    logAction($"[WU_CHECK] Ошибка запроса Windows Update: {ex.Message}", LogLevel.Error);
                throw new InvalidOperationException($"Не удалось проверить драйверы через Windows Update: {ex.Message}", ex);
            }

            // 6. Проверка Visual C++ Redistributable
            string vcVersion = GetVCRuntimeVersion();
            if (string.IsNullOrWhiteSpace(vcVersion))
                logAction("[VCREDST] vcruntime140.dll не найден: Visual C++ 2015-2022 Runtime не обнаружен.", LogLevel.Warning);
            else
                logAction($"[VCREDST] Обнаружен vcruntime140.dll: версия {vcVersion}.", LogLevel.Info);

            // 7. Готовность
            logAction("[READY] Подсистема готова к экстренному экспорту или импорту INF-пакетов.", LogLevel.Success);

            return list;
        });
    }

    private static long ReadUpdateSize(dynamic update)
    {
        try
        {
            long size = Convert.ToInt64(update.MaxDownloadSize);
            if (size <= 0) size = Convert.ToInt64(update.DownloadSize);
            return Math.Max(0, size);
        }
        catch
        {
            return 0;
        }
    }

    public static PowerState GetPowerState()
    {
        try
        {
            if (GetSystemPowerStatus(out var status))
            {
                bool hasBattery = status.BatteryFlag != 128;
                bool onAcPower = status.AcLineStatus == 1;
                int percent = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : -1;
                return new PowerState(hasBattery, onAcPower, percent);
            }
        }
        catch { }
        return new PowerState(false, true, -1);
    }

    private sealed record OperationAttempt(bool Ok, bool Cancelled, int Code, string Error);
    private sealed record InstallAttempt(bool Ok, bool Cancelled, bool RebootRequired, int Code, IReadOnlyList<int> UpdateCodes, string Error);

    public static async Task<DriverInstallOutcome> InstallDriverUpdatesAsync(
        IReadOnlyList<DriverUpdateItem> updates,
        Action<string, LogLevel> logAction,
        IProgress<DriverProgressUpdate>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(async () =>
        {
            if (updates == null || updates.Count == 0)
                return new DriverInstallOutcome(true, false, false, 0, 0, "Нет выбранных драйверов.", Array.Empty<int>());
            try
            {
                Type? sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (sessionType == null) throw new InvalidOperationException("Служба Microsoft.Update.Session недоступна.");
                dynamic session = Activator.CreateInstance(sessionType)!;

                dynamic updateCollType = Type.GetTypeFromProgID("Microsoft.Update.UpdateColl")!;
                dynamic updatesToDownload = Activator.CreateInstance(updateCollType)!;
                foreach (var item in updates) updatesToDownload.Add(item.RawUpdate);

                dynamic downloader = session.CreateUpdateDownloader();
                downloader.Updates = updatesToDownload;
                progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Preparing, 0, updates.Count, 0, 2, "Подготовка загрузки драйверов…"));
                logAction($"[DOWNLOAD] Загрузка пакетов драйверов ({updates.Count} шт.)...", LogLevel.Info);

                OperationAttempt download = await DownloadWithRetriesAsync(downloader, updates, logAction, progress, cancellationToken);
                if (download.Cancelled)
                {
                    logAction("[CANCEL] Загрузка драйверов отменена пользователем.", LogLevel.Warning);
                    progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Cancelled, 0, updates.Count, 0, 0, "Загрузка отменена."));
                    return new DriverInstallOutcome(false, true, false, 0, updates.Count, "Загрузка отменена.", Array.Empty<int>());
                }
                if (cancellationToken.IsCancellationRequested)
                {
                    progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Cancelled, 0, updates.Count, 0, 0, "Операция отменена."));
                    return new DriverInstallOutcome(false, true, false, 0, updates.Count, "Операция отменена.", Array.Empty<int>());
                }
                if (!download.Ok)
                {
                    logAction($"[DOWNLOAD] Загрузка не удалась: {download.Error}", LogLevel.Error);
                    progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Failed, 0, updates.Count, 0, 0, "Загрузка не удалась."));
                    return new DriverInstallOutcome(false, false, false, 0, updates.Count, download.Error, Array.Empty<int>());
                }

                logAction($"[DOWNLOAD] Загрузка пакетов завершена (код {download.Code}). Подготовка к установке...", LogLevel.Info);
                progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Installing, 0, updates.Count, 0, 0, "Подготовка установки драйверов…"));

                dynamic updatesToInstall = Activator.CreateInstance(updateCollType)!;
                for (int i = 0; i < updatesToDownload.Count; i++)
                {
                    dynamic u = updatesToDownload.Item(i);
                    if (u.IsDownloaded) updatesToInstall.Add(u);
                }

                if (updatesToInstall.Count == 0)
                {
                    logAction("[INSTALL] Файлы пакетов не были приняты службой WU.", LogLevel.Error);
                    progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Failed, 0, updates.Count, 0, 0, "Файлы пакетов не приняты службой WU."));
                    return new DriverInstallOutcome(false, false, false, 0, updates.Count, "Файлы пакетов не были приняты службой WU.", Array.Empty<int>());
                }

                logAction($"[INSTALL] К установке готово пакетов: {updatesToInstall.Count} из {updates.Count}.", LogLevel.Info);
                dynamic installer = session.CreateUpdateInstaller();
                installer.Updates = updatesToInstall;
                logAction("[INSTALL] Установка драйверов в систему...", LogLevel.Command);

                InstallAttempt install = await InstallWithRetriesAsync(installer, updates, logAction, progress, cancellationToken);
                if (install.Cancelled)
                {
                    logAction("[CANCEL] Установка драйверов отменена пользователем.", LogLevel.Warning);
                    progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Cancelled, 0, updates.Count, 0, 0, "Установка отменена."));
                    return new DriverInstallOutcome(false, true, false, 0, updates.Count, "Установка отменена.", Array.Empty<int>());
                }

                var codes = install.UpdateCodes;
                int installed = codes.Count(code => code is 2 or 3);
                int failed = Math.Max(0, updates.Count - installed);
                for (int i = 0; i < updates.Count; i++)
                {
                    int code = i < codes.Count ? codes[i] : install.Code;
                    bool ok = code is 2 or 3;
                    logAction($"{(ok ? "[OK]" : "[FAIL]")} {updates[i].Title} (код {code}).", ok ? LogLevel.Success : LogLevel.Error);
                }

                if (install.RebootRequired)
                    logAction("[REBOOT] Для полного завершения установки драйверов требуется перезагрузка Windows.", LogLevel.Warning);

                bool success = install.Ok && failed == 0;
                progress?.Report(new DriverProgressUpdate(
                    success ? DriverInstallPhase.Completed : DriverInstallPhase.Failed,
                    updates.Count, updates.Count, 100, 100,
                    success ? "Установка завершена." : "Установка завершена с ошибками."));

                if (success)
                {
                    logAction($"[SUCCESS] Установка завершена: {installed} из {updates.Count}, код результата {install.Code}.", LogLevel.Success);
                }
                else
                {
                    logAction($"[ERROR] Установка завершена с ошибками: успешно {installed}, с ошибками {failed}, код результата {install.Code}.", LogLevel.Error);
                }

                string message = success
                    ? $"Установлено драйверов: {installed}."
                    : $"Установлено: {installed}, с ошибками: {failed}.";
                return new DriverInstallOutcome(success, false, install.RebootRequired, installed, failed, message, codes);
            }
            catch (OperationCanceledException)
            {
                logAction("[CANCEL] Операция с драйверами отменена.", LogLevel.Warning);
                progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Cancelled, 0, updates.Count, 0, 0, "Операция отменена."));
                return new DriverInstallOutcome(false, true, false, 0, updates.Count, "Операция отменена.", Array.Empty<int>());
            }
            catch (Exception ex)
            {
                logAction($"[ERROR] Сбой установки драйверов: {ex.Message}", LogLevel.Error);
                progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Failed, 0, updates.Count, 0, 0, $"Ошибка: {ex.Message}"));
                return new DriverInstallOutcome(false, false, false, 0, updates.Count, ex.Message, Array.Empty<int>());
            }
        });
    }

    private static async Task<OperationAttempt> DownloadWithRetriesAsync(
        dynamic downloader,
        IReadOnlyList<DriverUpdateItem> updates,
        Action<string, LogLevel> logAction,
        IProgress<DriverProgressUpdate>? progress,
        CancellationToken ct)
    {
        string lastError = "Не удалось загрузить пакеты драйверов.";
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            if (ct.IsCancellationRequested) return new OperationAttempt(false, true, 0, "Отменено.");
            try
            {
                var result = await RunDownloadAttemptAsync(downloader, updates, logAction, progress, ct);
                if (result.Cancelled) return result;
                if (result.Ok) return result;
                if (attempt < 3 && IsTransientOperationCode(result.Code))
                {
                    lastError = result.Error;
                    logAction($"[DOWNLOAD] Временная ошибка WU (код {result.Code}); повтор {attempt + 1} из 3 через {attempt * 2} с...", LogLevel.Warning);
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
                    continue;
                }
                return result;
            }
            catch (OperationCanceledException)
            {
                return new OperationAttempt(false, true, 0, "Отменено.");
            }
            catch (Exception ex) when (attempt < 3 && IsTransientException(ex))
            {
                lastError = ex.Message;
                logAction($"[DOWNLOAD] Временная ошибка: {ex.Message}; повтор {attempt + 1} из 3...", LogLevel.Warning);
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
            }
            catch (Exception ex)
            {
                logAction($"[DOWNLOAD] Ошибка загрузки: {ex.Message}", LogLevel.Error);
                return new OperationAttempt(false, false, -1, ex.Message);
            }
        }
        return new OperationAttempt(false, false, -1, lastError);
    }

    private static async Task<OperationAttempt> RunDownloadAttemptAsync(
        dynamic downloader,
        IReadOnlyList<DriverUpdateItem> updates,
        Action<string, LogLevel> logAction,
        IProgress<DriverProgressUpdate>? progress,
        CancellationToken ct)
    {
        dynamic job = null!;
        bool asyncStarted = false;
        try
        {
            job = downloader.BeginDownload(null, null, null);
            asyncStarted = true;
        }
        catch (Exception ex)
        {
            logAction($"[DOWNLOAD] Асинхронная загрузка недоступна ({ex.Message}); используется синхронный режим.", LogLevel.Warning);
        }

        if (!asyncStarted)
        {
            if (ct.IsCancellationRequested) return new OperationAttempt(false, true, 0, "Отменено.");
            progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Downloading, 0, updates.Count, 0, 15, "Загрузка пакетов драйверов…"));
            dynamic syncResult = downloader.Download();
            int syncCode = (int)syncResult.ResultCode;
            progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Downloading, updates.Count, updates.Count, 100, 100, "Загрузка завершена."));
            return new OperationAttempt(syncCode is 2 or 3, false, syncCode, $"Код результата загрузки: {syncCode}.");
        }

        try
        {
            while (true)
            {
                if (ct.IsCancellationRequested)
                {
                    try { job.RequestAbort(); } catch { }
                    await WaitForJobCompletionAsync(job, TimeSpan.FromSeconds(5));
                    try { downloader.EndDownload(job); } catch { }
                    try { job.Cleanup(); } catch { }
                    return new OperationAttempt(false, true, 0, "Отменено.");
                }

                bool completed = false;
                try { completed = (bool)job.IsCompleted; } catch { }
                if (completed) break;

                try
                {
                    dynamic p = job.GetProgress();
                    int total = Convert.ToInt32(p.TotalUpdates);
                    if (total <= 0) total = updates.Count;
                    int index = Convert.ToInt32(p.CurrentUpdateIndex);
                    if (index < 0) index = 0;
                    int currentPercent = Math.Clamp(Convert.ToInt32(p.CurrentUpdatePercentComplete), 0, 100);
                    int percent = Math.Clamp(Convert.ToInt32(p.PercentComplete), 0, 100);
                    progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Downloading, index, total, currentPercent, percent, "Загрузка драйверов…"));
                }
                catch { }

                await Task.Delay(350);
            }

            dynamic result = downloader.EndDownload(job);
            try { job.Cleanup(); } catch { }
            int code = (int)result.ResultCode;
            progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Downloading, updates.Count, updates.Count, 100, 100, "Загрузка завершена."));
            return new OperationAttempt(code is 2 or 3, false, code, $"Код результата загрузки: {code}.");
        }
        catch
        {
            try { job.Cleanup(); } catch { }
            throw;
        }
    }

    private static async Task<InstallAttempt> InstallWithRetriesAsync(
        dynamic installer,
        IReadOnlyList<DriverUpdateItem> updates,
        Action<string, LogLevel> logAction,
        IProgress<DriverProgressUpdate>? progress,
        CancellationToken ct)
    {
        InstallAttempt last = new(false, false, false, -1, Array.Empty<int>(), "Не удалось установить драйверы.");
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            if (ct.IsCancellationRequested) return new InstallAttempt(false, true, false, 0, Array.Empty<int>(), "Отменено.");
            try
            {
                var result = await RunInstallAttemptAsync(installer, updates, logAction, progress, ct);
                if (result.Cancelled) return result;
                if (result.Ok) return result;
                last = result;
                if (attempt < 2 && IsTransientOperationCode(result.Code))
                {
                    logAction($"[INSTALL] Временная ошибка WU (код {result.Code}); повтор 2 из 2 через 3 с...", LogLevel.Warning);
                    await Task.Delay(TimeSpan.FromSeconds(3), ct);
                    continue;
                }
                return result;
            }
            catch (OperationCanceledException)
            {
                return new InstallAttempt(false, true, false, 0, Array.Empty<int>(), "Отменено.");
            }
            catch (Exception ex) when (attempt < 2 && IsTransientException(ex))
            {
                logAction($"[INSTALL] Временная ошибка: {ex.Message}; повтор 2 из 2...", LogLevel.Warning);
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
            }
            catch (Exception ex)
            {
                logAction($"[INSTALL] Ошибка установки: {ex.Message}", LogLevel.Error);
                return new InstallAttempt(false, false, false, -1, Array.Empty<int>(), ex.Message);
            }
        }
        return last;
    }

    private static async Task<InstallAttempt> RunInstallAttemptAsync(
        dynamic installer,
        IReadOnlyList<DriverUpdateItem> updates,
        Action<string, LogLevel> logAction,
        IProgress<DriverProgressUpdate>? progress,
        CancellationToken ct)
    {
        dynamic job = null!;
        bool asyncStarted = false;
        try
        {
            job = installer.BeginInstall(null, null, null);
            asyncStarted = true;
        }
        catch (Exception ex)
        {
            logAction($"[INSTALL] Асинхронная установка недоступна ({ex.Message}); используется синхронный режим.", LogLevel.Warning);
        }

        if (!asyncStarted)
        {
            if (ct.IsCancellationRequested) return new InstallAttempt(false, true, false, 0, Array.Empty<int>(), "Отменено.");
            progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Installing, 0, updates.Count, 0, 10, "Установка драйверов…"));
            dynamic syncResult = installer.Install();
            progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Installing, updates.Count, updates.Count, 100, 100, "Установка завершена."));
            return BuildInstallAttempt(syncResult, updates);
        }

        try
        {
            while (true)
            {
                if (ct.IsCancellationRequested)
                {
                    try { job.RequestAbort(); } catch { }
                    await WaitForJobCompletionAsync(job, TimeSpan.FromSeconds(5));
                    try { installer.EndInstall(job); } catch { }
                    try { job.Cleanup(); } catch { }
                    return new InstallAttempt(false, true, false, 0, Array.Empty<int>(), "Отменено.");
                }

                bool completed = false;
                try { completed = (bool)job.IsCompleted; } catch { }
                if (completed) break;

                try
                {
                    dynamic p = job.GetProgress();
                    int total = Convert.ToInt32(p.TotalUpdates);
                    if (total <= 0) total = updates.Count;
                    int index = Convert.ToInt32(p.CurrentUpdateIndex);
                    if (index < 0) index = 0;
                    int currentPercent = Math.Clamp(Convert.ToInt32(p.CurrentUpdatePercentComplete), 0, 100);
                    int percent = Math.Clamp(Convert.ToInt32(p.PercentComplete), 0, 100);
                    progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Installing, index, total, currentPercent, percent, "Установка драйверов…"));
                }
                catch { }

                await Task.Delay(400);
            }

            dynamic result = installer.EndInstall(job);
            try { job.Cleanup(); } catch { }
            progress?.Report(new DriverProgressUpdate(DriverInstallPhase.Installing, updates.Count, updates.Count, 100, 100, "Установка завершена."));
            return BuildInstallAttempt(result, updates);
        }
        catch
        {
            try { job.Cleanup(); } catch { }
            throw;
        }
    }

    private static InstallAttempt BuildInstallAttempt(dynamic result, IReadOnlyList<DriverUpdateItem> updates)
    {
        int code = (int)result.ResultCode;
        bool reboot = false;
        try { reboot = (bool)result.RebootRequired; } catch { }
        var codes = new List<int>();
        for (int i = 0; i < updates.Count; i++)
        {
            int c = code;
            try { c = (int)result.GetUpdateResult(i).ResultCode; } catch { }
            codes.Add(c);
        }
        bool ok = code is 2 or 3 && codes.Count > 0 && codes.All(c => c is 2 or 3);
        return new InstallAttempt(ok, false, reboot, code, codes, ok ? string.Empty : $"Код результата установки: {code}.");
    }

    private static async Task WaitForJobCompletionAsync(dynamic job, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            try { if ((bool)job.IsCompleted) return; } catch { return; }
            await Task.Delay(150);
        }
    }

    private static bool IsTransientOperationCode(int code) => code is 4 or 5;

    private static bool IsTransientException(Exception ex)
    {
        if (ex is TimeoutException or System.Net.Http.HttpRequestException or System.Net.Sockets.SocketException or IOException) return true;
        if (ex is OperationCanceledException) return false;
        int hr = ex.HResult;
        if (hr == 0)
        {
            try { hr = Marshal.GetHRForException(ex); } catch { }
        }
        return TransientHRResults.Contains(unchecked((uint)hr));
    }

    public static async Task<bool> ExportDriversAsync(string destinationFolder, Action<string, LogLevel> logAction)
    {
        return await Task.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(destinationFolder);
                logAction($"[EXPORT] Экспорт сторонних драйверов в '{destinationFolder}'...", LogLevel.Command);

                var psi = new ProcessStartInfo
                {
                    FileName = "dism.exe",
                    Arguments = $"/online /export-driver /destination:\"{destinationFolder}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    logAction("[ERROR] Не удалось запустить dism.exe для экспорта драйверов.", LogLevel.Error);
                    return false;
                }

                var errorTask = proc.StandardError.ReadToEndAsync();
                string? line;
                while ((line = proc.StandardOutput.ReadLine()) != null)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        logAction(line, LogLevel.Info);
                }
                proc.WaitForExit();
                var error = errorTask.GetAwaiter().GetResult();
                if (!string.IsNullOrWhiteSpace(error))
                    logAction(error.Trim(), LogLevel.Warning);

                bool ok = proc.ExitCode == 0;
                logAction(ok ? "[EXPORT] Экспорт драйверов успешно завершен!" : $"[ERROR] dism.exe завершился с кодом {proc.ExitCode}.", ok ? LogLevel.Success : LogLevel.Error);
                return ok;
            }
            catch (Exception ex)
            {
                logAction($"[ERROR] Ошибка экспорта: {ex.Message}", LogLevel.Error);
                return false;
            }
        });
    }

    public static async Task BackupDriversAsync(string destinationFolder, Action<string, LogLevel> logAction)
    {
        await ExportDriversAsync(destinationFolder, logAction);
    }

    public static async Task<bool> RestoreDriverBackupAsync(string sourceFolder, Action<string, LogLevel> logAction)
    {
        return await Task.Run(() =>
        {
            try
            {
                if (string.IsNullOrWhiteSpace(sourceFolder) || !Directory.Exists(sourceFolder))
                {
                    logAction("[IMPORT] Указанная папка не найдена.", LogLevel.Error);
                    return false;
                }

                logAction($"[IMPORT] Установка INF-пакетов из '{sourceFolder}'...", LogLevel.Command);

                var psi = new ProcessStartInfo
                {
                    FileName = "pnputil.exe",
                    Arguments = $"/add-driver \"{Path.Combine(sourceFolder, "*.inf")}\" /subdirs /install",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    logAction("[ERROR] Не удалось запустить pnputil.exe для импорта драйверов.", LogLevel.Error);
                    return false;
                }

                var errorTask = proc.StandardError.ReadToEndAsync();
                string? line;
                while ((line = proc.StandardOutput.ReadLine()) != null)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        logAction(line, LogLevel.Info);
                }
                proc.WaitForExit();
                var error = errorTask.GetAwaiter().GetResult();
                if (!string.IsNullOrWhiteSpace(error))
                    logAction(error.Trim(), LogLevel.Warning);

                bool ok = proc.ExitCode == 0;
                logAction(ok ? "[IMPORT] Импорт и установка пакетов завершены." : $"[ERROR] pnputil.exe завершился с кодом {proc.ExitCode}.", ok ? LogLevel.Success : LogLevel.Error);
                return ok;
            }
            catch (Exception ex)
            {
                logAction($"[ERROR] Ошибка импорта: {ex.Message}", LogLevel.Error);
                return false;
            }
        });
    }

    public static async Task RestoreDriversAsync(string sourceFolder, Action<string, LogLevel> logAction)
    {
        await RestoreDriverBackupAsync(sourceFolder, logAction);
    }

    public static async Task InstallVisualCppRuntimesAsync(Action<string, LogLevel> logAction, Action<double> progressAction)
    {
        await Task.Run(async () =>
        {
            try
            {
                logAction("[VCREDST] Загрузка официального установщика Visual C++ 2015-2022 (x64)...", LogLevel.Command);
                progressAction(30);

                string tempFile = Path.Combine(Path.GetTempPath(), "vc_redist.x64.exe");
                using (var client = new System.Net.Http.HttpClient())
                {
                    var bytes = await client.GetByteArrayAsync("https://aka.ms/vs/17/release/vc_redist.x64.exe");
                    await File.WriteAllBytesAsync(tempFile, bytes);
                }

                progressAction(65);
                logAction("[VCREDST] Тихая инсталляция библиотек Visual C++...", LogLevel.Info);

                var psi = new ProcessStartInfo
                {
                    FileName = tempFile,
                    Arguments = "/install /quiet /norestart",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                var proc = Process.Start(psi);
                proc?.WaitForExit();

                try { File.Delete(tempFile); } catch { }

                progressAction(100);
                logAction("[VCREDST] Пакет Visual C++ успешно установлен в операционную систему!", LogLevel.Success);
            }
            catch (Exception ex)
            {
                logAction($"[ERROR] Сбой инсталляции VC++: {ex.Message}", LogLevel.Error);
            }
        });
    }

    private static int GetOemDriversCount()
    {
        try
        {
            string infDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");
            if (Directory.Exists(infDir))
            {
                return Directory.GetFiles(infDir, "oem*.inf").Length;
            }
        }
        catch { }
        return 0;
    }

    private static (string Name, string Version) GetGpuInfo()
    {
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (classKey != null)
            {
                foreach (var subName in classKey.GetSubKeyNames())
                {
                    if (subName.StartsWith("000"))
                    {
                        using var devKey = classKey.OpenSubKey(subName);
                        if (devKey != null)
                        {
                            string? desc = devKey.GetValue("DriverDesc")?.ToString();
                            string? ver = devKey.GetValue("DriverVersion")?.ToString();
                            if (!string.IsNullOrEmpty(desc))
                            {
                                return (desc, string.IsNullOrWhiteSpace(ver) ? "не определена" : ver);
                            }
                        }
                    }
                }
            }
        }
        catch { }
        return ("Графический адаптер", "не определена");
    }

    private static void CheckDriverPolicy(Action<string, LogLevel> logAction)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate");
            if (key != null)
            {
                var val = key.GetValue("ExcludeWUDriversInQualityUpdate");
                if (val is int i && i == 1)
                {
                    logAction("[POLICY] Внимание: активен твик запрета драйверов WU (ExcludeWUDriversInQualityUpdate=1).", LogLevel.Warning);
                }
            }
        }
        catch { }
    }

    private static string GetVCRuntimeVersion()
    {
        try
        {
            string dllPath = Path.Combine(Environment.SystemDirectory, "vcruntime140.dll");
            if (File.Exists(dllPath))
            {
                var vi = FileVersionInfo.GetVersionInfo(dllPath);
                return string.IsNullOrWhiteSpace(vi.FileVersion) ? "не определена" : $"v{vi.FileVersion}";
            }
        }
        catch { }
        return string.Empty;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
