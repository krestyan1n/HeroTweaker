using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace HeroTweaker.Installer
{
    public static class SystemChecks
    {
        public static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static string GetUnsupportedSystemReason()
        {
            if (!Environment.Is64BitOperatingSystem)
                return "HeroTweaker требует 64-разрядную версию Windows.";
            if (Environment.OSVersion.Version.Major < 10)
                return "HeroTweaker поддерживает Windows 10 и Windows 11.";
            return null;
        }
    }

    public static class ShortcutIntegration
    {
        public static string DesktopShortcutPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "HeroTweaker.lnk");

        public static string StartMenuShortcutPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "HeroTweaker.lnk");

        public static IEnumerable<string> AllKnownShortcutPaths()
        {
            var paths = new List<string>();
            string commonDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            string userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string commonPrograms = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
            string userPrograms = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            foreach (string directory in new[] { commonDesktop, userDesktop, commonPrograms, userPrograms })
            {
                if (!string.IsNullOrWhiteSpace(directory))
                    paths.Add(Path.Combine(directory, "HeroTweaker.lnk"));
            }
            return paths;
        }

        public static void Create(string shortcutPath, string targetPath, string workingDirectory, string description)
        {
            string directory = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
                throw new InvalidOperationException("Не удалось создать ярлык: компонент WScript.Shell недоступен.");

            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                if (shortcut == null) throw new InvalidOperationException("Не удалось создать ярлык: " + shortcutPath);
                Type shortcutType = shortcut.GetType();
                string iconFile = Path.Combine(workingDirectory, "Hero.ico");
                string iconLocation = File.Exists(iconFile) ? iconFile + ",0" : targetPath + ",0";
                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDirectory });
                shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconLocation });
                shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (shortcut != null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }
        }

        public static bool DeleteIfExists(string shortcutPath)
        {
            try
            {
                if (!File.Exists(shortcutPath)) return false;
                File.Delete(shortcutPath);
                return true;
            }
            catch
            {
                return false;
            }
        }

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);


        public static void NotifyShellChanged()
        {
            try { SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero); } catch { }
            try
            {
                using (Process process = Process.Start(new ProcessStartInfo
                {
                    FileName = "ie4uinit.exe",
                    Arguments = "-show",
                    CreateNoWindow = true,
                    UseShellExecute = false
                }))
                {
                    process?.WaitForExit(2000);
                }
            }
            catch { }
        }
    }

    public sealed class WebView2InstallResult
    {
        public bool Installed { get; set; }
        public string Warning { get; set; }
    }

    public static class WebView2Integration
    {
        private const string RuntimeClientGuid = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        private const string BootstrapperUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
        private const long MaxBootstrapperBytes = 20L * 1024 * 1024;

        public static string GetInstalledVersion()
        {
            try
            {
                string subKey = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\" + RuntimeClientGuid;
                foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                {
                    foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
                    {
                        try
                        {
                            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                            using (RegistryKey key = baseKey.OpenSubKey(subKey, false))
                            {
                                if (key == null) continue;
                                string version = Convert.ToString(key.GetValue("pv", null));
                                if (!string.IsNullOrWhiteSpace(version) && version != "0.0.0.0" && version != "0.0.0")
                                    return version;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }

            try
            {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "EdgeWebView", "Application");
                if (Directory.Exists(root))
                {
                    foreach (string directory in Directory.GetDirectories(root))
                    {
                        string name = Path.GetFileName(directory);
                        if (Version.TryParse(name, out Version parsed) && parsed.Major > 0)
                            return name;
                    }
                }
            }
            catch { }
            return null;
        }

        public static WebView2InstallResult TryInstallRuntime(Action<string> log, Action<string> reportStatus)
        {
            var result = new WebView2InstallResult();
            string installerPath = Path.Combine(Path.GetTempPath(), "HeroTweaker", "Prerequisites", "MicrosoftEdgeWebView2Setup.exe");
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string directory = Path.GetDirectoryName(installerPath);
                Directory.CreateDirectory(directory);

                reportStatus?.Invoke("Загрузка официального установщика WebView2 Runtime…");
                log("Downloading WebView2 Evergreen Bootstrapper from " + BootstrapperUrl);
                using (var handler = new HttpClientHandler { AllowAutoRedirect = true })
                using (var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3) })
                using (HttpResponseMessage response = client.GetAsync(BootstrapperUrl, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                {
                    response.EnsureSuccessStatusCode();
                    if (response.RequestMessage == null || response.RequestMessage.RequestUri == null || response.RequestMessage.RequestUri.Scheme != Uri.UriSchemeHttps)
                        throw new InvalidDataException("Установщик WebView2 должен загружаться только по HTTPS.");
                    if (response.Content.Headers.ContentLength.HasValue && response.Content.Headers.ContentLength.Value > MaxBootstrapperBytes)
                        throw new InvalidDataException("Размер установщика WebView2 превышает допустимый предел.");

                    using (Stream input = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                    using (var output = new FileStream(installerPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024))
                    {
                        byte[] buffer = new byte[64 * 1024];
                        long total = 0;
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            total += read;
                            if (total > MaxBootstrapperBytes)
                                throw new InvalidDataException("Размер установщика WebView2 превышает допустимый предел.");
                            output.Write(buffer, 0, read);
                        }
                    }
                }

                if (!HasTrustedMicrosoftSignature(installerPath))
                    throw new InvalidDataException("Подпись установщика WebView2 не прошла проверку Microsoft Authenticode.");

                reportStatus?.Invoke("Установка Microsoft Edge WebView2 Runtime…");
                log("Running WebView2 bootstrapper with /silent /install");
                var startInfo = new ProcessStartInfo
                {
                    FileName = installerPath,
                    Arguments = "/silent /install",
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(installerPath),
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (Process process = Process.Start(startInfo))
                {
                    if (process == null) throw new InvalidOperationException("Windows не запустила установщик WebView2.");
                    if (!process.WaitForExit(300000))
                    {
                        try { process.Kill(); } catch { }
                        throw new TimeoutException("Установщик WebView2 не завершился за 5 минут.");
                    }
                    if (process.ExitCode != 0)
                        throw new InvalidOperationException("Установщик WebView2 завершился с кодом " + process.ExitCode + ".");
                }

                string version = GetInstalledVersion();
                if (string.IsNullOrWhiteSpace(version))
                    throw new InvalidOperationException("Установщик WebView2 завершился, но Runtime пока не определяется. Возможно, требуется перезагрузка.");

                result.Installed = true;
                log("WebView2 Runtime installed: " + version);
                return result;
            }
            catch (Exception ex)
            {
                result.Warning = "Не удалось автоматически установить WebView2 Runtime. HeroTweaker попробует установить его при первом запуске или вы можете установить его вручную. Подробности: " + ex.Message;
                log("WebView2 automatic installation failed: " + ex.Message);
                return result;
            }
            finally
            {
                try { if (File.Exists(installerPath)) File.Delete(installerPath); } catch { }
            }
        }

        private static bool HasTrustedMicrosoftSignature(string path)
        {
            try
            {
                using (X509Certificate signer = X509Certificate.CreateFromSignedFile(path))
                {
                    string subject = signer.Subject ?? string.Empty;
                    if (subject.IndexOf("O=Microsoft Corporation", StringComparison.OrdinalIgnoreCase) < 0)
                        return false;
                }

                var fileInfo = new WinTrustFileInfo(path);
                IntPtr fileInfoPointer = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
                try
                {
                    Marshal.StructureToPtr(fileInfo, fileInfoPointer, false);
                    var data = new WinTrustData(fileInfoPointer);
                    var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
                    return WinVerifyTrust(IntPtr.Zero, ref action, ref data) == 0;
                }
                finally
                {
                    Marshal.DestroyStructure<WinTrustFileInfo>(fileInfoPointer);
                    Marshal.FreeHGlobal(fileInfoPointer);
                }
            }
            catch
            {
                return false;
            }
        }

        [DllImport("wintrust.dll", ExactSpelling = true, PreserveSig = true, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid actionId, ref WinTrustData trustData);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustFileInfo
        {
            public uint Size;
            public string FilePath;
            public IntPtr FileHandle;
            public IntPtr KnownSubject;

            public WinTrustFileInfo(string path)
            {
                Size = (uint)Marshal.SizeOf<WinTrustFileInfo>();
                FilePath = path;
                FileHandle = IntPtr.Zero;
                KnownSubject = IntPtr.Zero;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustData
        {
            public uint Size;
            public IntPtr PolicyCallbackData;
            public IntPtr SipClientData;
            public uint UiChoice;
            public uint RevocationChecks;
            public uint UnionChoice;
            public IntPtr FileInfo;
            public uint StateAction;
            public IntPtr StateData;
            public string UrlReference;
            public uint ProviderFlags;
            public uint UiContext;

            public WinTrustData(IntPtr fileInfo)
            {
                Size = (uint)Marshal.SizeOf<WinTrustData>();
                PolicyCallbackData = IntPtr.Zero;
                SipClientData = IntPtr.Zero;
                UiChoice = 2;
                RevocationChecks = 0;
                UnionChoice = 1;
                FileInfo = fileInfo;
                StateAction = 0;
                StateData = IntPtr.Zero;
                UrlReference = null;
                ProviderFlags = 0x00001000;
                UiContext = 0;
            }
        }
    }
}
