using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace HeroTweaker.Installer
{
    public sealed class RegistryValueBackup
    {
        public object Value { get; set; }
        public RegistryValueKind Kind { get; set; }
    }

    public sealed class RegistryBackup
    {
        public bool KeyExisted { get; set; }
        public Dictionary<string, RegistryValueBackup> Values { get; set; } = new Dictionary<string, RegistryValueBackup>();
    }

    public static class InstallationRegistration
    {
        public const string UninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\HeroTweaker";
        public const string DisplayName = "HeroTweaker";
        public const string Publisher = "HeroTweaker";
        public const string ProjectUrl = "https://github.com/krestyan1n/HeroTweaker/releases";
        public const string UninstallerFileName = "HeroTweaker.Uninstall.exe";

        public static InstalledApplicationInfo Read()
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey key = baseKey.OpenSubKey(UninstallSubKey, false))
                {
                    if (key == null) return null;
                    return new InstalledApplicationInfo
                    {
                        Version = Convert.ToString(key.GetValue("DisplayVersion", null)),
                        InstallLocation = Convert.ToString(key.GetValue("InstallLocation", null)),
                        UninstallString = Convert.ToString(key.GetValue("UninstallString", null)),
                        RegistryFound = true
                    };
                }
            }
            catch
            {
                return null;
            }
        }

        public static RegistryBackup CaptureBackup()
        {
            var backup = new RegistryBackup();
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey key = baseKey.OpenSubKey(UninstallSubKey, false))
                {
                    if (key == null) return backup;
                    backup.KeyExisted = true;
                    foreach (string name in key.GetValueNames())
                    {
                        try
                        {
                            RegistryValueKind kind = key.GetValueKind(name);
                            object value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                            backup.Values[name] = new RegistryValueBackup { Value = value, Kind = kind };
                        }
                        catch
                        {
                            // Skip unreadable values in the backup; the key itself can still be restored.
                        }
                    }
                }
            }
            catch
            {
            }
            return backup;
        }

        public static void Register(string installDirectory, string version)
        {
            string installDir = Path.GetFullPath(installDirectory);
            string uninstallerPath = Path.Combine(installDir, UninstallerFileName);
            long directoryBytes = 0;
            try
            {
                foreach (string file in Directory.GetFiles(installDir, "*", SearchOption.AllDirectories))
                {
                    try { directoryBytes += new FileInfo(file).Length; } catch { }
                }
            }
            catch { }

            int estimatedSizeKb = (int)Math.Min(int.MaxValue, Math.Max(1, directoryBytes / 1024));

            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey key = baseKey.CreateSubKey(UninstallSubKey))
            {
                if (key == null) throw new InvalidOperationException("Не удалось открыть раздел реестра для регистрации HeroTweaker.");
                key.SetValue("DisplayName", DisplayName, RegistryValueKind.String);
                key.SetValue("DisplayVersion", version ?? string.Empty, RegistryValueKind.String);
                key.SetValue("Publisher", Publisher, RegistryValueKind.String);
                key.SetValue("DisplayIcon", Path.Combine(installDir, "HeroTweaker.exe") + ",0", RegistryValueKind.String);
                key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
                key.SetValue("UninstallString", "\"" + uninstallerPath + "\"", RegistryValueKind.String);
                key.SetValue("QuietUninstallString", "\"" + uninstallerPath + "\" /silent", RegistryValueKind.String);
                key.SetValue("EstimatedSize", estimatedSizeKb, RegistryValueKind.DWord);
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"), RegistryValueKind.String);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("URLInfoAbout", ProjectUrl, RegistryValueKind.String);
                key.SetValue("Comments", "Системная утилита Windows HeroTweaker", RegistryValueKind.String);
            }
        }

        public static void RestoreBackup(RegistryBackup backup)
        {
            if (backup == null) return;
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            {
                if (!backup.KeyExisted)
                {
                    try { baseKey.DeleteSubKeyTree(UninstallSubKey, false); } catch { }
                    return;
                }

                using (RegistryKey key = baseKey.CreateSubKey(UninstallSubKey))
                {
                    if (key == null) return;
                    var existingNames = new List<string>(key.GetValueNames());
                    foreach (string name in existingNames)
                    {
                        if (!backup.Values.ContainsKey(name))
                        {
                            try { key.DeleteValue(name, false); } catch { }
                        }
                    }
                    foreach (KeyValuePair<string, RegistryValueBackup> pair in backup.Values)
                    {
                        try
                        {
                            RegistryValueKind kind = pair.Value.Kind == RegistryValueKind.Unknown ? RegistryValueKind.String : pair.Value.Kind;
                            key.SetValue(pair.Key, pair.Value.Value ?? string.Empty, kind);
                        }
                        catch { }
                    }
                }
            }
        }

        public static void Remove()
        {
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            {
                baseKey.DeleteSubKeyTree(UninstallSubKey, false);
            }
        }
    }
}
