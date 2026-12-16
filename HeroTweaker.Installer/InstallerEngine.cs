using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace HeroTweaker.Installer
{
    public sealed class InstallerEngine
    {
        private readonly InstallerMetadata _metadata;
        private readonly InstallerLog _log;

        public InstallerEngine(InstallerMetadata metadata, InstallerLog log)
        {
            _metadata = metadata;
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public static string GetDefaultInstallDirectory()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "HeroTweaker");
        }

        public static string GetCurrentExecutablePath()
        {
            try
            {
                using (Process process = Process.GetCurrentProcess())
                {
                    string path = process.MainModule.FileName;
                    if (!string.IsNullOrWhiteSpace(path)) return Path.GetFullPath(path);
                }
            }
            catch { }
            return Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
        }

        public static string NormalizeDirectoryPath(string path)
        {
            string full = Path.GetFullPath((path ?? string.Empty).Trim().Trim('"'));
            if (full.Length > 3)
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full;
        }

        public static bool IsPathInside(string path, string directory)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(directory)) return false;
            try
            {
                string fullPath = Path.GetFullPath(path);
                string fullDir = NormalizeDirectoryPath(directory);
                if (fullPath.Equals(fullDir, StringComparison.OrdinalIgnoreCase)) return true;
                return fullPath.StartsWith(fullDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static bool ValidateInstallDirectory(string input, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(input))
            {
                error = "Укажите папку для установки HeroTweaker.";
                return false;
            }

            string full;
            try
            {
                full = NormalizeDirectoryPath(input);
            }
            catch
            {
                error = "Путь установки содержит недопустимые символы.";
                return false;
            }

            string root = Path.GetPathRoot(full);
            if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase)
                || string.Equals(full, root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                error = "Нельзя устанавливать HeroTweaker в корень диска.";
                return false;
            }

            string windowsDirectory = NormalizeDirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            string systemDirectory = NormalizeDirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.System));
            string programFiles = NormalizeDirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            string programFilesX86 = NormalizeDirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            string userProfile = NormalizeDirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

            if (full.Equals(windowsDirectory, StringComparison.OrdinalIgnoreCase) || IsPathInside(full, windowsDirectory)
                || full.Equals(systemDirectory, StringComparison.OrdinalIgnoreCase) || IsPathInside(full, systemDirectory))
            {
                error = "Нельзя устанавливать HeroTweaker в системные папки Windows.";
                return false;
            }
            if (full.Equals(programFiles, StringComparison.OrdinalIgnoreCase)
                || full.Equals(programFilesX86, StringComparison.OrdinalIgnoreCase)
                || full.Equals(userProfile, StringComparison.OrdinalIgnoreCase))
            {
                error = "Выберите отдельную папку для HeroTweaker, а не корень Program Files или профиля пользователя.";
                return false;
            }
            if (full.Length > 220)
            {
                error = "Путь установки слишком длинный.";
                return false;
            }
            if (File.Exists(full))
            {
                error = "По указанному пути находится файл. Выберите другую папку.";
                return false;
            }
            if (Directory.Exists(full))
            {
                bool looksLikeInstall = File.Exists(Path.Combine(full, "HeroTweaker.exe"))
                    || File.Exists(Path.Combine(full, InstallationRegistration.UninstallerFileName));
                if (!looksLikeInstall)
                {
                    try
                    {
                        if (Directory.GetFileSystemEntries(full).Length > 0)
                        {
                            error = "Папка уже существует и не является установкой HeroTweaker. Выберите другую папку.";
                            return false;
                        }
                    }
                    catch (Exception ex)
                    {
                        error = "Не удалось проверить папку установки: " + ex.Message;
                        return false;
                    }
                }
            }
            return true;
        }

        public static string ResolveUninstallDirectory(string overrideDirectory, out bool found)
        {
            found = false;
            string candidate = null;

            if (!string.IsNullOrWhiteSpace(overrideDirectory))
            {
                try { candidate = NormalizeDirectoryPath(overrideDirectory); } catch { candidate = null; }
            }

            InstalledApplicationInfo registered = InstallationRegistration.Read();
            if (string.IsNullOrWhiteSpace(candidate) && registered != null && !string.IsNullOrWhiteSpace(registered.InstallLocation))
            {
                try { candidate = NormalizeDirectoryPath(registered.InstallLocation); } catch { candidate = null; }
            }

            if (string.IsNullOrWhiteSpace(candidate))
            {
                string exeDirectory = Path.GetDirectoryName(GetCurrentExecutablePath());
                if (!string.IsNullOrWhiteSpace(exeDirectory)
                    && (File.Exists(Path.Combine(exeDirectory, "HeroTweaker.exe"))
                        || File.Exists(Path.Combine(exeDirectory, InstallationRegistration.UninstallerFileName))))
                {
                    candidate = NormalizeDirectoryPath(exeDirectory);
                }
            }

            if (string.IsNullOrWhiteSpace(candidate)) return null;

            bool matchesRegistry = registered != null
                && !string.IsNullOrWhiteSpace(registered.InstallLocation)
                && string.Equals(NormalizeDirectoryPathSafe(registered.InstallLocation), candidate, StringComparison.OrdinalIgnoreCase);
            bool directoryExists = Directory.Exists(candidate);
            bool hasProductFiles = File.Exists(Path.Combine(candidate, "HeroTweaker.exe"))
                || File.Exists(Path.Combine(candidate, InstallationRegistration.UninstallerFileName));

            if (directoryExists || matchesRegistry)
            {
                if (directoryExists && !hasProductFiles && !matchesRegistry) return null;
                found = true;
                return candidate;
            }
            return null;
        }

        private static string NormalizeDirectoryPathSafe(string path)
        {
            try { return NormalizeDirectoryPath(path); } catch { return path; }
        }

        public static void RelaunchUninstallerFromTemp(string currentExe, string targetDirectory, InstallerArguments arguments)
        {
            string tempDirectory = Path.Combine(Path.GetTempPath(), "HeroTweaker-Uninstall", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDirectory);
            string tempExe = Path.Combine(tempDirectory, Path.GetFileName(currentExe));
            try
            {
                File.Copy(currentExe, tempExe, true);
                var builder = new StringBuilder();
                builder.Append("/uninstall /from-temp ");
                if (arguments.RemoveUserData) builder.Append("/remove-user-data ");
                if (!string.IsNullOrWhiteSpace(targetDirectory))
                    builder.Append("/dir=\"").Append(targetDirectory).Append("\" ");

                var startInfo = new ProcessStartInfo
                {
                    FileName = tempExe,
                    Arguments = builder.ToString().Trim(),
                    WorkingDirectory = tempDirectory,
                    UseShellExecute = false,
                    CreateNoWindow = false
                };
                Process process = Process.Start(startInfo);
                if (process == null) throw new InvalidOperationException("Не удалось запустить временную копию деинсталлятора.");
            }
            catch
            {
                try { if (Directory.Exists(tempDirectory)) Directory.Delete(tempDirectory, true); } catch { }
                throw;
            }
        }

        public static void ScheduleDirectoryCleanup(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) return;
            try
            {
                string normalized = NormalizeDirectoryPath(directory);
                string root = Path.GetPathRoot(normalized);
                if (string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase)) return;
                string cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
                if (!File.Exists(cmd)) cmd = "cmd.exe";
                string arguments = "/c timeout /t 2 /nobreak >nul & rmdir /s /q \"" + normalized + "\"";
                Process.Start(new ProcessStartInfo
                {
                    FileName = cmd,
                    Arguments = arguments,
                    WorkingDirectory = Path.GetTempPath(),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }
            catch { }
        }

        public static void LaunchApplication(string installDirectory)
        {
            string exePath = Path.Combine(installDirectory, "HeroTweaker.exe");
            if (!File.Exists(exePath))
                throw new FileNotFoundException("HeroTweaker.exe не найден в папке установки.", exePath);
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = installDirectory,
                UseShellExecute = true
            });
        }

        public static List<Process> FindRunningProcesses(string installDirectory)
        {
            var result = new List<Process>();
            if (string.IsNullOrWhiteSpace(installDirectory)) return result;
            string normalizedDir;
            try { normalizedDir = NormalizeDirectoryPath(installDirectory); }
            catch { return result; }
            string prefix = normalizedDir + Path.DirectorySeparatorChar;
            foreach (Process process in Process.GetProcessesByName("HeroTweaker"))
            {
                try
                {
                    string path = process.MainModule.FileName;
                    if (Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(process);
                        continue;
                    }
                }
                catch { }
                try { process.Dispose(); } catch { }
            }
            return result;
        }

        private bool CloseRunningProcesses(string installDirectory)
        {
            List<Process> processes = FindRunningProcesses(installDirectory);
            if (processes.Count == 0) return true;

            _log.Info("Found running HeroTweaker process(es): " + processes.Count + ". Requesting close...");
            foreach (Process process in processes)
            {
                try { process.CloseMainWindow(); } catch { }
            }

            DateTime deadline = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < deadline)
            {
                bool anyAlive = false;
                foreach (Process process in processes)
                {
                    try
                    {
                        process.Refresh();
                        if (!process.HasExited) anyAlive = true;
                    }
                    catch { }
                }
                if (!anyAlive) break;
                Thread.Sleep(250);
            }

            foreach (Process process in processes)
            {
                try
                {
                    process.Refresh();
                    if (!process.HasExited)
                    {
                        _log.Warn("HeroTweaker process did not close in time; terminating PID " + process.Id + ".");
                        process.Kill();
                        process.WaitForExit(3000);
                    }
                }
                catch (Exception ex)
                {
                    _log.Warn("Could not stop HeroTweaker process: " + ex.Message);
                }
            }

            bool remaining = false;
            foreach (Process process in processes)
            {
                try
                {
                    process.Refresh();
                    if (!process.HasExited) remaining = true;
                }
                catch { }
                try { process.Dispose(); } catch { }
            }

            if (remaining) _log.Error("Some HeroTweaker processes are still running.");
            return !remaining;
        }

        public InstallResult Install(InstallRequest request, IProgress<InstallerProgress> progress)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            _log.Info("Installation started. Target version: " + (_metadata != null ? _metadata.DisplayVersion : "unknown"));

            if (_metadata == null)
                throw new InstallException("Отсутствуют метаданные установочного пакета. Соберите установщик через scripts/Build-Installer.ps1.");
            string unsupportedReason = SystemChecks.GetUnsupportedSystemReason();
            if (unsupportedReason != null) throw new InstallException(unsupportedReason);
            if (!SystemChecks.IsAdministrator()) throw new InstallException("Для установки HeroTweaker требуются права администратора.");

            string installDir;
            try { installDir = NormalizeDirectoryPath(request.InstallDirectory); }
            catch (Exception ex) { throw new InstallException("Некорректный путь установки: " + ex.Message, ex); }

            if (!ValidateInstallDirectory(installDir, out string validationError))
                throw new InstallException(validationError);

            bool wasUpdate = Directory.Exists(installDir) && File.Exists(Path.Combine(installDir, "HeroTweaker.exe"));
            _log.Info("Mode: " + (wasUpdate ? "update" : "install") + "; directory: " + installDir);
            Report(progress, 2, "Проверка системы", "Проверка системы и параметров установки завершена.", _log);

            if (!CloseRunningProcesses(installDir))
                throw new InstallException("Не удалось закрыть запущенный HeroTweaker. Закройте приложение вручную и повторите попытку.");
            Report(progress, 5, "Подготовка установки", "Запущенные процессы HeroTweaker закрыты или не обнаружены.", _log);

            string parentDirectory = Path.GetDirectoryName(installDir);
            if (string.IsNullOrWhiteSpace(parentDirectory))
                throw new InstallException("Не удалось определить родительскую папку установки.");

            Directory.CreateDirectory(parentDirectory);
            string token = Guid.NewGuid().ToString("N").Substring(0, 10);
            string stagingDir = Path.Combine(parentDirectory, ".HeroTweaker-stage-" + token);
            string backupDir = Path.Combine(parentDirectory, ".HeroTweaker-backup-" + token);
            string localDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker");
            string manifestPath = Path.Combine(localDataDir, "installed-files.json");

            bool hadOldManifest = false;
            byte[] oldManifestBytes = null;
            if (File.Exists(manifestPath))
            {
                try { oldManifestBytes = File.ReadAllBytes(manifestPath); hadOldManifest = true; } catch { }
            }

            RegistryBackup registryBackup = InstallationRegistration.CaptureBackup();
            var newlyCreatedShortcuts = new List<string>();
            bool targetDirectoryMovedToBackup = false;
            bool newDirectoryMovedIntoPlace = false;
            string webView2Warning = null;

            try
            {
                Directory.CreateDirectory(stagingDir);
                List<string> relativeFiles = PayloadArchive.ExtractAndValidate(
                    _metadata,
                    stagingDir,
                    (percent, status) => Report(progress, percent, status, null, _log),
                    _log.Info);

                Report(progress, 67, "Подготовка деинсталлятора", "Подготовка деинсталлятора…", _log);
                string stagedUninstaller = Path.Combine(stagingDir, InstallationRegistration.UninstallerFileName);
                PayloadArchive.ExtractUninstaller(stagedUninstaller, _log.Info);

                string webViewVersion = WebView2Integration.GetInstalledVersion();
                if (!string.IsNullOrWhiteSpace(webViewVersion))
                {
                    _log.Info("WebView2 Runtime detected: " + webViewVersion);
                }
                else if (request.InstallWebView2)
                {
                    Report(progress, 70, "Установка WebView2 Runtime", "WebView2 Runtime не найден; запуск установки…", _log);
                    WebView2InstallResult webViewResult = WebView2Integration.TryInstallRuntime(
                        _log.Info,
                        status => Report(progress, 71, status, null, _log));
                    if (!webViewResult.Installed)
                    {
                        webView2Warning = webViewResult.Warning;
                        _log.Warn(webView2Warning);
                    }
                    else
                    {
                        Report(progress, 72, "Установка WebView2 Runtime завершена", "WebView2 Runtime установлен.", _log);
                    }
                }
                else
                {
                    webView2Warning = "WebView2 Runtime не обнаружен. HeroTweaker попробует установить его при первом запуске или установите его вручную.";
                    _log.Warn(webView2Warning);
                }

                Report(progress, 78, "Установка файлов", "Размещение файлов в папке установки…", _log);
                if (Directory.Exists(installDir))
                {
                    _log.Info("Moving existing installation directory to backup: " + backupDir);
                    Directory.Move(installDir, backupDir);
                    targetDirectoryMovedToBackup = true;
                }
                Directory.Move(stagingDir, installDir);
                newDirectoryMovedIntoPlace = true;
                _log.Info("New files moved to: " + installDir);

                Report(progress, 84, "Создание ярлыков", "Создание ярлыков…", _log);
                string exePath = Path.Combine(installDir, "HeroTweaker.exe");
                if (!File.Exists(exePath))
                    throw new InstallException("После копирования файлов не найден HeroTweaker.exe.");

                if (request.CreateDesktopShortcut)
                {
                    string path = ShortcutIntegration.DesktopShortcutPath;
                    bool existed = File.Exists(path);
                    ShortcutIntegration.Create(path, exePath, installDir, "HeroTweaker — системная утилита Windows");
                    if (!existed) newlyCreatedShortcuts.Add(path);
                    _log.Info("Desktop shortcut created: " + path);
                }
                if (request.CreateStartMenuShortcut)
                {
                    string path = ShortcutIntegration.StartMenuShortcutPath;
                    bool existed = File.Exists(path);
                    ShortcutIntegration.Create(path, exePath, installDir, "HeroTweaker — системная утилита Windows");
                    if (!existed) newlyCreatedShortcuts.Add(path);
                    _log.Info("Start Menu shortcut created: " + path);
                }
                if (request.CreateDesktopShortcut || request.CreateStartMenuShortcut)
                    ShortcutIntegration.NotifyShellChanged();

                Report(progress, 90, "Регистрация в системе", "Регистрация программы в Windows…", _log);
                InstallationRegistration.Register(installDir, _metadata.DisplayVersion);

                WriteInstalledFilesManifest(manifestPath, relativeFiles);
                _log.Info("Self-update file manifest written: " + manifestPath);

                if (targetDirectoryMovedToBackup && Directory.Exists(backupDir))
                {
                    try { Directory.Delete(backupDir, true); }
                    catch (Exception ex) { _log.Warn("Could not remove installation backup: " + ex.Message); }
                }

                Report(progress, 100, wasUpdate ? "Обновление завершено" : "Установка завершена",
                    "Установка HeroTweaker " + _metadata.DisplayVersion + " завершена успешно.", _log);

                return new InstallResult
                {
                    WasUpdate = wasUpdate,
                    InstallDirectory = installDir,
                    Version = _metadata.DisplayVersion,
                    FileCount = relativeFiles.Count,
                    WebView2Warning = webView2Warning,
                    LogPath = _log.LogPath,
                    DesktopShortcutCreated = request.CreateDesktopShortcut,
                    StartMenuShortcutCreated = request.CreateStartMenuShortcut
                };
            }
            catch (Exception ex)
            {
                _log.Error("Installation failed: " + ex);
                string rollbackNote = RollbackInstall(
                    installDir, stagingDir, backupDir,
                    targetDirectoryMovedToBackup, newDirectoryMovedIntoPlace,
                    newlyCreatedShortcuts, registryBackup,
                    manifestPath, localDataDir, hadOldManifest, oldManifestBytes);
                throw new InstallException(ex.Message + rollbackNote, ex);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true);
                }
                catch (Exception ex) { _log.Warn("Could not remove staging directory: " + ex.Message); }
            }
        }

        private string RollbackInstall(
            string installDir,
            string stagingDir,
            string backupDir,
            bool oldDirectoryMoved,
            bool newDirectoryMoved,
            List<string> newlyCreatedShortcuts,
            RegistryBackup registryBackup,
            string manifestPath,
            string localDataDir,
            bool hadOldManifest,
            byte[] oldManifestBytes)
        {
            _log.Warn("Starting installation rollback.");
            var issues = new List<string>();

            try
            {
                InstallationRegistration.RestoreBackup(registryBackup);
                _log.Info("Registry rollback completed.");
            }
            catch (Exception ex)
            {
                issues.Add("реестр: " + ex.Message);
                _log.Error("Registry rollback failed: " + ex);
            }

            foreach (string shortcut in newlyCreatedShortcuts)
            {
                try
                {
                    if (File.Exists(shortcut)) File.Delete(shortcut);
                    _log.Info("Rollback removed shortcut: " + shortcut);
                }
                catch (Exception ex)
                {
                    issues.Add("ярлык " + shortcut + ": " + ex.Message);
                    _log.Warn("Could not remove shortcut during rollback: " + ex.Message);
                }
            }

            if (newDirectoryMoved && Directory.Exists(installDir))
            {
                try
                {
                    Directory.Delete(installDir, true);
                    _log.Info("Rollback removed newly installed directory: " + installDir);
                }
                catch (Exception ex)
                {
                    issues.Add("папка установки: " + ex.Message);
                    _log.Error("Could not remove new installation directory during rollback: " + ex);
                }
            }

            if (oldDirectoryMoved && Directory.Exists(backupDir))
            {
                try
                {
                    if (Directory.Exists(installDir))
                        issues.Add("папка установки занята, резервная копия оставлена в " + backupDir);
                    else
                    {
                        Directory.Move(backupDir, installDir);
                        _log.Info("Rollback restored previous installation from backup.");
                    }
                }
                catch (Exception ex)
                {
                    issues.Add("восстановление резервной копии из " + backupDir + ": " + ex.Message);
                    _log.Error("Could not restore backup directory during rollback: " + ex);
                }
            }

            try
            {
                if (hadOldManifest && oldManifestBytes != null)
                {
                    Directory.CreateDirectory(localDataDir);
                    File.WriteAllBytes(manifestPath, oldManifestBytes);
                }
                else if (File.Exists(manifestPath))
                {
                    File.Delete(manifestPath);
                }
            }
            catch (Exception ex)
            {
                issues.Add("манифест обновления: " + ex.Message);
                _log.Warn("Could not restore installed-files manifest during rollback: " + ex.Message);
            }

            if (issues.Count == 0)
            {
                _log.Warn("Installation rollback completed successfully.");
                return " Предыдущая версия восстановлена.";
            }

            string note = " Автоматическое восстановление выполнено не полностью: " + string.Join("; ", issues) + ".";
            _log.Error("Installation rollback incomplete: " + string.Join("; ", issues));
            return note;
        }

        private static void WriteInstalledFilesManifest(string manifestPath, IList<string> relativeFiles)
        {
            string directory = Path.GetDirectoryName(manifestPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var builder = new StringBuilder();
            builder.Append("{\r\n  \"files\": [\r\n");
            for (int i = 0; i < relativeFiles.Count; i++)
            {
                builder.Append("    \"").Append(EscapeJson(relativeFiles[i])).Append("\"");
                if (i < relativeFiles.Count - 1) builder.Append(",");
                builder.Append("\r\n");
            }
            builder.Append("  ]\r\n}\r\n");
            string tempPath = manifestPath + ".tmp";
            File.WriteAllText(tempPath, builder.ToString(), new UTF8Encoding(false));
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
            File.Move(tempPath, manifestPath);
        }

        private static string EscapeJson(string value)
        {
            if (value == null) return string.Empty;
            var builder = new StringBuilder(value.Length + 8);
            foreach (char c in value)
            {
                switch (c)
                {
                    case '\\': builder.Append("\\\\"); break;
                    case '"': builder.Append("\\\""); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (c < 32) builder.Append("\\u").Append(((int)c).ToString("x4"));
                        else builder.Append(c);
                        break;
                }
            }
            return builder.ToString();
        }

        public UninstallResult Uninstall(UninstallRequest request, IProgress<InstallerProgress> progress)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            _log.Info("Uninstall started.");

            string unsupportedReason = SystemChecks.GetUnsupportedSystemReason();
            if (unsupportedReason != null) throw new InstallException(unsupportedReason);
            if (!SystemChecks.IsAdministrator()) throw new InstallException("Для удаления HeroTweaker требуются права администратора.");

            string installDir;
            if (!string.IsNullOrWhiteSpace(request.InstallDirectory))
            {
                try { installDir = NormalizeDirectoryPath(request.InstallDirectory); }
                catch (Exception ex) { throw new InstallException("Некорректный путь установки: " + ex.Message, ex); }
            }
            else
            {
                installDir = ResolveUninstallDirectory(null, out bool found);
                if (!found || string.IsNullOrWhiteSpace(installDir))
                    throw new InstallException("Установка HeroTweaker не найдена.");
            }

            ValidateUninstallDirectory(installDir);
            _log.Info("Uninstall target: " + installDir);

            Report(progress, 4, "Подготовка удаления", "Проверка папки установки и запущенных процессов…", _log);
            if (!CloseRunningProcesses(installDir))
                throw new InstallException("Не удалось закрыть запущенный HeroTweaker. Закройте приложение вручную и повторите попытку.");
            Report(progress, 8, "Подготовка удаления", "Запущенные процессы HeroTweaker закрыты или не обнаружены.", _log);

            Report(progress, 18, "Удаление ярлыков", "Удаление ярлыков…", _log);
            foreach (string shortcutPath in ShortcutIntegration.AllKnownShortcutPaths())
            {
                if (ShortcutIntegration.DeleteIfExists(shortcutPath))
                    _log.Info("Removed shortcut: " + shortcutPath);
            }

            Report(progress, 30, "Удаление файлов", "Удаление файлов HeroTweaker…", _log);
            var warnings = new List<string>();
            string currentExe = GetCurrentExecutablePath();
            bool currentExeInside = IsPathInside(currentExe, installDir);

            if (Directory.Exists(installDir))
            {
                if (!currentExeInside)
                {
                    try
                    {
                        Directory.Delete(installDir, true);
                        _log.Info("Installation directory removed: " + installDir);
                    }
                    catch (Exception ex)
                    {
                        throw new InstallException("Не удалось удалить папку установки: " + ex.Message, ex);
                    }
                }
                else
                {
                    DeleteDirectoryExceptCurrent(installDir, currentExe);
                    _log.Info("Current uninstaller runs from the installation directory; remaining exe cleanup is scheduled after process exit.");
                }
            }
            else
            {
                _log.Warn("Installation directory not found: " + installDir);
            }

            Report(progress, 68, "Очистка регистрации", "Удаление записи из «Приложений и возможностей»…", _log);
            try
            {
                InstallationRegistration.Remove();
                _log.Info("Uninstall registry entry removed.");
            }
            catch (Exception ex)
            {
                warnings.Add("Не удалось удалить запись реестра: " + ex.Message);
                _log.Warn("Could not remove uninstall registry entry: " + ex.Message);
            }

            Report(progress, 82, "Пользовательские данные", request.DeleteUserData ? "Удаление пользовательских данных…" : "Сохранение пользовательских данных…", _log);
            string localDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HeroTweaker");
            string roamingDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HeroTweaker");
            bool removedUserData = false;

            if (request.DeleteUserData)
            {
                foreach (string directory in new[] { localDataDir, roamingDataDir })
                {
                    if (!Directory.Exists(directory)) continue;
                    try
                    {
                        Directory.Delete(directory, true);
                        removedUserData = true;
                        _log.Info("Removed user data directory: " + directory);
                    }
                    catch (Exception ex)
                    {
                        warnings.Add("Не удалось полностью удалить " + directory + ": " + ex.Message);
                        _log.Warn("Could not remove user data directory " + directory + ": " + ex.Message);
                    }
                }
            }
            else
            {
                try
                {
                    string manifestPath = Path.Combine(localDataDir, "installed-files.json");
                    if (File.Exists(manifestPath)) File.Delete(manifestPath);
                    _log.Info("User settings and cache preserved.");
                }
                catch (Exception ex)
                {
                    _log.Warn("Could not remove installed-files manifest: " + ex.Message);
                }
            }

            if (currentExeInside)
                ScheduleDirectoryCleanup(installDir);

            Report(progress, 100, "Удаление завершено", "HeroTweaker успешно удалён.", _log);
            return new UninstallResult
            {
                InstallDirectory = installDir,
                RemovedUserData = removedUserData,
                LogPath = _log.LogPath,
                Warnings = warnings
            };
        }

        private static void ValidateUninstallDirectory(string installDir)
        {
            string root = Path.GetPathRoot(installDir);
            if (string.Equals(installDir, root, StringComparison.OrdinalIgnoreCase)
                || string.Equals(installDir, root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                throw new InstallException("Некорректный путь удаления: корень диска.");

            string windowsDirectory = NormalizeDirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            string systemDirectory = NormalizeDirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.System));
            string programFiles = NormalizeDirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            string programFilesX86 = NormalizeDirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            string userProfile = NormalizeDirectoryPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

            if (installDir.Equals(windowsDirectory, StringComparison.OrdinalIgnoreCase) || IsPathInside(installDir, windowsDirectory)
                || installDir.Equals(systemDirectory, StringComparison.OrdinalIgnoreCase) || IsPathInside(installDir, systemDirectory)
                || installDir.Equals(programFiles, StringComparison.OrdinalIgnoreCase)
                || installDir.Equals(programFilesX86, StringComparison.OrdinalIgnoreCase)
                || installDir.Equals(userProfile, StringComparison.OrdinalIgnoreCase))
                throw new InstallException("Удаление из системной папки запрещено.");

            InstalledApplicationInfo registered = InstallationRegistration.Read();
            bool matchesRegistry = registered != null
                && !string.IsNullOrWhiteSpace(registered.InstallLocation)
                && string.Equals(NormalizeDirectoryPathSafe(registered.InstallLocation), installDir, StringComparison.OrdinalIgnoreCase);
            bool hasProductFiles = File.Exists(Path.Combine(installDir, "HeroTweaker.exe"))
                || File.Exists(Path.Combine(installDir, InstallationRegistration.UninstallerFileName));

            if (Directory.Exists(installDir) && !hasProductFiles)
            {
                bool emptyDirectory = false;
                try { emptyDirectory = Directory.GetFileSystemEntries(installDir).Length == 0; }
                catch { }
                if (!emptyDirectory)
                    throw new InstallException("Папка установки не похожа на установку HeroTweaker. Удаление отменено.");
            }
        }

        private void DeleteDirectoryExceptCurrent(string installDir, string currentExe)
        {
            string fullCurrent = Path.GetFullPath(currentExe);
            var failed = new List<string>();
            foreach (string file in Directory.GetFiles(installDir, "*", SearchOption.AllDirectories))
            {
                if (string.Equals(Path.GetFullPath(file), fullCurrent, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(file); }
                catch (Exception ex)
                {
                    failed.Add(file + " (" + ex.Message + ")");
                    _log.Warn("Could not delete file " + file + ": " + ex.Message);
                }
            }

            foreach (string directory in Directory.GetDirectories(installDir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
            {
                try
                {
                    if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0)
                        Directory.Delete(directory, false);
                }
                catch (Exception ex)
                {
                    _log.Warn("Could not delete directory " + directory + ": " + ex.Message);
                }
            }

            if (failed.Count > 0)
                throw new InstallException("Не удалось удалить часть файлов HeroTweaker: " + string.Join("; ", failed.Take(5)));
        }

        private static void Report(IProgress<InstallerProgress> progress, double percent, string status, string logLine, InstallerLog log)
        {
            if (log != null && !string.IsNullOrWhiteSpace(logLine))
                log.Info(logLine);
            if (progress != null)
            {
                progress.Report(new InstallerProgress
                {
                    Percent = Math.Max(0, Math.Min(100, percent)),
                    Status = status,
                    LogLine = logLine
                });
            }
        }
    }
}
