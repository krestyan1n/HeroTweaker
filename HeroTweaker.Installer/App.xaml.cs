using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace HeroTweaker.Installer
{
    public partial class App : Application
    {
        private bool _cleanupTempOnExit;

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

            InstallerArguments arguments;
            try
            {
                arguments = InstallerArguments.Parse(e.Args);
            }
            catch (Exception ex)
            {
                LogStartupError(ex);
                Shutdown(2);
                return;
            }

#if UNINSTALLER_ONLY
            bool uninstallMode = true;
            bool uninstallerBuild = true;
#else
            bool uninstallMode = arguments.Uninstall;
            bool uninstallerBuild = false;
#endif

            _cleanupTempOnExit = arguments.FromTemp;

            if (uninstallMode)
            {
                string targetDirectory = InstallerEngine.ResolveUninstallDirectory(arguments.InstallDirectory, out bool targetFound);
                string currentExe = InstallerEngine.GetCurrentExecutablePath();

                if (!arguments.FromTemp && !arguments.Silent && !string.IsNullOrWhiteSpace(targetDirectory)
                    && InstallerEngine.IsPathInside(currentExe, targetDirectory))
                {
                    try
                    {
                        InstallerEngine.RelaunchUninstallerFromTemp(currentExe, targetDirectory, arguments);
                        Shutdown(0);
                        return;
                    }
                    catch
                    {
                        // If relaunch is unavailable, the in-place uninstaller still schedules cleanup of its own folder.
                    }
                }

                if (arguments.Silent)
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    int exitCode = await Task.Run(() => RunSilentUninstall(arguments));
                    Shutdown(exitCode);
                    return;
                }

                ShutdownMode = ShutdownMode.OnMainWindowClose;
                var uninstallWindow = new MainWindow(arguments, null, true, uninstallerBuild);
                MainWindow = uninstallWindow;
                uninstallWindow.Show();
                return;
            }

            if (arguments.Silent)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                int exitCode = await Task.Run(() => RunSilentInstall(arguments));
                Shutdown(exitCode);
                return;
            }

            ShutdownMode = ShutdownMode.OnMainWindowClose;
            InstallerMetadata metadata = InstallerMetadata.LoadEmbedded();
            var window = new MainWindow(arguments, metadata, false, false);
            MainWindow = window;
            window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_cleanupTempOnExit)
            {
                try { InstallerEngine.ScheduleDirectoryCleanup(Path.GetDirectoryName(InstallerEngine.GetCurrentExecutablePath())); }
                catch { }
            }
            base.OnExit(e);
        }

        private static int RunSilentInstall(InstallerArguments arguments)
        {
            var log = new InstallerLog("install-silent");
            try
            {
                InstallerMetadata metadata = InstallerMetadata.LoadEmbedded();
                if (metadata == null)
                    throw new InvalidOperationException("Установочный пакет не встроен в этот файл. Соберите установщик через scripts/Build-Installer.ps1.");

                string installDirectory = !string.IsNullOrWhiteSpace(arguments.InstallDirectory)
                    ? arguments.InstallDirectory
                    : InstallerEngine.GetDefaultInstallDirectory();

                var existing = InstallationRegistration.Read();
                if (string.IsNullOrWhiteSpace(arguments.InstallDirectory) && existing != null
                    && !string.IsNullOrWhiteSpace(existing.InstallLocation)
                    && Directory.Exists(existing.InstallLocation))
                {
                    installDirectory = existing.InstallLocation;
                }

                var engine = new InstallerEngine(metadata, log);
                var request = new InstallRequest
                {
                    InstallDirectory = installDirectory,
                    CreateDesktopShortcut = arguments.DesktopShortcut,
                    CreateStartMenuShortcut = arguments.StartMenuShortcut,
                    LaunchAfterInstall = false,
                    InstallWebView2 = arguments.InstallWebView2 ?? true
                };

                InstallResult result = engine.Install(request, null);
                if (arguments.LaunchAfterInstall == true)
                    InstallerEngine.LaunchApplication(result.InstallDirectory);

                log.Info("Silent installation completed successfully.");
                return 0;
            }
            catch (Exception ex)
            {
                log.Error("Silent installation failed: " + ex);
                return 1;
            }
        }

        private static int RunSilentUninstall(InstallerArguments arguments)
        {
            var log = new InstallerLog("uninstall-silent");
            try
            {
                string target = InstallerEngine.ResolveUninstallDirectory(arguments.InstallDirectory, out bool found);
                if (!found || string.IsNullOrWhiteSpace(target))
                {
                    log.Warn("HeroTweaker is not installed; nothing to remove.");
                    return 0;
                }

                var engine = new InstallerEngine(null, log);
                var request = new UninstallRequest
                {
                    InstallDirectory = target,
                    DeleteUserData = arguments.RemoveUserData
                };
                engine.Uninstall(request, null);
                log.Info("Silent uninstall completed successfully.");
                return 0;
            }
            catch (Exception ex)
            {
                log.Error("Silent uninstall failed: " + ex);
                return 1;
            }
        }

        private static void LogStartupError(Exception ex)
        {
            try
            {
                new InstallerLog("startup").Error("Installer startup failed: " + ex);
            }
            catch { }
        }
    }
}
