using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace HeroTweaker.Core.Services;

public static class ShortcutIconService
{
    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHChangeNotify")]
    private static extern void SHChangeNotifyPath(int wEventId, uint uFlags, string dwItem1, string? dwItem2);

    private const int SHCNE_UPDATEITEM = 0x00002000;
    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;
    private const uint SHCNF_PATHW = 0x0005;

    public static int EnsureShortcutIcons()
    {
        try
        {
            string baseDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                exePath = Path.Combine(baseDirectory, "HeroTweaker.exe");
            if (!File.Exists(exePath)) return 0;

            string iconFile = Path.Combine(baseDirectory, "Hero.ico");
            string iconLocation = File.Exists(iconFile) ? iconFile + ",0" : exePath + ",0";

            var candidatePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Environment.SpecialFolder folder in new[]
                     {
                         Environment.SpecialFolder.CommonDesktopDirectory,
                         Environment.SpecialFolder.DesktopDirectory,
                         Environment.SpecialFolder.CommonPrograms,
                         Environment.SpecialFolder.Programs
                     })
            {
                string directory = Environment.GetFolderPath(folder);
                if (!string.IsNullOrWhiteSpace(directory))
                    candidatePaths.Add(Path.Combine(directory, "HeroTweaker.lnk"));
            }
            string? userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                candidatePaths.Add(Path.Combine(userProfile,
                    @"AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar\HeroTweaker.lnk"));
            }

            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return 0;

            int changed = 0;
            object? shell = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                if (shell == null) return 0;

                foreach (string shortcutPath in candidatePaths)
                {
                    if (!File.Exists(shortcutPath)) continue;
                    object? shortcut = null;
                    try
                    {
                        shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                            new object[] { shortcutPath });
                        if (shortcut == null) continue;
                        Type shortcutType = shortcut.GetType();
                        string targetPath = Convert.ToString(shortcutType.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null)) ?? string.Empty;
                        string currentIcon = Convert.ToString(shortcutType.InvokeMember("IconLocation", BindingFlags.GetProperty, null, shortcut, null)) ?? string.Empty;
                        if (!string.IsNullOrWhiteSpace(targetPath) &&
                            !string.Equals(Path.GetFullPath(targetPath), Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        if (string.Equals(currentIcon, iconLocation, StringComparison.OrdinalIgnoreCase)) continue;

                        shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconLocation });
                        shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                        changed++;
                        try { SHChangeNotifyPath(SHCNE_UPDATEITEM, SHCNF_PATHW, shortcutPath, null); } catch { }
                    }
                    catch { }
                    finally
                    {
                        if (shortcut != null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
                    }
                }
            }
            finally
            {
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }

            if (changed > 0)
            {
                try { SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero); } catch { }
                try
                {
                    using var process = Process.Start(new ProcessStartInfo
                    {
                        FileName = "ie4uinit.exe",
                        Arguments = "-show",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    });
                    process?.WaitForExit(2000);
                }
                catch { }
            }
            return changed;
        }
        catch
        {
            return 0;
        }
    }
}
