using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;
using HeroTweaker.Core.Models;

namespace HeroTweaker.Core.Services;

public sealed record UninstallResult(int ExitCode, bool TimedOut);

public static class AppManagerService
{
    public static List<CatalogAppModel> GetCatalogApps()
    {
        var apps = new List<CatalogAppModel>
        {
            new()
            {
                WingetId = "Microsoft.Edge",
                Name = "Microsoft Edge",
                Category = "Microsoft",
                Description = "Быстрый браузер Microsoft с вертикальными вкладками, коллекциями и встроенной защитой."
            },
            new()
            {
                WingetId = "Microsoft.PowerToys",
                Name = "Microsoft PowerToys",
                Category = "Microsoft",
                Description = "Набор системных утилит Microsoft: FancyZones, PowerRename, Command Palette и другие."
            },
            new()
            {
                WingetId = "Microsoft.VisualStudioCode",
                Name = "Visual Studio Code",
                Category = "Microsoft",
                Description = "Лёгкий редактор кода Microsoft с расширениями, отладкой и встроенным терминалом."
            },
            new()
            {
                WingetId = "Microsoft.WindowsTerminal",
                Name = "Windows Terminal",
                Category = "Microsoft",
                Description = "Современный терминал Windows с вкладками, профилями и настраиваемой темой."
            },
            new()
            {
                WingetId = "Microsoft.PowerShell",
                Name = "PowerShell 7",
                Category = "Microsoft",
                Description = "Кроссплатформенная оболочка PowerShell от Microsoft для автоматизации и администрирования."
            },
            new()
            {
                WingetId = "Microsoft.Teams",
                Name = "Microsoft Teams",
                Category = "Microsoft",
                Description = "Корпоративный мессенджер и платформа видеовстреч Microsoft."
            },
            new()
            {
                WingetId = "Microsoft.OneDrive",
                Name = "Microsoft OneDrive",
                Category = "Microsoft",
                Description = "Облачное хранилище Microsoft с синхронизацией файлов между устройствами."
            },
            new()
            {
                WingetId = "Microsoft.AzureCLI",
                Name = "Azure CLI",
                Category = "Microsoft",
                Description = "Командная строка для управления ресурсами Microsoft Azure."
            },
            new()
            {
                WingetId = "Microsoft.Sysinternals.Suite",
                Name = "Sysinternals Suite",
                Category = "Microsoft",
                Description = "Сборник диагностических утилит Microsoft для процессов, автозагрузки и анализа Windows."
            },

            new()
            {
                WingetId = "Google.Chrome",
                Name = "Google Chrome",
                Category = "Браузеры",
                Description = "Быстрый и надёжный веб-браузер от компании Google."
            },
            new()
            {
                WingetId = "Mozilla.Firefox",
                Name = "Mozilla Firefox",
                Category = "Браузеры",
                Description = "Свободный браузер с усиленной защитой конфиденциальности."
            },
            new()
            {
                WingetId = "Brave.Brave",
                Name = "Brave Browser",
                Category = "Браузеры",
                Description = "Браузер со встроенной блокировкой рекламы и трекеров слежения."
            },
            new()
            {
                WingetId = "Yandex.Browser",
                Name = "Яндекс Браузер",
                Category = "Браузеры",
                Description = "Браузер с нейросетевыми функциями, переводом видео и защитой."
            },
            new()
            {
                WingetId = "Opera.Opera",
                Name = "Opera",
                Category = "Браузеры",
                Description = "Браузер со встроенными VPN, блокировщиком рекламы и боковой панелью."
            },
            new()
            {
                WingetId = "Vivaldi.Vivaldi",
                Name = "Vivaldi",
                Category = "Браузеры",
                Description = "Гибко настраиваемый браузер с вкладками-стеками и встроенными инструментами."
            },

            new()
            {
                WingetId = "Git.Git",
                Name = "Git",
                Category = "Разработка",
                Description = "Быстрая распределённая система управления версиями."
            },
            new()
            {
                WingetId = "OpenJS.NodeJS",
                Name = "Node.js",
                Category = "Разработка",
                Description = "Кроссплатформенная среда исполнения JavaScript (V8)."
            },
            new()
            {
                WingetId = "Python.Python.3.12",
                Name = "Python 3.12",
                Category = "Разработка",
                Description = "Официальный дистрибутив и интерпретатор языка Python."
            },
            new()
            {
                WingetId = "Docker.DockerDesktop",
                Name = "Docker Desktop",
                Category = "Разработка",
                Description = "Универсальная среда контейнеризации приложений."
            },
            new()
            {
                WingetId = "Postman.Postman",
                Name = "Postman",
                Category = "Разработка",
                Description = "Инструмент для проектирования, тестирования и отладки REST API."
            },
            new()
            {
                WingetId = "dbeaver.dbeaver",
                Name = "DBeaver",
                Category = "Разработка",
                Description = "Универсальный GUI-клиент баз данных для разработчиков и DBA."
            },
            new()
            {
                WingetId = "JetBrains.IntelliJIDEA.Community",
                Name = "IntelliJ IDEA Community",
                Category = "Разработка",
                Description = "Бесплатная IDE JetBrains для Java, Kotlin, Groovy и Android."
            },
            new()
            {
                WingetId = "JetBrains.PyCharm.Community",
                Name = "PyCharm Community",
                Category = "Разработка",
                Description = "Бесплатная IDE JetBrains для разработки на Python."
            },
            new()
            {
                WingetId = "GitHub.cli",
                Name = "GitHub CLI",
                Category = "Разработка",
                Description = "Официальный клиент GitHub для работы с репозиториями, PR и issues из терминала."
            },
            new()
            {
                WingetId = "GitHub.GitHubDesktop",
                Name = "GitHub Desktop",
                Category = "Разработка",
                Description = "Настольный клиент Git и GitHub с наглядной работой с ветками и коммитами."
            },

            new()
            {
                WingetId = "7zip.7zip",
                Name = "7-Zip",
                Category = "Утилиты",
                Description = "Архиватор с открытым исходным кодом и максимальным сжатием 7z."
            },
            new()
            {
                WingetId = "Rufus.Rufus",
                Name = "Rufus",
                Category = "Утилиты",
                Description = "Создание загрузочных USB-дисков и образов Windows/Linux."
            },
            new()
            {
                WingetId = "Notepad++.Notepad++",
                Name = "Notepad++",
                Category = "Утилиты",
                Description = "Быстрый редактор текстовых файлов и исходного кода."
            },
            new()
            {
                WingetId = "voidtools.Everything",
                Name = "Everything",
                Category = "Утилиты",
                Description = "Мгновенный локальный поиск файлов и папок по файловой системе NTFS."
            },
            new()
            {
                WingetId = "CPUID.CPU-Z",
                Name = "CPU-Z",
                Category = "Утилиты",
                Description = "Подробная информация о процессоре, оперативной памяти и плате."
            },
            new()
            {
                WingetId = "TechPowerUp.GPU-Z",
                Name = "GPU-Z",
                Category = "Утилиты",
                Description = "Диагностика и аппаратный мониторинг видеокарты."
            },
            new()
            {
                WingetId = "WinDirStat.WinDirStat",
                Name = "WinDirStat",
                Category = "Утилиты",
                Description = "Наглядная карта занятого места на дисках и анализ больших папок."
            },
            new()
            {
                WingetId = "CrystalDewWorld.CrystalDiskInfo",
                Name = "CrystalDiskInfo",
                Category = "Утилиты",
                Description = "Мониторинг состояния SMART и температуры накопителей."
            },
            new()
            {
                WingetId = "CrystalDewWorld.CrystalDiskMark",
                Name = "CrystalDiskMark",
                Category = "Утилиты",
                Description = "Измерение скорости последовательного и случайного чтения и записи дисков."
            },
            new()
            {
                WingetId = "ShareX.ShareX",
                Name = "ShareX",
                Category = "Утилиты",
                Description = "Скриншоты, запись экрана и автоматизация отправки изображений."
            },
            new()
            {
                WingetId = "Balena.Etcher",
                Name = "balenaEtcher",
                Category = "Утилиты",
                Description = "Простая запись образов систем на USB-накопители и SD-карты."
            },
            new()
            {
                WingetId = "Ventoy.Ventoy",
                Name = "Ventoy",
                Category = "Утилиты",
                Description = "Загрузочный USB-накопитель с несколькими ISO-образами без перезаписи."
            },

            new()
            {
                WingetId = "Telegram.TelegramDesktop",
                Name = "Telegram",
                Category = "Общение",
                Description = "Защищённый и скоростной мессенджер с облачной синхронизацией."
            },
            new()
            {
                WingetId = "Discord.Discord",
                Name = "Discord",
                Category = "Общение",
                Description = "Голосовой и текстовый чат для сообществ и геймеров."
            },
            new()
            {
                WingetId = "SlackTechnologies.Slack",
                Name = "Slack",
                Category = "Общение",
                Description = "Командный мессенджер с каналами, интеграциями и звонками."
            },
            new()
            {
                WingetId = "Zoom.Zoom",
                Name = "Zoom Workplace",
                Category = "Общение",
                Description = "Платформа видеовстреч, конференций и совместной работы."
            },
            new()
            {
                WingetId = "Mozilla.Thunderbird",
                Name = "Mozilla Thunderbird",
                Category = "Общение",
                Description = "Почтовый клиент с календарём, RSS и поддержкой шифрования."
            },

            new()
            {
                WingetId = "VideoLAN.VLC",
                Name = "VLC Media Player",
                Category = "Медиа",
                Description = "Медиаплеер со встроенными кодеками для всех видеоформатов."
            },
            new()
            {
                WingetId = "OBSProject.OBSStudio",
                Name = "OBS Studio",
                Category = "Медиа",
                Description = "Профессиональная программа для захвата видео и стриминга."
            },
            new()
            {
                WingetId = "Spotify.Spotify",
                Name = "Spotify",
                Category = "Медиа",
                Description = "Стриминговый сервис музыки, подкастов и персональных рекомендаций."
            },
            new()
            {
                WingetId = "Audacity.Audacity",
                Name = "Audacity",
                Category = "Медиа",
                Description = "Бесплатный редактор аудио для записи, монтажа и обработки звука."
            },
            new()
            {
                WingetId = "HandBrake.HandBrake",
                Name = "HandBrake",
                Category = "Медиа",
                Description = "Конвертер видео с гибкими профилями сжатия и кодеками."
            },

            new()
            {
                WingetId = "GIMP.GIMP",
                Name = "GIMP",
                Category = "Графика и дизайн",
                Description = "Мощный растровый редактор изображений с открытым исходным кодом."
            },
            new()
            {
                WingetId = "Inkscape.Inkscape",
                Name = "Inkscape",
                Category = "Графика и дизайн",
                Description = "Векторный графический редактор для иллюстраций и логотипов."
            },
            new()
            {
                WingetId = "BlenderFoundation.Blender",
                Name = "Blender",
                Category = "Графика и дизайн",
                Description = "Открытый набор для 3D-моделирования, анимации и рендеринга."
            },

            new()
            {
                WingetId = "Bitwarden.Bitwarden",
                Name = "Bitwarden",
                Category = "Безопасность",
                Description = "Менеджер паролей с синхронизацией между устройствами."
            },
            new()
            {
                WingetId = "KeePassXCTeam.KeePassXC",
                Name = "KeePassXC",
                Category = "Безопасность",
                Description = "Локальный менеджер паролей с открытым исходным кодом."
            },
            new()
            {
                WingetId = "Proton.ProtonVPN",
                Name = "Proton VPN",
                Category = "Безопасность",
                Description = "VPN-клиент с защищённым подключением и выбором серверов."
            },

            new()
            {
                WingetId = "Dropbox.Dropbox",
                Name = "Dropbox",
                Category = "Облако и файлы",
                Description = "Облачное хранилище и синхронизация файлов между устройствами."
            },
            new()
            {
                WingetId = "Nextcloud.NextcloudDesktop",
                Name = "Nextcloud Desktop",
                Category = "Облако и файлы",
                Description = "Клиент синхронизации личного или корпоративного облака Nextcloud."
            },
            new()
            {
                WingetId = "qBittorrent.qBittorrent",
                Name = "qBittorrent",
                Category = "Облако и файлы",
                Description = "Быстрый BitTorrent-клиент с открытым исходным кодом."
            },
            new()
            {
                WingetId = "Transmission.Transmission",
                Name = "Transmission",
                Category = "Облако и файлы",
                Description = "Лёгкий и простой BitTorrent-клиент."
            },

            new()
            {
                WingetId = "Valve.Steam",
                Name = "Steam",
                Category = "Игры",
                Description = "Главная цифровая игровая платформа с облачными сохранениями."
            },
            new()
            {
                WingetId = "EpicGames.EpicGamesLauncher",
                Name = "Epic Games Launcher",
                Category = "Игры",
                Description = "Магазин игр и лаунчер для Fortnite, Unreal Engine и раздач."
            },
            new()
            {
                WingetId = "GOG.Galaxy",
                Name = "GOG Galaxy",
                Category = "Игры",
                Description = "Игровой клиент и библиотека игр магазина GOG."
            },
            new()
            {
                WingetId = "ElectronicArts.EADesktop",
                Name = "EA app",
                Category = "Игры",
                Description = "Клиент Electronic Arts для покупки и запуска игр EA."
            },
            new()
            {
                WingetId = "Ubisoft.Connect",
                Name = "Ubisoft Connect",
                Category = "Игры",
                Description = "Лаунчер и социальная платформа игр Ubisoft."
            },
            new()
            {
                WingetId = "Playnite.Playnite",
                Name = "Playnite",
                Category = "Игры",
                Description = "Единая библиотека и лаунчер для игр из разных сервисов."
            }
        };
        foreach (var app in apps)
            app.IconUrl = CatalogIconMap.Get(app.WingetId);
        return apps;
    }

