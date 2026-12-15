using System;

namespace HeroTweaker.Installer
{
    public sealed class InstallerArguments
    {
        public bool Silent { get; private set; }
        public bool Uninstall { get; private set; }
        public bool FromTemp { get; private set; }
        public bool RemoveUserData { get; private set; }
        public string InstallDirectory { get; private set; }
        public bool DesktopShortcut { get; private set; } = true;
        public bool StartMenuShortcut { get; private set; } = true;
        public bool? LaunchAfterInstall { get; private set; }
        public bool? InstallWebView2 { get; private set; }

        public static InstallerArguments Parse(string[] args)
        {
            var result = new InstallerArguments();
            if (args == null) return result;

            for (int i = 0; i < args.Length; i++)
            {
                string raw = args[i] ?? string.Empty;
                if (string.IsNullOrWhiteSpace(raw)) continue;

                string normalized = raw.Trim().Trim('"');
                string key = normalized;
                string value = null;
                int equalsIndex = normalized.IndexOf('=');
                if (equalsIndex > 0)
                {
                    key = normalized.Substring(0, equalsIndex);
                    value = normalized.Substring(equalsIndex + 1).Trim('"');
                }

                string lower = key.ToLowerInvariant();
                switch (lower)
                {
                    case "/silent":
                    case "-silent":
                    case "--silent":
                    case "/s":
                    case "-s":
                    case "/quiet":
                    case "/q":
                        result.Silent = true;
                        break;
                    case "/uninstall":
                    case "-uninstall":
                    case "--uninstall":
                    case "/u":
                        result.Uninstall = true;
                        break;
                    case "/from-temp":
                    case "--from-temp":
                        result.FromTemp = true;
                        break;
                    case "/remove-user-data":
                        result.RemoveUserData = true;
                        break;
                    case "/launch":
                        result.LaunchAfterInstall = true;
                        break;
                    case "/no-launch":
                        result.LaunchAfterInstall = false;
                        break;
                    case "/install-webview2":
                        result.InstallWebView2 = true;
                        break;
                    case "/no-webview2":
                        result.InstallWebView2 = false;
                        break;
                    case "/no-desktop-shortcut":
                        result.DesktopShortcut = false;
                        break;
                    case "/no-start-menu-shortcut":
                        result.StartMenuShortcut = false;
                        break;
                    case "/dir":
                    case "/d":
                    case "/installpath":
                        if (value == null && i + 1 < args.Length)
                        {
                            i++;
                            value = args[i];
                        }
                        if (!string.IsNullOrWhiteSpace(value))
                            result.InstallDirectory = value.Trim().Trim('"');
                        break;
                    default:
                        if (lower.StartsWith("/dir=", StringComparison.Ordinal))
                        {
                            string inlineValue = normalized.Substring(normalized.IndexOf('=') + 1).Trim('"');
                            if (!string.IsNullOrWhiteSpace(inlineValue))
                                result.InstallDirectory = inlineValue;
                        }
                        break;
                }
            }

            return result;
        }

        public string ToCommandLineArguments(string installDirectory, bool includeSilent)
        {
            var builder = new System.Text.StringBuilder();
            if (Uninstall) builder.Append("/uninstall ");
            if (FromTemp) builder.Append("/from-temp ");
            if (includeSilent || Silent) builder.Append("/silent ");
            if (RemoveUserData) builder.Append("/remove-user-data ");
            if (!string.IsNullOrWhiteSpace(installDirectory))
                builder.Append("/dir=\"").Append(installDirectory).Append("\" ");
            return builder.ToString().Trim();
        }
    }
}
