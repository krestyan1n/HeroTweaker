using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using HeroTweaker.Core.Models;

namespace HeroTweaker.Core.Services;

public static class StartupService
{
    private const string ApprovedRunPathUser = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedRunPathMachine = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedRun32PathUser = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    private const string ApprovedRun32PathMachine = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";

    public static async Task<List<StartupItemModel>> GetStartupItemsAsync()
    {
        return await Task.Run(() =>
        {
            var items = new List<StartupItemModel>();

            // 1. HKCU Run
            ScanRegistryRun(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", items, true, ApprovedRunPathUser, "Реестр (User Run)");

            // 2. HKLM Run
            ScanRegistryRun(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", items, false, ApprovedRunPathMachine, "Реестр (System Run)");

            // 3. HKLM WOW6432Node Run (32-битные записи — отдельный раздел StartupApproved\Run32)
            ScanRegistryRun(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", items, false, ApprovedRun32PathMachine, "Реестр (System Run 32-бит)");

            // 4. RunOnce (User и System + 32-бит)
            ScanRegistryRun(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\RunOnce", items, true, ApprovedRunPathUser, "Реестр (User RunOnce)");
            ScanRegistryRun(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", items, false, ApprovedRunPathMachine, "Реестр (System RunOnce)");
            ScanRegistryRun(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce", items, false, ApprovedRun32PathMachine, "Реестр (System RunOnce 32-бит)");

            // 5. Папки Startup
            ScanFolderStartup(Environment.GetFolderPath(Environment.SpecialFolder.Startup), items, true);
            ScanFolderStartup(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), items, false);

            return items.OrderBy(i => i.Impact == StartupImpact.High ? 0 : (i.Impact == StartupImpact.Medium ? 1 : 2))
                        .ThenBy(i => i.Name)
                        .ToList();
        });
    }

    private static void ScanRegistryRun(RegistryHive hive, string path, List<StartupItemModel> list, bool isCurrentUser, string approvedPath, string locationLabel)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var key = baseKey.OpenSubKey(path);
            if (key == null) return;

            using var approvedKey = baseKey.OpenSubKey(approvedPath);

            foreach (var valName in key.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(valName)) continue;

                string command = key.GetValue(valName)?.ToString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(command)) continue;

                bool isEnabled = true;
                if (approvedKey != null)
                {
                    var approvedVal = approvedKey.GetValue(valName) as byte[];
                    if (approvedVal != null && approvedVal.Length > 0 && approvedVal[0] % 2 != 0)
                    {
                        isEnabled = false;
                    }
                }

                var item = new StartupItemModel
                {
                    Id = $"{hive}_{path}_{valName}",
                    Name = valName,
                    Command = command,
                    Location = locationLabel,
                    RegistryKeyPath = path,
                    IsRegistry = true,
                    IsCurrentUser = isCurrentUser,
                    IsEnabled = isEnabled,
                    Impact = EvaluateImpact(valName, command),
                    Publisher = ExtractPublisher(command)
                };

                if (!list.Any(i => i.Name.Equals(valName, StringComparison.OrdinalIgnoreCase)
                    && i.Command.Equals(command, StringComparison.OrdinalIgnoreCase)
                    && i.Location.Equals(locationLabel, StringComparison.OrdinalIgnoreCase)))
                {
                    list.Add(item);
                }
            }
        }
        catch { }
    }

    private static void ScanFolderStartup(string folderPath, List<StartupItemModel> list, bool isUser)
    {
        try
        {
            if (!Directory.Exists(folderPath)) return;

            var di = new DirectoryInfo(folderPath);
            foreach (var file in di.EnumerateFiles())
            {
                string fileName = file.Name;

                // Отключённый ярлык носит суффикс ".lnk.disabled" / ".url.disabled" / ".bat.disabled",
                // поэтому отсекаем этот суффикс, оставляя возможность повторно включить элемент.
                string baseName = fileName;
                bool isDisabled = false;
                if (fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                {
                    baseName = fileName.Substring(0, fileName.Length - ".disabled".Length);
                    isDisabled = true;
                }

                string ext = Path.GetExtension(baseName);
                if (!ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".url", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".bat", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string name = Path.GetFileNameWithoutExtension(baseName);

                list.Add(new StartupItemModel
                {
                    Id = file.FullName,
                    Name = name,
                    Command = file.FullName,
                    Location = isUser ? "Папка автозагрузки (User)" : "Папка автозагрузки (All Users)",
                    IsRegistry = false,
                    ShortcutFilePath = file.FullName,
                    IsEnabled = !isDisabled,
                    Impact = StartupImpact.Medium,
                    Publisher = "Локальный ярлык"
                });
            }
        }
        catch { }
    }

    public static async Task SetStartupItemStateAsync(StartupItemModel item, bool enable)
    {
        await Task.Run(() =>
        {
            if (item.IsRegistry)
            {
                var hive = item.IsCurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                string approvedPath = GetApprovedRunPath(item);

                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
                using var approvedKey = baseKey.CreateSubKey(approvedPath);
                if (approvedKey != null)
                {
                    byte[] val = enable
                        ? new byte[] { 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }
                        : new byte[] { 0x03, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
                    approvedKey.SetValue(item.Name, val, RegistryValueKind.Binary);
                }
            }
            else if (!string.IsNullOrEmpty(item.ShortcutFilePath))
            {
                if (enable && item.ShortcutFilePath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                {
                    string newPath = item.ShortcutFilePath.Substring(0, item.ShortcutFilePath.Length - ".disabled".Length);
                    File.Move(item.ShortcutFilePath, newPath, true);
                    item.ShortcutFilePath = newPath;
                }
                else if (!enable && !item.ShortcutFilePath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                {
                    string newPath = item.ShortcutFilePath + ".disabled";
                    File.Move(item.ShortcutFilePath, newPath, true);
                    item.ShortcutFilePath = newPath;
                }
            }

            item.IsEnabled = enable;
        });
    }

    private static string GetApprovedRunPath(StartupItemModel item)
    {
        // 32-битные записи вызов (+ RunOnce) получают отдельный раздел StartupApproved\Run32.
        // Записи RunOnce текущего пользователя используют обычный раздел Run.
        bool isRunOnce = item.Location.Contains("RunOnce", StringComparison.OrdinalIgnoreCase);
        bool is32Bit = item.Location.Contains("32", StringComparison.OrdinalIgnoreCase);

        if (item.IsCurrentUser)
        {
            if (is32Bit) return ApprovedRun32PathUser;
            return ApprovedRunPathUser;
        }

        if (is32Bit) return ApprovedRun32PathMachine;
        if (isRunOnce) return ApprovedRunPathMachine;
        return ApprovedRunPathMachine;
    }

    private static StartupImpact EvaluateImpact(string name, string command)
    {
        string combined = $"{name} {command}".ToLowerInvariant();
        if (combined.Contains("epicgames") || combined.Contains("steam") || combined.Contains("discord") ||
            combined.Contains("spotify") || combined.Contains("telegram") || combined.Contains("update") ||
            combined.Contains("edge") || combined.Contains("chrome"))
        {
            return StartupImpact.High;
        }
        if (combined.Contains("onedrive") || combined.Contains("security") || combined.Contains("audio") || combined.Contains("realtek"))
        {
            return StartupImpact.Medium;
        }
        return StartupImpact.Low;
    }

    private static string ExtractPublisher(string command)
    {
        try
        {
            string clean = command.Trim('\"');
            int exeIdx = clean.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx != -1) clean = clean.Substring(0, exeIdx + 4);

            if (File.Exists(clean))
            {
                var info = FileVersionInfo.GetVersionInfo(clean);
                if (!string.IsNullOrWhiteSpace(info.CompanyName))
                    return info.CompanyName;
            }
        }
        catch { }
        return "Сторонний разработчик";
    }
}