    public static async Task InstallAppViaWingetAsync(string wingetId, Action<string, LogLevel> logCallback)
    {
        await Task.Run(() =>
        {
            try
            {
                logCallback?.Invoke($"[Winget] Запуск установки пакета {wingetId}...", LogLevel.Command);
                using var proc = new Process();
                proc.StartInfo = new ProcessStartInfo
                {
                    FileName = "winget",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                proc.StartInfo.ArgumentList.Add("install");
                proc.StartInfo.ArgumentList.Add("--id");
                proc.StartInfo.ArgumentList.Add(wingetId);
                proc.StartInfo.ArgumentList.Add("--exact");
                proc.StartInfo.ArgumentList.Add("--accept-package-agreements");
                proc.StartInfo.ArgumentList.Add("--accept-source-agreements");
                proc.StartInfo.ArgumentList.Add("--silent");
                proc.StartInfo.ArgumentList.Add("--disable-interactivity");

                var output = new List<string>();
                proc.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) { output.Add(e.Data); logCallback?.Invoke(e.Data, LogLevel.Info); } };
                proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) { output.Add(e.Data); logCallback?.Invoke(e.Data, LogLevel.Error); } };

                if (!proc.Start()) throw new InvalidOperationException("Не удалось запустить WinGet.");
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                proc.WaitForExit();

                if (proc.ExitCode == 0)
                {
                    logCallback?.Invoke($"[Winget] Пакет {wingetId} успешно установлен.", LogLevel.Success);
                    return;
                }

                var message = BuildWingetFailureMessage(proc.ExitCode, output);
                logCallback?.Invoke($"[Winget] {message}", LogLevel.Error);
                throw new InvalidOperationException(message);
            }
            catch (Exception ex)
            {
                logCallback?.Invoke($"[Winget] Ошибка установки: {ex.Message}", LogLevel.Error);
                throw;
            }
        });
    }

    private static string BuildWingetFailureMessage(int exitCode, IReadOnlyList<string> output)
    {
        var combined = string.Join("\n", output);
        var hexCode = unchecked((uint)exitCode).ToString("X8");
        if (combined.Contains("0x80070422", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("The service cannot be started", StringComparison.OrdinalIgnoreCase))
        {
            return "Не удалось установить пакет: служба, необходимая для установки, отключена (0x80070422). " +
                   "Обычно это происходит, если включены твики HeroTweaker «Остановить Центр Обновлений Windows», «Остановить службу WaaSMedicSvc» или «Полностью отключить службу Delivery Optimization». " +
                   $"Временно отключите эти твики и повторите установку. (WinGet: {exitCode} / 0x{hexCode})";
        }

        var tail = string.Join(" ", output.TakeLast(4)).Trim();
        return $"WinGet завершился с кодом {exitCode} (0x{hexCode})." + (string.IsNullOrWhiteSpace(tail) ? string.Empty : " " + tail);
    }

    public static async Task<List<InstalledProgramModel>> GetInstalledProgramsAsync()
    {
        return await Task.Run(() =>
        {
            var list = new List<InstalledProgramModel>();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var registryPaths = new[]
            {
                (RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                (RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall")
            };

            foreach (var (hive, path) in registryPaths)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
                    using var key = baseKey.OpenSubKey(path);
                    if (key == null) continue;

                    foreach (var subKeyName in key.GetSubKeyNames())
                    {
                        using var subKey = key.OpenSubKey(subKeyName);
                        if (subKey == null) continue;

                        string displayName = subKey.GetValue("DisplayName") as string ?? string.Empty;
                        string uninstallString = subKey.GetValue("UninstallString") as string ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(uninstallString)) continue;
                        if (displayName.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
                            displayName.Contains("Hotfix", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string version = subKey.GetValue("DisplayVersion") as string ?? "Неизвестно";
                        string publisher = subKey.GetValue("Publisher") as string ?? "Неизвестный издатель";
                        string dedupeKey = $"{displayName.Trim()}\u001f{version.Trim()}\u001f{publisher.Trim()}";
                        if (!seenKeys.Add(dedupeKey)) continue;

                        string quietUninstallString = subKey.GetValue("QuietUninstallString") as string ?? string.Empty;
                        string installLocation = subKey.GetValue("InstallLocation") as string ?? string.Empty;
                        string installDate = subKey.GetValue("InstallDate") as string ?? string.Empty;
                        if (DateTime.TryParseExact(installDate, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
                            installDate = parsedDate.ToString("dd.MM.yyyy");

                        string sizeFormatted = string.Empty;
                        var sizeValue = subKey.GetValue("EstimatedSize");
                        if (sizeValue != null)
                        {
                            try
                            {
                                long sizeKb = Convert.ToInt64(sizeValue, CultureInfo.InvariantCulture);
                                if (sizeKb > 0) sizeFormatted = $"{sizeKb / 1024.0:F1} МБ";
                            }
                            catch { }
                        }

                        list.Add(new InstalledProgramModel
                        {
                            DisplayName = displayName,
                            DisplayVersion = version,
                            Publisher = publisher,
                            InstallDate = installDate,
                            UninstallString = uninstallString,
                            QuietUninstallString = quietUninstallString,
                            InstallLocation = installLocation,
                            RegistryKeyPath = $"{hive}\\{path}\\{subKeyName}",
                            EstimatedSize = sizeFormatted
                        });
                    }
                }
                catch { }
            }

            return list.OrderBy(p => p.DisplayName).ToList();
        });
    }

    public static void RunUninstall(string uninstallString)
    {
        try
        {
            var (fileName, args) = ParseUninstallCommand(uninstallString);
            Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            throw new Exception($"Не удалось запустить деинсталлятор.\nОшибка: {ex.Message}");
        }
    }

    public static string GetBatchUninstallCommand(InstalledProgramModel program)
    {
        if (!string.IsNullOrWhiteSpace(program.QuietUninstallString))
            return program.QuietUninstallString;

        var command = program.UninstallString;
        try
        {
            var (fileName, args) = ParseUninstallCommand(command);
            if (Path.GetFileNameWithoutExtension(fileName).Equals("msiexec", StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(args, @"^\s*/I", RegexOptions.IgnoreCase))
            {
                var normalizedArgs = Regex.Replace(args, @"^\s*/I", "/x", RegexOptions.IgnoreCase);
                if (!Regex.IsMatch(normalizedArgs, @"/(q|qn|qb)\b", RegexOptions.IgnoreCase)) normalizedArgs += " /qn";
                if (!Regex.IsMatch(normalizedArgs, @"/(norestart|passive)\b", RegexOptions.IgnoreCase)) normalizedArgs += " /norestart";
                return "msiexec.exe " + normalizedArgs.Trim();
            }
        }
        catch { }
        return command;
    }

    public static async Task<UninstallResult> RunUninstallAndWaitAsync(string uninstallString, TimeSpan? timeout = null)
    {
        var (fileName, args) = ParseUninstallCommand(uninstallString);
        var waitTime = timeout ?? TimeSpan.FromMinutes(10);
        return await Task.Run(() =>
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true
            }) ?? throw new InvalidOperationException("Не удалось запустить деинсталлятор.");
            if (!process.WaitForExit((int)Math.Min(int.MaxValue, waitTime.TotalMilliseconds)))
                return new UninstallResult(-1, true);
            return new UninstallResult(process.ExitCode, false);
        });
    }

    private static readonly HashSet<string> SharedLeftoverDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "packages", "temp", "tmp", "programs", "programdata", "windows", "common", "cache", "caches",
        "system", "systemprofile", "localsettings", "default", "appdata", "inetcache", "webcache", "connecteddevicesplatform",
        "comms", "places", "applicationdata", "crashdumps"
    };

    private static string NormalizeMatchToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch)) builder.Append(char.ToLowerInvariant(ch));
        }
        return builder.ToString();
    }

    private static bool MatchesAppFolder(string folderToken, string appToken)
    {
        if (folderToken.Length < 3 || appToken.Length < 3) return false;
        if (string.Equals(folderToken, appToken, StringComparison.Ordinal)) return true;
        if (folderToken.Length <= appToken.Length || !folderToken.StartsWith(appToken, StringComparison.Ordinal)) return false;
        var suffix = folderToken[appToken.Length..];
        return suffix is "desktop" or "app" or "client" or "data" or "cache" or "settings" or "browser" or "launcher";
    }

    private static bool IsSafeLeftoverPath(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(full)) return false;
            var protectedRoots = new[]
            {
                Path.GetPathRoot(full),
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            };
            foreach (var root in protectedRoots.Where(root => !string.IsNullOrWhiteSpace(root)))
            {
                if (string.Equals(full, Path.GetFullPath(root!).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            var windowsRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrWhiteSpace(windowsRoot) &&
                full.StartsWith(Path.GetFullPath(windowsRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return false;
            var token = NormalizeMatchToken(Path.GetFileName(full));
            return token.Length >= 3 && !SharedLeftoverDirectoryNames.Contains(token);
        }
        catch { return false; }
    }

    public static IReadOnlyList<AppLeftoverModel> FindPotentialLeftovers(IEnumerable<InstalledProgramModel> programs)
    {
        var results = new List<AppLeftoverModel>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
        }.Where(Directory.Exists);

        foreach (var program in programs)
        {
            void AddIfExisting(string path, string kind)
            {
                if (!Directory.Exists(path) || !IsSafeLeftoverPath(path) || !seen.Add(Path.GetFullPath(path))) return;
                results.Add(new AppLeftoverModel { ProgramName = program.DisplayName, Path = path, Kind = kind });
            }

            if (!string.IsNullOrWhiteSpace(program.InstallLocation))
                AddIfExisting(program.InstallLocation, "Каталог установки");

            var nameToken = NormalizeMatchToken(program.DisplayName);
            if (nameToken.Length < 3) continue;
            foreach (var root in roots)
            {
                IEnumerable<string> topDirectories;
                try { topDirectories = Directory.EnumerateDirectories(root); } catch { continue; }
                foreach (var directory in topDirectories)
                {
                    var topToken = NormalizeMatchToken(Path.GetFileName(directory));
                    if (topToken.Length == 0 || SharedLeftoverDirectoryNames.Contains(topToken)) continue;
                    if (MatchesAppFolder(topToken, nameToken))
                    {
                        AddIfExisting(directory, "Данные приложения");
                        continue;
                    }
                    try
                    {
                        foreach (var child in Directory.EnumerateDirectories(directory))
                        {
                            var childToken = NormalizeMatchToken(Path.GetFileName(child));
                            if (childToken.Length < 3 || SharedLeftoverDirectoryNames.Contains(childToken)) continue;
                            if (MatchesAppFolder(childToken, nameToken) || string.Equals(topToken + childToken, nameToken, StringComparison.Ordinal))
                                AddIfExisting(child, "Данные приложения");
                        }
                    }
                    catch { }
                }
            }
        }

        return results.OrderBy(item => item.ProgramName).ThenBy(item => item.Path).ToList();
    }

    private static (string FileName, string Arguments) ParseUninstallCommand(string uninstallString)
    {
        if (string.IsNullOrWhiteSpace(uninstallString))
            throw new ArgumentException("Команда деинсталляции отсутствует.", nameof(uninstallString));

        string fileName = uninstallString;
        string args = string.Empty;
        if (uninstallString.StartsWith("\""))
        {
            int quoteIndex = uninstallString.IndexOf("\"", 1);
            if (quoteIndex != -1)
            {
                fileName = uninstallString.Substring(1, quoteIndex - 1);
                args = uninstallString.Substring(quoteIndex + 1).Trim();
            }
        }
        else
        {
            int exeIndex = uninstallString.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIndex != -1)
            {
                fileName = uninstallString.Substring(0, exeIndex + 4);
                args = uninstallString.Substring(exeIndex + 4).Trim();
            }
            else
            {
                int spaceIndex = uninstallString.IndexOf(' ');
                if (spaceIndex != -1)
                {
                    fileName = uninstallString.Substring(0, spaceIndex);
                    args = uninstallString.Substring(spaceIndex + 1).Trim();
                }
            }
        }

        if (Path.GetFileNameWithoutExtension(fileName).Equals("msiexec", StringComparison.OrdinalIgnoreCase))
            fileName = "msiexec.exe";

        return (fileName.Trim(), args.Trim());
    }

    public static async Task RestoreMicrosoftStoreAsync(Action<string, LogLevel> logCallback)
    {
        await Task.Run(() =>
        {
            try
            {
                logCallback?.Invoke("Начало восстановления Microsoft Store...", LogLevel.Command);
                UwpPackageService.RestoreMicrosoftStoreRegistrationAsync().GetAwaiter().GetResult();
                logCallback?.Invoke("Microsoft Store перерегистрирован.", LogLevel.Success);
            }
            catch (Exception ex)
            {
                logCallback?.Invoke($"Ошибка восстановления: {ex.Message}", LogLevel.Error);
                throw;
            }
        });
    }

    public static async Task RestoreAllDefaultUwpAppsAsync(Action<string, LogLevel> logCallback)
    {
        const string script = @"
$ErrorActionPreference = 'Stop'
$failed = @()
foreach ($p in (Get-AppxPackage | Where-Object { $_.InstallLocation })) {
    $manifest = Join-Path $p.InstallLocation 'AppxManifest.xml'
    if (-not (Test-Path -LiteralPath $manifest)) { continue }
    try { Add-AppxPackage -DisableDevelopmentMode -Register $manifest -ErrorAction Stop }
    catch { $failed += $p.Name }
}
if ($failed.Count -gt 0) { throw ('Не удалось перерегистрировать: ' + ($failed -join ', ')) }
";
        await RunPowerShellScriptAsync(script, logCallback, "Перерегистрация UWP приложений");
    }

    private static async Task RunPowerShellScriptAsync(string script, Action<string, LogLevel> logCallback, string operationName)
    {
        await Task.Run(() =>
        {
            try
            {
                logCallback?.Invoke($"Начало операции: {operationName}...", LogLevel.Command);
                using var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    }
                };
                process.StartInfo.ArgumentList.Add("-NoLogo");
                process.StartInfo.ArgumentList.Add("-NoProfile");
                process.StartInfo.ArgumentList.Add("-NonInteractive");
                process.StartInfo.ArgumentList.Add("-Command");
                process.StartInfo.ArgumentList.Add(script);
                if (!process.Start()) throw new InvalidOperationException("Не удалось запустить PowerShell.");
                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                process.WaitForExit();
                Task.WaitAll(stdoutTask, stderrTask);
                if (!string.IsNullOrWhiteSpace(stdoutTask.Result)) logCallback?.Invoke(stdoutTask.Result.Trim(), LogLevel.Info);
                if (!string.IsNullOrWhiteSpace(stderrTask.Result)) logCallback?.Invoke(stderrTask.Result.Trim(), LogLevel.Error);
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderrTask.Result)
                        ? $"PowerShell завершился с кодом {process.ExitCode}."
                        : stderrTask.Result.Trim());
                logCallback?.Invoke($"Операция завершена: {operationName}.", LogLevel.Success);
            }
            catch (Exception ex)
            {
                logCallback?.Invoke($"Ошибка операции «{operationName}»: {ex.Message}", LogLevel.Error);
                throw;
            }
        });
    }
}
