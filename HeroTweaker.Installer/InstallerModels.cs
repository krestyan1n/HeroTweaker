using System;
using System.Collections.Generic;

namespace HeroTweaker.Installer
{
    public sealed class InstallerProgress
    {
        public double Percent { get; set; }
        public string Status { get; set; }
        public string LogLine { get; set; }
    }

    public sealed class InstallRequest
    {
        public string InstallDirectory { get; set; }
        public bool CreateDesktopShortcut { get; set; }
        public bool CreateStartMenuShortcut { get; set; }
        public bool LaunchAfterInstall { get; set; }
        public bool InstallWebView2 { get; set; }
    }

    public sealed class UninstallRequest
    {
        public string InstallDirectory { get; set; }
        public bool DeleteUserData { get; set; }
    }

    public sealed class InstallResult
    {
        public bool WasUpdate { get; set; }
        public string InstallDirectory { get; set; }
        public string Version { get; set; }
        public int FileCount { get; set; }
        public string WebView2Warning { get; set; }
        public string LogPath { get; set; }
        public bool DesktopShortcutCreated { get; set; }
        public bool StartMenuShortcutCreated { get; set; }
    }

    public sealed class UninstallResult
    {
        public string InstallDirectory { get; set; }
        public bool RemovedUserData { get; set; }
        public string LogPath { get; set; }
        public List<string> Warnings { get; set; } = new List<string>();
    }

    public sealed class InstalledApplicationInfo
    {
        public string Version { get; set; }
        public string InstallLocation { get; set; }
        public string UninstallString { get; set; }
        public bool RegistryFound { get; set; }
    }

    public sealed class InstallException : Exception
    {
        public InstallException(string message, Exception innerException = null) : base(message, innerException) { }
    }
}
