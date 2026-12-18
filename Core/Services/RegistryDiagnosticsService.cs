using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using HeroTweaker.Core.Models;
using HeroTweaker.Core.Models.Transactions;
using Microsoft.Win32;

namespace HeroTweaker.Core.Services;

/// <summary>
/// Evidence-based registry diagnostics: correlates Windows event logs and WER crash reports
/// with registry state. Cleanup is limited to explicit, backed-up entries.
/// </summary>
public sealed class RegistryDiagnosticsService
{
    private static readonly HashSet<int> RegistryBugCheckCodes = new() { 0x51, 0x73, 0x74, unchecked((int)0xC0000218) };
    private static readonly string BackupRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "RegistryBackups");
    private static readonly string ReportDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker", "RegistryDiagnostics");

    private sealed record SystemLogEvent(DateTime Time, int EventId, string Provider, Dictionary<string, string> Data);
    private sealed record WerCrashInfo(DateTime Time, string FileName, int? BugCheckCode, string Summary);

    public Task<RegistryDiagnosticReport> ScanAsync(int days = 90, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        => Task.Run(() => ScanCoreAsync(days, progress, cancellationToken), cancellationToken);

    private async Task<RegistryDiagnosticReport> ScanCoreAsync(int days, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        days = Math.Clamp(days, 1, 365);
        var report = new RegistryDiagnosticReport { ScannedAtLocal = DateTime.Now, Days = days };

        progress?.Report("Читаю журнал System…");
        var (events, eventLogError) = await ReadSystemEventsAsync(days, cancellationToken);
        report.EventsAnalyzed = events.Count;
        if (!string.IsNullOrWhiteSpace(eventLogError))
            report.Notes.Add($"Не удалось прочитать журнал System: {eventLogError}");

        progress?.Report("Анализирую отчёты WER о BSOD…");
        var werReports = ReadWerReports();
        report.WerReportsAnalyzed = werReports.Count;

        progress?.Report("Проверяю службы, драйверы и записи реестра…");
        var findings = new List<RegistryFinding>();
        ScanUninstallEntries(findings);
        ScanAppPaths(findings);
        var serviceMap = new Dictionary<string, RegistryFinding>(StringComparer.OrdinalIgnoreCase);
        ScanServices(findings, serviceMap);
        ScanClassFilters(findings);
        ScanComRegistrations(findings);
        ScanStartupEntries(findings);
        ScanDrivers32(findings);

        progress?.Report("Сопоставляю ошибки журнала с записями реестра…");
        CorrelateEventsAndWer(events, werReports, findings, serviceMap, report.Notes);

        foreach (var finding in findings)
        {
            if (finding.AutoFixAllowed && string.Equals(finding.Risk, "Safe", StringComparison.OrdinalIgnoreCase))
                finding.IsSelected = true;
        }

        report.Findings.AddRange(findings
            .OrderByDescending(item => item.AutoFixAllowed)
            .ThenBy(item => item.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase));

        int activeCount = findings.Count(item => !item.IsResolved);
        int safeFixCount = findings.Count(item => item.AutoFixAllowed && !item.IsResolved);
        report.Summary = activeCount == 0
            ? "Проблем реестра и связанных ошибок в журналах не найдено."
            : $"Найдено записей: {activeCount} · безопасно к исправлению: {safeFixCount} · событий журнала: {report.EventsAnalyzed} · отчётов WER: {report.WerReportsAnalyzed}.";

        if (activeCount == 0)
            report.Notes.Add("Проблем не найдено. Это нормально: реестр Windows не требует регулярной «чистки».");
        else
            report.Notes.Add("Автоочистка доступна только для безопасных записей. Службы и драйверы с отсутствующими файлами требуют ручной проверки и не удаляются автоматически.");
        report.Notes.Add("Очистка реестра обычно не повышает FPS; отчёт показывает только найденные несоответствия и связанные ошибки.");

        SaveLastReport(report);
        return report;
    }

    public async Task<RegistryCleanupResult> CleanSelectedAsync(RegistryDiagnosticReport report, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var result = new RegistryCleanupResult();
        if (report == null) return result;
        var selected = report.Findings.Where(item => item.AutoFixAllowed && item.IsSelected && !item.IsResolved).ToList();
        if (selected.Count == 0)
        {
            result.Summary = "Нет выбранных записей для очистки.";
            return result;
        }

        string backupDirectory = Path.Combine(BackupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(backupDirectory);
        result.BackupDirectory = backupDirectory;
        report.LastBackupDirectory = backupDirectory;

        var manifest = new StringBuilder();
        manifest.AppendLine("HeroTweaker registry cleanup backup");
        manifest.AppendLine("Created: " + DateTime.Now.ToString("o"));
        manifest.AppendLine();

        int index = 0;
        foreach (var finding in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string backupFile = Path.Combine(backupDirectory, $"backup-{++index:D3}.reg");
            progress?.Report($"Резервная копия: {finding.Title}");
            try
            {
                if (!string.IsNullOrWhiteSpace(finding.Hive) && !string.IsNullOrWhiteSpace(finding.KeyPath))
                {
                    var exportArgs = new List<string> { "export", $"{finding.Hive}\\{finding.KeyPath}", backupFile, "/y" };
                    if (finding.Is32BitView) exportArgs.Add("/reg:32");
                    var (exitCode, error) = RunReg(exportArgs, cancellationToken);
                    if (exitCode != 0)
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? $"reg.exe export завершился с кодом {exitCode}." : error.Trim());
                }

                string change;
                if (string.Equals(finding.IssueType, "BrokenFilterValue", StringComparison.OrdinalIgnoreCase))
                    change = RemoveBrokenFilter(finding);
                else if (string.Equals(finding.IssueType, "OrphanedStartupEntry", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(finding.IssueType, "MissingDriver32", StringComparison.OrdinalIgnoreCase))
                    change = DeleteRegistryValue(finding);
                else
                    change = DeleteRegistryKey(finding);

                finding.IsResolved = true;
                finding.IsSelected = false;
                result.RemovedCount++;
                manifest.AppendLine($"- {finding.Title} | {finding.Hive}\\{finding.KeyPath} | {change}");
            }
            catch (Exception ex)
            {
                result.FailedCount++;
                result.Errors.Add($"{finding.Title}: {ex.Message}");
                manifest.AppendLine($"- FAILED {finding.Title}: {ex.Message}");
            }
        }

        string manifestPath = Path.Combine(backupDirectory, "manifest.txt");
        try { await File.WriteAllTextAsync(manifestPath, manifest.ToString(), new UTF8Encoding(false), cancellationToken); } catch { }

        if (result.RemovedCount > 0)
        {
            try
            {
                var record = new TransactionRecord
                {
                    TweakId = "registry_cleanup",
                    TweakName = "Диагностика и очистка реестра",
                    Category = "Реестр",
                    IsApplied = true,
                    Details = $"Удалено записей: {result.RemovedCount}. Резервная копия: {backupDirectory}"
                };
                await TransactionManager.CommitTransactionAsync(record);
            }
            catch { }
        }

        result.Summary = result.FailedCount == 0
            ? $"Очищено записей: {result.RemovedCount}. Резервная копия: {backupDirectory}"
            : $"Очищено записей: {result.RemovedCount}, ошибок: {result.FailedCount}. Резервная копия: {backupDirectory}";
        return result;
    }

    public async Task<string> RestoreBackupAsync(string? backupDirectory = null, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        string directory = backupDirectory ?? string.Empty;
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            if (!Directory.Exists(BackupRoot)) return "Резервные копии реестра не найдены.";
            directory = Directory.GetDirectories(BackupRoot).OrderByDescending(path => path).FirstOrDefault() ?? string.Empty;
        }
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return "Резервные копии реестра не найдены.";

        var files = Directory.GetFiles(directory, "backup-*.reg").OrderBy(path => path).ToList();
        if (files.Count == 0) return "В последней резервной копии нет .reg-файлов.";

        int failed = 0;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"Восстанавливаю: {Path.GetFileName(file)}");
            var (exitCode, _) = RunReg(new List<string> { "import", file }, cancellationToken);
            if (exitCode != 0) failed++;
        }
        string message = failed == 0
            ? $"Реестр восстановлен из копии: {files.Count} файлов ({directory})."
            : $"Восстановлено файлов: {files.Count - failed}, ошибок: {failed}.";
        try
        {
            await TransactionManager.CommitTransactionAsync(new TransactionRecord
            {
                TweakId = "registry_restore",
                TweakName = "Восстановление реестра из резервной копии",
                Category = "Реестр",
                IsApplied = true,
                Details = message
            });
        }
        catch { }
        return message;
    }

    public void SaveLastReport(RegistryDiagnosticReport report)
    {
        try
        {
            Directory.CreateDirectory(ReportDirectory);
            string path = Path.Combine(ReportDirectory, "last-report.json");
            File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        }
        catch { }
    }

    private static string DeleteRegistryKey(RegistryFinding finding)
    {
        var hive = string.Equals(finding.Hive, "HKCU", StringComparison.OrdinalIgnoreCase) ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
        var view = finding.Is32BitView ? RegistryView.Registry32 : RegistryView.Registry64;
        string keyPath = finding.KeyPath.TrimEnd('\\');
        int slash = keyPath.LastIndexOf('\\');
        if (slash <= 0) throw new InvalidOperationException("Не удалось определить родительский ключ.");
        string parentPath = keyPath[..slash];
        string leafName = keyPath[(slash + 1)..];
        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        using var parent = baseKey.OpenSubKey(parentPath, writable: true) ?? throw new InvalidOperationException("Родительский ключ не найден.");
        parent.DeleteSubKeyTree(leafName, throwOnMissingSubKey: false);
        return $"удалён ключ {leafName}";
    }

    private static string DeleteRegistryValue(RegistryFinding finding)
    {
        var hive = string.Equals(finding.Hive, "HKCU", StringComparison.OrdinalIgnoreCase) ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
        var view = finding.Is32BitView ? RegistryView.Registry32 : RegistryView.Registry64;
        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        using var key = baseKey.OpenSubKey(finding.KeyPath, writable: true) ?? throw new InvalidOperationException("Ключ реестра не найден.");
        key.DeleteValue(finding.ValueName, throwOnMissingValue: true);
        return $"удалено значение {finding.ValueName}";
    }

    private static string RemoveBrokenFilter(RegistryFinding finding)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(finding.KeyPath, writable: true) ?? throw new InvalidOperationException("Ключ класса драйвера не найден.");
        var raw = key.GetValue(finding.ValueName);
        var values = raw switch
        {
            string[] array => array.ToList(),
            string text when !string.IsNullOrWhiteSpace(text) => text.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList(),
            _ => new List<string>()
        };
        int removed = values.RemoveAll(value => string.Equals(value, finding.TargetFilter, StringComparison.OrdinalIgnoreCase));
        if (removed == 0) throw new InvalidOperationException("Фильтр уже отсутствует в значении.");
        if (values.Count == 0) key.DeleteValue(finding.ValueName, throwOnMissingValue: false);
        else key.SetValue(finding.ValueName, values.ToArray(), RegistryValueKind.MultiString);
        return $"удалён фильтр {finding.TargetFilter} из {finding.ValueName}";
    }

    private static (int ExitCode, string Error) RunReg(IEnumerable<string> args, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "reg.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить reg.exe.");
        string error = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(30000)) { try { process.Kill(true); } catch { } return (-1, "reg.exe не завершился вовремя."); }
        cancellationToken.ThrowIfCancellationRequested();
        return (process.ExitCode, error);
    }

    private static async Task<(List<SystemLogEvent> Events, string Error)> ReadSystemEventsAsync(int days, CancellationToken cancellationToken)
    {
        string error = string.Empty;
        var result = new List<SystemLogEvent>();
        try
        {
            string wevtutil = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wevtutil.exe");
            if (!File.Exists(wevtutil))
            {
                error = "wevtutil.exe не найден.";
                return (result, error);
            }
            long milliseconds = (long)TimeSpan.FromDays(days).TotalMilliseconds;
            string query = $"*[System[TimeCreated[timediff(@SystemTime) <= {milliseconds}] and (EventID=1001 or EventID=41 or EventID=6008 or EventID=7000 or EventID=7001 or EventID=7026 or EventID=7031 or EventID=7034)]]";
            var psi = new ProcessStartInfo
            {
                FileName = wevtutil,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("qe");
            psi.ArgumentList.Add("System");
            psi.ArgumentList.Add("/f:xml");
            psi.ArgumentList.Add("/rd:true");
            psi.ArgumentList.Add("/c:1500");
            psi.ArgumentList.Add("/q:" + query);
            using var process = Process.Start(psi);
            if (process == null)
            {
                error = "Не удалось запустить wevtutil.exe.";
                return (result, error);
            }
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            string xml = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                error = $"wevtutil.exe завершился с кодом {process.ExitCode}." + (string.IsNullOrWhiteSpace(stderr) ? string.Empty : " " + stderr.Trim());
                return (result, error);
            }
            if (string.IsNullOrWhiteSpace(xml)) return (result, error);
            string cleaned = Regex.Replace(xml, @"^\s*<\?xml[^>]*\?>", string.Empty, RegexOptions.IgnoreCase);
            var doc = XDocument.Parse("<Events>" + cleaned + "</Events>");
            foreach (var ev in doc.Descendants().Where(el => el.Name.LocalName == "Event"))
            {
                var system = ev.Elements().FirstOrDefault(el => el.Name.LocalName == "System");
                if (system == null) continue;
                int id = 0;
                int.TryParse(system.Elements().FirstOrDefault(el => el.Name.LocalName == "EventID")?.Value, out id);
                if (id is not (1001 or 41 or 6008 or 7000 or 7001 or 7026 or 7031 or 7034)) continue;
                var timeEl = system.Elements().FirstOrDefault(el => el.Name.LocalName == "TimeCreated");
                DateTime time = DateTime.Now;
                if (DateTime.TryParse(timeEl?.Attribute("SystemTime")?.Value, out var parsed)) time = parsed.ToLocalTime();
                string provider = system.Elements().FirstOrDefault(el => el.Name.LocalName == "Provider")?.Attribute("Name")?.Value ?? string.Empty;
                var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                int paramIndex = 0;
                foreach (var dataEl in ev.Descendants().Where(el => el.Name.LocalName == "Data"))
                {
                    string name = dataEl.Attribute("Name")?.Value ?? $"param{++paramIndex}";
                    data[name] = dataEl.Value;
                }
                result.Add(new SystemLogEvent(time, id, provider, data));
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        return (result, error);
    }

    private static List<WerCrashInfo> ReadWerReports()
    {
        var reports = new List<WerCrashInfo>();
        string[] roots =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows", "WER", "ReportArchive"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows", "WER", "ReportQueue")
        };
        int examined = 0;
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*.wer", SearchOption.AllDirectories).Take(400))
                {
                    if (++examined > 600) break;
                    try
                    {
                        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var line in File.ReadLines(file))
                        {
                            int eq = line.IndexOf('=');
                            if (eq <= 0) continue;
                            values[line[..eq].Trim()] = line[(eq + 1)..].Trim();
                        }
                        bool isBlueScreen = values.TryGetValue("EventType", out var eventType) && eventType.Contains("BlueScreen", StringComparison.OrdinalIgnoreCase);
                        string? rawCode = values.TryGetValue("Sig[0].Value", out var sig) ? sig : values.TryGetValue("BugcheckCode", out var bug) ? bug : null;
                        int? code = ParseCode(rawCode);
                        if (!isBlueScreen && code == null) continue;
                        DateTime time = File.GetLastWriteTime(file);
                        string summary = code.HasValue ? $"Отчёт WER: BSOD 0x{code.Value:X}" : "Отчёт WER: синий экран";
                        reports.Add(new WerCrashInfo(time, Path.GetFileName(Path.GetDirectoryName(file) ?? file), code, summary));
                    }
                    catch { }
                }
            }
            catch { }
        }
        return reports;
    }

    private static void ScanUninstallEntries(List<RegistryFinding> findings)
    {
        foreach (var hiveInfo in new[] { (RegistryHive.LocalMachine, "HKLM"), (RegistryHive.CurrentUser, "HKCU") })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                string path = view == RegistryView.Registry32
                    ? @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                    : @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hiveInfo.Item1, view);
                    using var root = baseKey.OpenSubKey(path);
                    if (root == null) continue;
                    foreach (var subName in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var sub = root.OpenSubKey(subName);
                            if (sub == null) continue;
                            string displayName = sub.GetValue("DisplayName")?.ToString() ?? string.Empty;
                            string command = sub.GetValue("UninstallString")?.ToString() ?? sub.GetValue("QuietUninstallString")?.ToString() ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(command)) continue;
                            string exePath = ExtractExecutablePath(command);
                            if (string.IsNullOrWhiteSpace(exePath) || IsSystemInstallerCommand(exePath)) continue;
                            if (File.Exists(Environment.ExpandEnvironmentVariables(exePath))) continue;
                            findings.Add(new RegistryFinding
                            {
                                Group = "Устаревшие записи удаления программ",
                                Title = $"Устаревшая запись удаления: {displayName}",
                                Description = $"Программа, вероятно, уже удалена: указанный в записи удаления файл не найден ({exePath}).",
                                IssueType = "OrphanedUninstallEntry",
                                Risk = "Safe",
                                Confidence = "Высокая",
                                Hive = hiveInfo.Item2,
                                KeyPath = path + "\\" + subName,
                                ValueName = "UninstallString",
                                SuggestedAction = "Удалить запись с предварительной резервной копией.",
                                ActionLabel = "Удалить запись",
                                AutoFixAllowed = true,
                                Is32BitView = view == RegistryView.Registry32,
                                Evidence = { new RegistryEvidence { Source = "Реестр", Timestamp = DateTime.Now, Summary = $"Файл не найден: {exePath}", Details = $"Команда: {command}" } }
                            });
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }
    }

    private static void ScanAppPaths(List<RegistryFinding> findings)
    {
        foreach (var hiveInfo in new[] { (RegistryHive.LocalMachine, "HKLM"), (RegistryHive.CurrentUser, "HKCU") })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                string path = view == RegistryView.Registry32
                    ? @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths"
                    : @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths";
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hiveInfo.Item1, view);
                    using var root = baseKey.OpenSubKey(path);
                    if (root == null) continue;
                    foreach (var subName in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var sub = root.OpenSubKey(subName);
                            string rawPath = sub?.GetValue("")?.ToString() ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(rawPath)) continue;
                            string exePath = ExtractExecutablePath(rawPath);
                            if (string.IsNullOrWhiteSpace(exePath) || File.Exists(Environment.ExpandEnvironmentVariables(exePath))) continue;
                            findings.Add(new RegistryFinding
                            {
                                Group = "Устаревшие App Paths",
                                Title = $"App Paths указывает на отсутствующий файл: {subName}",
                                Description = $"Запись запуска приложения ссылается на отсутствующий файл ({exePath}).",
                                IssueType = "OrphanedAppPath",
                                Risk = "Safe",
                                Confidence = "Высокая",
                                Hive = hiveInfo.Item2,
                                KeyPath = path + "\\" + subName,
                                ValueName = "(Default)",
                                SuggestedAction = "Удалить устаревшую запись с резервной копией.",
                                ActionLabel = "Удалить запись",
                                AutoFixAllowed = true,
                                Is32BitView = view == RegistryView.Registry32,
                                Evidence = { new RegistryEvidence { Source = "Реестр", Timestamp = DateTime.Now, Summary = $"Файл не найден: {exePath}" } }
                            });
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }
    }

    private static void ScanServices(List<RegistryFinding> findings, Dictionary<string, RegistryFinding> serviceMap)
    {
        bool defenderDisabled = IsWindowsDefenderDisabled();
        try
        {
            using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (services == null) return;
            foreach (var name in services.GetSubKeyNames())
            {
                try
                {
                    using var key = services.OpenSubKey(name);
                    if (key == null) continue;
                    int startMode = key.GetValue("Start") is int startValue ? startValue : 3;
                    string displayName = key.GetValue("DisplayName")?.ToString() ?? string.Empty;

                    void RegisterServiceFinding(RegistryFinding finding)
                    {
                        findings.Add(finding);
                        serviceMap[name] = finding;
                        if (!string.IsNullOrWhiteSpace(displayName) && !serviceMap.ContainsKey(displayName))
                            serviceMap[displayName] = finding;
                    }

                    string raw = key.GetValue("ImagePath")?.ToString() ?? string.Empty;
                    RegistryFinding? imageFinding = null;
                    if (!string.IsNullOrWhiteSpace(raw))
                    {
                        string? resolved = ResolveImagePath(raw);
                        if (resolved != null && !File.Exists(resolved) &&
                            !(defenderDisabled && IsWindowsDefenderService(name, raw, resolved)))
                        {
                            bool autoFixAllowed = startMode >= 2;
                            bool isTempDriver = IsTemporaryPath(resolved);
                            var finding = new RegistryFinding
                            {
                                Group = isTempDriver ? "Остаточные службы временных драйверов" : "Службы и драйверы с отсутствующим файлом",
                                Title = isTempDriver
                                    ? $"Остаточная служба {name}: временный файл удалён"
                                    : $"Служба/драйвер {name}: файл не найден",
                                Description = isTempDriver
                                    ? $"Служба указывает на удалённый временный файл ({resolved}). Обычно такая запись остаётся после аварийного завершения программы (например, HWiNFO) и её можно удалить."
                                    : $"В параметре ImagePath указан отсутствующий файл ({resolved}). Это может быть причиной ошибок загрузки драйвера или службы.",
                                IssueType = "MissingServiceBinary",
                                Risk = isTempDriver ? "Safe" : "Advanced",
                                Confidence = isTempDriver ? "Высокая" : "Средняя",
                                Hive = "HKLM",
                                KeyPath = @"SYSTEM\CurrentControlSet\Services\" + name,
                                ValueName = "ImagePath",
                                SuggestedAction = autoFixAllowed
                                    ? "Удалить запись службы из реестра с предварительной резервной копией."
                                    : "Служба с загрузочным запуском: проверьте драйвер/службу и переустановите её. Автоматическое удаление не выполняется.",
                                ActionLabel = autoFixAllowed ? "Удалить службу" : "Только проверка",
                                AutoFixAllowed = autoFixAllowed,
                                Evidence = { new RegistryEvidence { Source = "Реестр", Timestamp = DateTime.Now, Summary = $"ImagePath: {raw}", Details = $"Ожидаемый файл: {resolved}; режим запуска (Start): {startMode}" } }
                            };
                            RegisterServiceFinding(finding);
                            imageFinding = finding;
                            string fileStem = Path.GetFileNameWithoutExtension(resolved);
                            if (!string.IsNullOrWhiteSpace(fileStem) && !serviceMap.ContainsKey(fileStem)) serviceMap[fileStem] = finding;
                        }
                    }

                    using var parameters = key.OpenSubKey("Parameters");
                    string serviceDllRaw = parameters?.GetValue("ServiceDll")?.ToString() ?? string.Empty;
                    if (imageFinding == null && !string.IsNullOrWhiteSpace(serviceDllRaw))
                    {
                        string? serviceDll = ResolveImagePath(serviceDllRaw);
                        if (serviceDll != null && !File.Exists(serviceDll) &&
                            !(defenderDisabled && IsWindowsDefenderService(name, serviceDllRaw, serviceDll)))
                        {
                            bool autoFixAllowed = startMode >= 2;
                            var finding = new RegistryFinding
                            {
                                Group = "Службы и драйверы с отсутствующим файлом",
                                Title = $"Служба {name}: ServiceDll не найден",
                                Description = $"В параметре ServiceDll указан отсутствующий файл ({serviceDll}). Это может быть причиной ошибок загрузки службы.",
                                IssueType = "MissingServiceDll",
                                Risk = "Advanced",
                                Confidence = "Высокая",
                                Hive = "HKLM",
                                KeyPath = @"SYSTEM\CurrentControlSet\Services\" + name,
                                ValueName = @"Parameters\ServiceDll",
                                SuggestedAction = autoFixAllowed
                                    ? "Удалить запись службы из реестра с предварительной резервной копией."
                                    : "Служба с загрузочным запуском: проверьте драйвер/службу и переустановите её. Автоматическое удаление не выполняется.",
                                ActionLabel = autoFixAllowed ? "Удалить службу" : "Только проверка",
                                AutoFixAllowed = autoFixAllowed,
                                Evidence = { new RegistryEvidence { Source = "Реестр", Timestamp = DateTime.Now, Summary = $"ServiceDll: {serviceDllRaw}", Details = $"Ожидаемый файл: {serviceDll}; режим запуска (Start): {startMode}" } }
                            };
                            RegisterServiceFinding(finding);
                        }
                    }

                    if (startMode != 4 && !(defenderDisabled && IsWindowsDefenderService(name, null, null)))
                    {
                        var dependencies = key.GetValue("DependOnService") switch
                        {
                            string[] array => array,
                            string text when !string.IsNullOrWhiteSpace(text) => new[] { text },
                            _ => Array.Empty<string>()
                        };
                        foreach (var dependency in dependencies.Where(dep => !string.IsNullOrWhiteSpace(dep)).Distinct(StringComparer.OrdinalIgnoreCase))
                        {
                            using var dependencyKey = services.OpenSubKey(dependency);
                            if (dependencyKey != null) continue;
                            var finding = new RegistryFinding
                            {
                                Group = "Службы с отсутствующими зависимостями",
                                Title = $"Служба {name}: зависимость {dependency} не найдена",
                                Description = $"Служба {name} зависит от службы {dependency}, но её нет в разделе Services. Служба может не запускаться или завершаться с ошибкой.",
                                IssueType = "MissingServiceDependency",
                                Risk = "Advanced",
                                Confidence = "Средняя",
                                Hive = "HKLM",
                                KeyPath = @"SYSTEM\CurrentControlSet\Services\" + name,
                                ValueName = "DependOnService",
                                SuggestedAction = "Проверьте службу и переустановите компонент, которому она принадлежит. Автоматическое удаление не выполняется.",
                                ActionLabel = "Только проверка",
                                AutoFixAllowed = false,
                                Evidence = { new RegistryEvidence { Source = "Реестр", Timestamp = DateTime.Now, Summary = $"DependOnService содержит отсутствующую службу {dependency}" } }
                            };
                            findings.Add(finding);
                            if (!serviceMap.ContainsKey(name)) serviceMap[name] = finding;
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private static bool IsWindowsDefenderDisabled()
    {
        try
        {
            using var policy = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows Defender");
            if (policy?.GetValue("DisableAntiSpyware") is int disable && disable == 1) return true;
            using var winDefend = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\WinDefend");
            return winDefend == null;
        }
        catch { return false; }
    }

    private static bool IsWindowsDefenderService(string serviceName, string? rawPath, string? resolvedPath)
    {
        if (serviceName.Equals("MDCoreSvc", StringComparison.OrdinalIgnoreCase) ||
            serviceName.Equals("WinDefend", StringComparison.OrdinalIgnoreCase) ||
            serviceName.Equals("WdNisSvc", StringComparison.OrdinalIgnoreCase) ||
            serviceName.Equals("WdFilter", StringComparison.OrdinalIgnoreCase) ||
            serviceName.Equals("WdBoot", StringComparison.OrdinalIgnoreCase) ||
            serviceName.Equals("WdNisDrv", StringComparison.OrdinalIgnoreCase) ||
            serviceName.Equals("Sense", StringComparison.OrdinalIgnoreCase))
            return true;
        string combined = (rawPath ?? string.Empty) + "|" + (resolvedPath ?? string.Empty);
        return combined.Contains(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase)
            || combined.Contains(@"\Microsoft\Windows Defender\", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("MpDefenderCoreService", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTemporaryPath(string path)
    {
        try
        {
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            string full = Path.GetFullPath(path);
            return full.StartsWith(temp + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static void ScanComRegistrations(List<RegistryFinding> findings)
    {
        var roots = new[]
        {
            (Hive: RegistryHive.LocalMachine, Label: "HKLM", Path: @"SOFTWARE\Classes\CLSID"),
            (Hive: RegistryHive.LocalMachine, Label: "HKLM", Path: @"SOFTWARE\WOW6432Node\Classes\CLSID"),
            (Hive: RegistryHive.CurrentUser, Label: "HKCU", Path: @"Software\Classes\CLSID")
        };
        foreach (var root in roots)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(root.Hive, RegistryView.Registry64);
                using var clsidRoot = baseKey.OpenSubKey(root.Path);
                if (clsidRoot == null) continue;
                foreach (var clsid in clsidRoot.GetSubKeyNames())
                {
                    try
                    {
                        using var clsidKey = clsidRoot.OpenSubKey(clsid);
                        if (clsidKey == null) continue;
                        foreach (var serverKeyName in new[] { "InprocServer32", "LocalServer32" })
                        {
                            using var serverKey = clsidKey.OpenSubKey(serverKeyName);
                            if (serverKey == null) continue;
                            string raw = serverKey.GetValue(string.Empty)?.ToString() ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(raw)) continue;
                            string candidate = serverKeyName == "LocalServer32" ? ExtractExecutablePath(raw) : raw;
                            if (string.IsNullOrWhiteSpace(candidate)) continue;
                            string? resolved = ResolveImagePath(candidate);
                            if (resolved == null || File.Exists(resolved)) continue;
                            findings.Add(new RegistryFinding
                            {
                                Group = "COM-регистрации с отсутствующими файлами",
                                Title = $"CLSID {clsid}: не найден {serverKeyName}",
                                Description = $"Зарегистрирован COM-сервер, но указанный файл отсутствует ({resolved}). Программа, использующая этот компонент, может падать или не запускаться.",
                                IssueType = "MissingComServer",
                                Risk = "Advanced",
                                Confidence = "Высокая",
                                Hive = root.Label,
                                KeyPath = root.Path + "\\" + clsid + "\\" + serverKeyName,
                                ValueName = "(Default)",
                                SuggestedAction = "Удалить запись о COM-сервере с предварительной резервной копией или переустановить приложение.",
                                ActionLabel = "Удалить запись",
                                AutoFixAllowed = true,
                                Evidence = { new RegistryEvidence { Source = "Реестр", Timestamp = DateTime.Now, Summary = raw, Details = $"Ожидаемый файл: {resolved}" } }
                            });
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    private static void ScanStartupEntries(List<RegistryFinding> findings)
    {
        var roots = new[]
        {
            (Hive: RegistryHive.LocalMachine, Label: "HKLM", Path: @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
            (Hive: RegistryHive.LocalMachine, Label: "HKLM", Path: @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce"),
            (Hive: RegistryHive.LocalMachine, Label: "HKLM", Path: @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"),
            (Hive: RegistryHive.LocalMachine, Label: "HKLM", Path: @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce"),
            (Hive: RegistryHive.CurrentUser, Label: "HKCU", Path: @"Software\Microsoft\Windows\CurrentVersion\Run"),
            (Hive: RegistryHive.CurrentUser, Label: "HKCU", Path: @"Software\Microsoft\Windows\CurrentVersion\RunOnce"),
            (Hive: RegistryHive.LocalMachine, Label: "HKLM", Path: @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer\Run"),
            (Hive: RegistryHive.CurrentUser, Label: "HKCU", Path: @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer\Run")
        };
        foreach (var root in roots)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(root.Hive, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(root.Path);
                if (key == null) continue;
                foreach (var valueName in key.GetValueNames())
                {
                    try
                    {
                        if (string.IsNullOrWhiteSpace(valueName)) continue;
                        string command = key.GetValue(valueName)?.ToString() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(command)) continue;
                        string exePath = Environment.ExpandEnvironmentVariables(ExtractExecutablePath(command));
                        if (string.IsNullOrWhiteSpace(exePath) || exePath.Contains('%')) continue;
                        string? resolved = ResolveImagePath(exePath);
                        if (resolved == null || File.Exists(resolved)) continue;
                        findings.Add(new RegistryFinding
                        {
                            Group = "Автозагрузка с отсутствующим файлом",
                            Title = $"Автозагрузка «{valueName}»: файл не найден",
                            Description = $"Запись автозагрузки ссылается на отсутствующий файл ({resolved}). Программа не запускается при входе в Windows, а запись остаётся в реестре.",
                            IssueType = "OrphanedStartupEntry",
                            Risk = "Safe",
                            Confidence = "Высокая",
                            Hive = root.Label,
                            KeyPath = root.Path,
                            ValueName = valueName,
                            SuggestedAction = "Удалить запись автозагрузки с предварительной резервной копией.",
                            ActionLabel = "Удалить запись",
                            AutoFixAllowed = true,
                            Evidence = { new RegistryEvidence { Source = "Реестр", Timestamp = DateTime.Now, Summary = $"Команда: {command}", Details = $"Файл не найден: {resolved}" } }
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    private static void ScanDrivers32(List<RegistryFinding> findings)
    {
        var roots = new[]
        {
            (Hive: RegistryHive.LocalMachine, Label: "HKLM", Path: @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Drivers32"),
            (Hive: RegistryHive.LocalMachine, Label: "HKLM", Path: @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Drivers32")
        };
        foreach (var root in roots)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(root.Hive, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(root.Path);
                if (key == null) continue;
                foreach (var valueName in key.GetValueNames())
                {
                    try
                    {
                        string raw = key.GetValue(valueName)?.ToString() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(raw)) continue;
                        string? resolved = ResolveImagePath(raw);
                        if (resolved == null || File.Exists(resolved)) continue;
                        findings.Add(new RegistryFinding
                        {
                            Group = "Drivers32 с отсутствующими DLL",
                            Title = $"Drivers32 «{valueName}»: файл {Path.GetFileName(resolved)} не найден",
                            Description = $"Значение {valueName} ссылается на отсутствующую библиотеку ({resolved}). Кодек или мультимедиа-драйвер может работать с ошибками.",
                            IssueType = "MissingDriver32",
                            Risk = "Advanced",
                            Confidence = "Средняя",
                            Hive = root.Label,
                            KeyPath = root.Path,
                            ValueName = valueName,
                            SuggestedAction = "Удалить устаревшую запись с резервной копией или переустановить драйвер.",
                            ActionLabel = "Удалить запись",
                            AutoFixAllowed = true,
                            Evidence = { new RegistryEvidence { Source = "Реестр", Timestamp = DateTime.Now, Summary = $"Drivers32: {raw}", Details = $"Ожидаемый файл: {resolved}" } }
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    private static void ScanClassFilters(List<RegistryFinding> findings)
    {
        try
        {
            using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            using var classes = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class");
            if (classes == null || services == null) return;
            foreach (var className in classes.GetSubKeyNames())
            {
                try
                {
                    using var classKey = classes.OpenSubKey(className);
                    if (classKey == null) continue;
                    foreach (var valueName in new[] { "UpperFilters", "LowerFilters" })
                    {
                        var raw = classKey.GetValue(valueName);
                        var filters = raw switch
                        {
                            string[] array => array,
                            string text when !string.IsNullOrWhiteSpace(text) => text.Split('\0', StringSplitOptions.RemoveEmptyEntries),
                            _ => Array.Empty<string>()
                        };
                        foreach (var filter in filters.Where(filter => !string.IsNullOrWhiteSpace(filter)))
                        {
                            using var serviceKey = services.OpenSubKey(filter);
                            if (serviceKey != null) continue;
                            findings.Add(new RegistryFinding
                            {
                                Group = "Битые фильтры драйверов",
                                Title = $"Класс {className}: фильтр {filter} отсутствует",
                                Description = $"В {valueName} указан фильтр драйвера {filter}, но соответствующая служба в реестре не найдена. Это может вызывать ошибки устройства или загрузки драйвера.",
                                IssueType = "BrokenFilterValue",
                                Risk = "Advanced",
                                Confidence = "Высокая",
                                Hive = "HKLM",
                                KeyPath = @"SYSTEM\CurrentControlSet\Control\Class\" + className,
                                ValueName = valueName,
                                TargetFilter = filter,
                                SuggestedAction = "Удалить отсутствующий фильтр из значения с резервной копией ключа класса.",
                                ActionLabel = "Удалить из фильтров",
                                AutoFixAllowed = true,
                                Evidence = { new RegistryEvidence { Source = "Реестр", Timestamp = DateTime.Now, Summary = $"{valueName} содержит отсутствующую службу {filter}" } }
                            });
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private static void CorrelateEventsAndWer(List<SystemLogEvent> events, List<WerCrashInfo> werReports, List<RegistryFinding> findings, Dictionary<string, RegistryFinding> serviceMap, List<string> notes)
    {
        var bugCheckEvidence = new Dictionary<int, List<RegistryEvidence>>();
        var linkedServiceEvents = new Dictionary<(RegistryFinding Finding, int EventId), (int Count, DateTime Latest, string Service, string Details)>();
        int unlinkedServiceErrors = 0;
        bool defenderDisabled = IsWindowsDefenderDisabled();

        foreach (var ev in events)
        {
            if (ev.EventId == 1001)
            {
                bool looksLikeBugcheck = ev.Provider.Contains("SystemErrorReporting", StringComparison.OrdinalIgnoreCase)
                    || ev.Data.Keys.Any(key => key.Contains("bugcheck", StringComparison.OrdinalIgnoreCase));
                if (!looksLikeBugcheck) continue;
                int? code = ExtractBugCheckCode(ev.Data);
                if (code.HasValue && code.Value != 0)
                {
                    if (!bugCheckEvidence.ContainsKey(code.Value)) bugCheckEvidence[code.Value] = new();
                    bugCheckEvidence[code.Value].Add(new RegistryEvidence
                    {
                        Source = "Журнал System",
                        Timestamp = ev.Time,
                        EventId = "1001",
                        Summary = $"Зафиксирован BugCheck 0x{code.Value:X}",
                        Details = string.Join("; ", ev.Data.Take(6).Select(pair => $"{pair.Key}={pair.Value}"))
                    });
                }
                continue;
            }

            if (ev.EventId == 41)
            {
                if (!ev.Provider.Contains("Kernel-Power", StringComparison.OrdinalIgnoreCase)) continue;
                string rawCode = ev.Data.FirstOrDefault(pair => pair.Key.Equals("BugcheckCode", StringComparison.OrdinalIgnoreCase)).Value ?? string.Empty;
                int? code = ParseCode(rawCode);
                if (code.HasValue && code.Value != 0)
                {
                    if (!bugCheckEvidence.ContainsKey(code.Value)) bugCheckEvidence[code.Value] = new();
                    bugCheckEvidence[code.Value].Add(new RegistryEvidence
                    {
                        Source = "Журнал System",
                        Timestamp = ev.Time,
                        EventId = "41",
                        Summary = $"Зафиксирован BugCheck 0x{code.Value:X} (Kernel-Power)",
                        Details = $"BugcheckCode={rawCode}"
                    });
                }
                continue;
            }

            if (ev.EventId is 7000 or 7001 or 7026 or 7031 or 7034)
            {
                if (!ev.Provider.Contains("Service Control Manager", StringComparison.OrdinalIgnoreCase)) continue;

                if (ev.EventId == 7026)
                {
                    if (!ev.Data.TryGetValue("param1", out var driverList) || string.IsNullOrWhiteSpace(driverList)) continue;
                    var drivers = driverList.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(item => item.Trim())
                        .Where(item => !string.IsNullOrWhiteSpace(item))
                        .Distinct(StringComparer.OrdinalIgnoreCase);
                    foreach (var driver in drivers)
                    {
                        if (defenderDisabled && IsWindowsDefenderService(driver, null, null)) continue;
                        if (!serviceMap.TryGetValue(driver, out var linkedDriver)) continue;
                        AddLinkedServiceEvidence(linkedDriver, 7026, ev.Time, $"Драйвер {driver} не загрузился при старте системы (Event ID 7026)", $"Список драйверов: {string.Join(", ", drivers)}");
                    }
                    continue;
                }

                string service = ExtractServiceName(ev.Data);
                if (string.IsNullOrWhiteSpace(service) || service.Length < 2 || service.All(char.IsDigit)) continue;
                if (IsPerUserServiceInstance(service)) continue;
                if (defenderDisabled && IsWindowsDefenderService(service, null, null)) continue;

                if (serviceMap.TryGetValue(service, out var linked))
                {
                    var key = (linked, ev.EventId);
                    if (!linkedServiceEvents.TryGetValue(key, out var aggregate))
                        aggregate = (0, ev.Time, service, string.Empty);
                    aggregate.Count++;
                    if (ev.Time >= aggregate.Latest)
                    {
                        aggregate.Latest = ev.Time;
                        aggregate.Details = string.Join("; ", ev.Data.Take(5).Select(pair => $"{pair.Key}={pair.Value}"));
                    }
                    linkedServiceEvents[key] = aggregate;
                }
                else
                {
                    unlinkedServiceErrors++;
                }
            }
        }

        foreach (var pair in linkedServiceEvents)
        {
            var (linked, eventId) = pair.Key;
            var aggregate = pair.Value;
            linked.Evidence.Add(new RegistryEvidence
            {
                Source = "Журнал System",
                Timestamp = aggregate.Latest,
                EventId = eventId.ToString(),
                Summary = $"Ошибка службы/драйвера {aggregate.Service} (Event ID {eventId}) · событий: {aggregate.Count}",
                Details = aggregate.Details
            });
            linked.Confidence = "Высокая";
            if (!linked.Description.Contains("подтверждено журналом", StringComparison.OrdinalIgnoreCase))
                linked.Description += " Найдена запись в журнале System, связанная с этой службой.";
        }

        foreach (var wer in werReports)
        {
            if (!wer.BugCheckCode.HasValue) continue;
            int code = wer.BugCheckCode.Value;
            if (!bugCheckEvidence.ContainsKey(code)) bugCheckEvidence[code] = new();
            bugCheckEvidence[code].Add(new RegistryEvidence
            {
                Source = "WER",
                Timestamp = wer.Time,
                Summary = wer.Summary,
                Details = $"Файл отчёта: {wer.FileName}"
            });
        }

        foreach (var pair in bugCheckEvidence)
        {
            int code = pair.Key;
            bool isRegistryCode = RegistryBugCheckCodes.Contains(code);
            findings.Add(new RegistryFinding
            {
                Group = isRegistryCode ? "BSOD, связанные с реестром" : "Недавние BSOD в журнале",
                Title = isRegistryCode ? $"BSOD 0x{code:X}: возможная ошибка реестра" : $"Зафиксирован BSOD 0x{code:X}",
                Description = isRegistryCode
                    ? "Код BugCheck указывает на ошибку реестра или его конфигурации. Автоматическая очистка не выполняется: проверьте исправность диска и памяти, резервные копии и журнал."
                    : "В журнале или отчёте WER зафиксирован синий экран. Его причина может быть не связана с реестром — проверьте драйверы, охлаждение, питание и диск.",
                IssueType = isRegistryCode ? "RegistryRelatedBugCheck" : "RecentBlueScreen",
                Risk = "Advanced",
                Confidence = isRegistryCode ? "Высокая" : "Информация",
                SuggestedAction = "Автоочистка не выполняется. Используйте отчёт как доказательство при диагностике.",
                ActionLabel = "Только информация",
                AutoFixAllowed = false,
                Evidence = pair.Value.Take(8).ToList()
            });
        }

        if (unlinkedServiceErrors > 0)
            notes.Add($"В журнале System найдено событий об ошибках служб без подтверждённой ошибки реестра: {unlinkedServiceErrors}. Они не выведены отдельными находками, чтобы не создавать шум.");
    }

    private static void AddLinkedServiceEvidence(RegistryFinding linked, int eventId, DateTime time, string summary, string details)
    {
        if (linked.Evidence.Any(item => item.EventId == eventId.ToString() && string.Equals(item.Summary, summary, StringComparison.OrdinalIgnoreCase))) return;
        linked.Evidence.Add(new RegistryEvidence
        {
            Source = "Журнал System",
            Timestamp = time,
            EventId = eventId.ToString(),
            Summary = summary,
            Details = details
        });
        linked.Confidence = "Высокая";
        if (!linked.Description.Contains("подтверждено журналом", StringComparison.OrdinalIgnoreCase))
            linked.Description += " Найдена запись в журнале System, связанная с этой службой.";
    }

    private static bool IsPerUserServiceInstance(string serviceName) =>
        Regex.IsMatch(serviceName, @"_[0-9a-fA-F]{5,8}$", RegexOptions.CultureInvariant);

    private static int? ExtractBugCheckCode(Dictionary<string, string> data)
    {
        foreach (var pair in data)
        {
            if (pair.Key.Contains("bugcheck", StringComparison.OrdinalIgnoreCase))
            {
                var code = ParseCode(pair.Value);
                if (code.HasValue) return code;
            }
        }
        foreach (var key in new[] { "param1", "param2" })
        {
            if (data.TryGetValue(key, out var value))
            {
                var code = ParseCode(value);
                if (code.HasValue) return code;
            }
        }
        return null;
    }

    private static string ExtractServiceName(Dictionary<string, string> data)
    {
        foreach (var key in new[] { "param1", "serviceName", "ServiceName", "service", "name" })
        {
            if (data.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                string cleaned = value.Trim().Trim('"').TrimEnd('\0').Trim();
                if (cleaned.Contains('\n') || cleaned.Contains('\r')) return string.Empty;
                return cleaned;
            }
        }
        return string.Empty;
    }

    private static int? ParseCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string text = raw.Trim();
        var hexMatch = Regex.Match(text, @"0x([0-9a-fA-F]{1,8})");
        if (hexMatch.Success && int.TryParse(hexMatch.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        if (int.TryParse(text, out var dec)) return dec;
        return null;
    }

    private static string? ResolveImagePath(string raw)
    {
        string text = raw.Trim();
        if (text.StartsWith("\""))
        {
            int end = text.IndexOf('"', 1);
            if (end > 1) text = text[1..end];
        }
        else
        {
            int exeIndex = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            int sysIndex = text.IndexOf(".sys", StringComparison.OrdinalIgnoreCase);
            int cut = exeIndex >= 0 ? exeIndex + 4 : sysIndex >= 0 ? sysIndex + 4 : -1;
            if (cut > 0) text = text[..cut];
            int space = text.IndexOf(' ');
            if (space > 0 && cut <= 0) text = text[..space];
        }
        text = Environment.ExpandEnvironmentVariables(text).Trim();
        if (text.Contains('%') || string.IsNullOrWhiteSpace(text)) return null;
        if (text.StartsWith(@"\??\", StringComparison.OrdinalIgnoreCase)) text = text[4..];
        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (text.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
            return Path.Combine(windowsDir, text[@"\SystemRoot\".Length..]);
        if (text.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith(@"SysWOW64\", StringComparison.OrdinalIgnoreCase))
            return Path.Combine(windowsDir, text);
        if (!Path.IsPathRooted(text))
        {
            string candidate32 = Path.Combine(windowsDir, "System32", text);
            if (File.Exists(candidate32)) return candidate32;
            string candidateWow = Path.Combine(windowsDir, "SysWOW64", text);
            if (File.Exists(candidateWow)) return candidateWow;
            string driverCandidate = Path.Combine(windowsDir, "System32", "drivers", text);
            if (File.Exists(driverCandidate)) return driverCandidate;
            return candidate32;
        }
        return text;
    }

    private static string ExtractExecutablePath(string command)
    {
        string text = command.Trim();
        if (text.StartsWith("\""))
        {
            int end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : string.Empty;
        }
        int exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0) return text[..(exe + 4)].Trim();
        int msi = text.IndexOf(".msi", StringComparison.OrdinalIgnoreCase);
        if (msi > 0) return text[..(msi + 4)].Trim();
        int space = text.IndexOf(' ');
        return space > 0 ? text[..space] : text;
    }

    private static bool IsSystemInstallerCommand(string exePath)
    {
        string name = Path.GetFileName(exePath).ToLowerInvariant();
        return name is "msiexec.exe" or "rundll32.exe" or "cmd.exe" or "powershell.exe";
    }
}
