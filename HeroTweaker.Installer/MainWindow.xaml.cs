using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;

namespace HeroTweaker.Installer
{
    public partial class MainWindow : Window
    {
        private readonly InstallerArguments _arguments;
        private readonly InstallerMetadata _metadata;
        private readonly bool _startedInUninstall;
        private readonly InstallerLog _log;
        private readonly InstallerEngine _engine;

        private InstalledApplicationInfo _existing;
        private string _installDirectory;
        private string _uninstallTarget;
        private bool _isUpdate;
        private bool _isBusy;
        private bool _launchAfterInstall;
        private string _logOperation;

        public MainWindow(InstallerArguments arguments, InstallerMetadata metadata, bool startInUninstall, bool uninstallerBuild)
        {
            InitializeComponent();
            _arguments = arguments ?? new InstallerArguments();
            _metadata = metadata;
            _startedInUninstall = startInUninstall;
            _log = new InstallerLog(startInUninstall ? "uninstall" : "install");
            _engine = new InstallerEngine(metadata, _log);

            if (_metadata != null) HeaderVersionText.Text = "v" + _metadata.DisplayVersion + "  ·  Windows x64";
            if (startInUninstall || uninstallerBuild)
                PrepareUninstallerMode();
            else
                PrepareInstallMode();
        }

        private void PrepareInstallMode()
        {
            InstallStepsPanel.Visibility = Visibility.Visible;
            UninstallStepsPanel.Visibility = Visibility.Collapsed;

            if (_metadata == null)
            {
                HeaderVersionText.Text = "—";
                ShowError(
                    "Установщик собран не полностью",
                    "В этот файл установщика не встроен установочный пакет HeroTweaker.",
                    "Соберите установщик командой scripts/Build-Installer.ps1.",
                    null);
                return;
            }

            if (!SystemChecks.IsAdministrator())
            {
                ShowError("Требуются права администратора", "Установщик должен быть запущен с правами администратора.", "Перезапустите setup-файл и подтвердите запрос UAC.", null);
                return;
            }

            string unsupportedReason = SystemChecks.GetUnsupportedSystemReason();
            if (unsupportedReason != null)
            {
                ShowError("Система не поддерживается", unsupportedReason, "Установка HeroTweaker невозможна на этой системе.", null);
                return;
            }

            _existing = DetectExistingInstallation();
            _installDirectory = _existing != null
                ? InstallerEngine.NormalizeDirectoryPath(_existing.InstallLocation)
                : InstallerEngine.GetDefaultInstallDirectory();
            if (!string.IsNullOrWhiteSpace(_arguments.InstallDirectory) && _existing == null)
                _installDirectory = _arguments.InstallDirectory.Trim().Trim('"');
            _isUpdate = _existing != null;

            ConfigureWelcome();
            ConfigureOptionsDefaults();
            ShowPage(WelcomePage);
            SetStep(1);
        }

        private void PrepareUninstallerMode()
        {
            InstallStepsPanel.Visibility = Visibility.Collapsed;
            UninstallStepsPanel.Visibility = Visibility.Visible;

            string target = InstallerEngine.ResolveUninstallDirectory(_arguments.InstallDirectory, out bool found);
            if (!found || string.IsNullOrWhiteSpace(target))
            {
                HeaderVersionText.Text = "—";
                ShowError(
                    "HeroTweaker не найден",
                    "Установка HeroTweaker на этом компьютере не найдена или уже удалена.",
                    "Удалять нечего.",
                    null);
                return;
            }

            _uninstallTarget = target;
            InstalledApplicationInfo registered = InstallationRegistration.Read();
            string version = registered != null && !string.IsNullOrWhiteSpace(registered.Version)
                ? registered.Version
                : TryGetInstalledVersion(target);
            HeaderVersionText.Text = string.IsNullOrWhiteSpace(version) ? "—" : "v" + version + "  ·  Windows x64";
            UninstallInfoText.Text = "Версия: " + (string.IsNullOrWhiteSpace(version) ? "неизвестна" : version) + Environment.NewLine + "Папка: " + target;
            DeleteUserDataCheckBox.IsChecked = _arguments.RemoveUserData;
            UninstallCancelButton.Content = "Отмена";
            ShowPage(UninstallConfirmPage);
        }

        private static InstalledApplicationInfo DetectExistingInstallation()
        {
            InstalledApplicationInfo registered = InstallationRegistration.Read();
            if (registered != null && !string.IsNullOrWhiteSpace(registered.InstallLocation))
            {
                try
                {
                    string registeredDirectory = InstallerEngine.NormalizeDirectoryPath(registered.InstallLocation);
                    if (File.Exists(Path.Combine(registeredDirectory, "HeroTweaker.exe")))
                    {
                        registered.InstallLocation = registeredDirectory;
                        if (string.IsNullOrWhiteSpace(registered.Version))
                            registered.Version = TryGetInstalledVersion(registeredDirectory);
                        return registered;
                    }
                }
                catch { }
            }

            string defaultDirectory = InstallerEngine.GetDefaultInstallDirectory();
            if (File.Exists(Path.Combine(defaultDirectory, "HeroTweaker.exe")))
            {
                return new InstalledApplicationInfo
                {
                    InstallLocation = defaultDirectory,
                    Version = TryGetInstalledVersion(defaultDirectory),
                    RegistryFound = false
                };
            }
            return null;
        }

        private static string TryGetInstalledVersion(string installDirectory)
        {
            try
            {
                string exePath = Path.Combine(installDirectory, "HeroTweaker.exe");
                if (!File.Exists(exePath)) return null;
                FileVersionInfo version = FileVersionInfo.GetVersionInfo(exePath);
                string value = !string.IsNullOrWhiteSpace(version.ProductVersion) ? version.ProductVersion : version.FileVersion;
                if (string.IsNullOrWhiteSpace(value)) return null;
                int spaceIndex = value.IndexOf(' ');
                return spaceIndex > 0 ? value.Substring(0, spaceIndex) : value;
            }
            catch
            {
                return null;
            }
        }

        private void ConfigureWelcome()
        {
            if (_existing == null)
            {
                WelcomeTitle.Text = "HeroTweaker";
                WelcomeSubtitle.Text = "Установка системной утилиты HeroTweaker с ярлыками и удалением через Windows.";
                ExistingNoticeBorder.Visibility = Visibility.Collapsed;
                WelcomeUninstallButton.Visibility = Visibility.Collapsed;
                WelcomePrimaryButton.Content = "Установить";
                return;
            }

            string installedVersion = string.IsNullOrWhiteSpace(_existing.Version) ? "неизвестна" : _existing.Version;
            bool sameVersion = string.Equals(installedVersion, _metadata.DisplayVersion, StringComparison.OrdinalIgnoreCase);
            WelcomeTitle.Text = sameVersion ? "HeroTweaker уже установлен" : "Обновить HeroTweaker";
            WelcomeSubtitle.Text = sameVersion
                ? "Эта версия уже установлена. Можно переустановить файлы, не затрагивая пользовательские настройки."
                : "Установлена версия " + installedVersion + ". Обновление до " + _metadata.DisplayVersion + " сохранит пользовательские настройки.";
            ExistingNoticeBorder.Visibility = Visibility.Visible;
            ExistingNoticeText.Text = "Версия: " + installedVersion + Environment.NewLine + "Папка: " + _installDirectory;
            WelcomeUninstallButton.Visibility = Visibility.Visible;
            WelcomePrimaryButton.Content = sameVersion ? "Переустановить" : "Обновить до " + _metadata.DisplayVersion;
        }

        private void ConfigureOptionsDefaults()
        {
            InstallPathTextBox.Text = _installDirectory;
            DesktopShortcutCheckBox.IsChecked = _arguments.DesktopShortcut;
            StartMenuShortcutCheckBox.IsChecked = _arguments.StartMenuShortcut;
            LaunchAfterCheckBox.IsChecked = _arguments.LaunchAfterInstall ?? true;

            if (_isUpdate)
            {
                InstallPathTextBox.IsEnabled = false;
                BrowseButton.IsEnabled = false;
                PathHintText.Visibility = Visibility.Visible;
                OptionsTitle.Text = "Обновление HeroTweaker";
                OptionsSubtitle.Text = "Будет выполнено обновление существующей установки. Пользовательские настройки сохранятся.";
                InstallButton.Content = "Обновить";
            }
            else
            {
                InstallPathTextBox.IsEnabled = true;
                BrowseButton.IsEnabled = true;
                PathHintText.Visibility = Visibility.Collapsed;
                OptionsTitle.Text = "Параметры установки";
                OptionsSubtitle.Text = "Выберите папку установки и дополнительные параметры.";
                InstallButton.Content = "Установить";
            }

            string webViewVersion = WebView2Integration.GetInstalledVersion();
            if (!string.IsNullOrWhiteSpace(webViewVersion))
            {
                WebViewStatusDot.Background = BrushFromHex("#6FBF8F");
                WebViewStatusText.Text = "WebView2 Runtime найден: " + webViewVersion;
                InstallWebViewCheckBox.Visibility = Visibility.Collapsed;
            }
            else
            {
                WebViewStatusDot.Background = BrushFromHex("#E6BE75");
                WebViewStatusText.Text = "WebView2 Runtime не найден — без него интерфейс HeroTweaker не запустится.";
                InstallWebViewCheckBox.Visibility = Visibility.Visible;
                InstallWebViewCheckBox.IsChecked = _arguments.InstallWebView2 ?? true;
            }
        }

        private void ShowPage(FrameworkElement page)
        {
            var pages = new FrameworkElement[] { WelcomePage, OptionsPage, UninstallConfirmPage, ProgressPage, FinishPage, ErrorPage };
            foreach (FrameworkElement item in pages)
                item.Visibility = item == page ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SetStep(int activeStep)
        {
            if (_startedInUninstall) return;
            Border[] containers = { Step1Container, Step2Container, Step3Container, Step4Container };
            Border[] badges = { Step1Badge, Step2Badge, Step3Badge, Step4Badge };
            TextBlock[] numbers = { Step1Number, Step2Number, Step3Number, Step4Number };
            TextBlock[] labels = { Step1Label, Step2Label, Step3Label, Step4Label };
            Brush accentBlue = BrushFromHex("#38BDF8");
            Brush accentMint = BrushFromHex("#36D6C4");
            Brush idleContainerBackground = BrushFromHex("#101724");
            Brush idleContainerBorder = BrushFromHex("#243246");
            Brush activeContainerBackground = BrushFromHex("#16314C");
            Brush doneContainerBackground = BrushFromHex("#10262A");
            Brush doneContainerBorder = BrushFromHex("#2E6B66");
            Brush idleBadgeBackground = BrushFromHex("#1A2639");
            Brush idleBadgeBorder = BrushFromHex("#31445E");
            Brush idleNumber = BrushFromHex("#93A4BA");
            Brush idleLabel = BrushFromHex("#8A9AB2");
            Brush doneBadgeBackground = BrushFromHex("#15333A");
            Brush doneLabel = BrushFromHex("#C7DAE8");
            Brush activeForeground = BrushFromHex("#061018");
            Brush activeLabel = BrushFromHex("#F2F6FA");

            for (int i = 0; i < badges.Length; i++)
            {
                int step = i + 1;
                if (step < activeStep)
                {
                    containers[i].Background = doneContainerBackground;
                    containers[i].BorderBrush = doneContainerBorder;
                    badges[i].Background = doneBadgeBackground;
                    badges[i].BorderBrush = accentMint;
                    numbers[i].Foreground = accentMint;
                    labels[i].Foreground = doneLabel;
                }
                else if (step == activeStep)
                {
                    containers[i].Background = activeContainerBackground;
                    containers[i].BorderBrush = accentBlue;
                    badges[i].Background = accentBlue;
                    badges[i].BorderBrush = accentBlue;
                    numbers[i].Foreground = activeForeground;
                    labels[i].Foreground = activeLabel;
                }
                else
                {
                    containers[i].Background = idleContainerBackground;
                    containers[i].BorderBrush = idleContainerBorder;
                    badges[i].Background = idleBadgeBackground;
                    badges[i].BorderBrush = idleBadgeBorder;
                    numbers[i].Foreground = idleNumber;
                    labels[i].Foreground = idleLabel;
                }
            }
        }

        private static Brush BrushFromHex(string hex)
        {
            return (Brush)new BrushConverter().ConvertFromString(hex);
        }

        private void ShowOptionsError(string message)
        {
            OptionsErrorText.Text = message ?? string.Empty;
            OptionsErrorText.Visibility = Visibility.Visible;
        }

        private void WelcomePrimary_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            ShowPage(OptionsPage);
            SetStep(2);
        }

        private void WelcomeUninstall_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || _existing == null) return;
            _uninstallTarget = InstallerEngine.NormalizeDirectoryPath(_existing.InstallLocation);
            string version = string.IsNullOrWhiteSpace(_existing.Version) ? TryGetInstalledVersion(_uninstallTarget) : _existing.Version;
            UninstallInfoText.Text = "Версия: " + (string.IsNullOrWhiteSpace(version) ? "неизвестна" : version) + Environment.NewLine + "Папка: " + _uninstallTarget;
            DeleteUserDataCheckBox.IsChecked = _arguments.RemoveUserData;
            UninstallCancelButton.Content = "Назад";
            ShowPage(UninstallConfirmPage);
        }

        private void OptionsBack_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            ShowPage(WelcomePage);
            SetStep(1);
        }

        private void InstallPathTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (OptionsErrorText != null)
                OptionsErrorText.Visibility = Visibility.Collapsed;
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || _isUpdate) return;
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "Выберите папку для установки HeroTweaker";
                dialog.ShowNewFolderButton = true;
                try
                {
                    string current = InstallPathTextBox.Text;
                    if (Directory.Exists(current)) dialog.SelectedPath = current;
                    else if (Directory.Exists(Path.GetDirectoryName(current))) dialog.SelectedPath = Path.GetDirectoryName(current);
                }
                catch { }

                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

                string selected = dialog.SelectedPath;
                try
                {
                    if (Directory.Exists(selected)
                        && Directory.GetFileSystemEntries(selected).Length > 0
                        && !File.Exists(Path.Combine(selected, "HeroTweaker.exe"))
                        && !string.Equals(Path.GetFileName(selected.TrimEnd(Path.DirectorySeparatorChar)), "HeroTweaker", StringComparison.OrdinalIgnoreCase))
                    {
                        selected = Path.Combine(selected, "HeroTweaker");
                    }
                }
                catch { }
                InstallPathTextBox.Text = selected;
            }
        }

        private async void Install_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            string pathText = InstallPathTextBox.Text;
            if (!InstallerEngine.ValidateInstallDirectory(pathText, out string validationError))
            {
                ShowOptionsError(validationError);
                return;
            }

            string normalized;
            try { normalized = InstallerEngine.NormalizeDirectoryPath(pathText); }
            catch (Exception ex)
            {
                ShowOptionsError(ex.Message);
                return;
            }

            if (_isUpdate && _existing != null)
            {
                string existingPath = InstallerEngine.NormalizeDirectoryPath(_existing.InstallLocation);
                if (!string.Equals(normalized, existingPath, StringComparison.OrdinalIgnoreCase))
                {
                    ShowOptionsError("Для обновления должна использоваться существующая папка установки.");
                    return;
                }
            }

            List<Process> running = InstallerEngine.FindRunningProcesses(normalized);
            if (running.Count > 0)
            {
                foreach (Process process in running) { try { process.Dispose(); } catch { } }
                bool confirmed = ConfirmDialog.Show(
                    this,
                    "HeroTweaker запущен",
                    "Чтобы продолжить установку или обновление, HeroTweaker нужно закрыть. Несохранённые данные приложения могут быть потеряны.",
                    "Закрыть и продолжить",
                    "Отмена",
                    false);
                if (!confirmed) return;
            }

            _installDirectory = normalized;
            bool desktopShortcut = DesktopShortcutCheckBox.IsChecked == true;
            bool startMenuShortcut = StartMenuShortcutCheckBox.IsChecked == true;
            bool launchAfter = LaunchAfterCheckBox.IsChecked == true;
            bool installWebView = InstallWebViewCheckBox.IsChecked == true;
            _launchAfterInstall = launchAfter;
            _logOperation = "install";

            var request = new InstallRequest
            {
                InstallDirectory = normalized,
                CreateDesktopShortcut = desktopShortcut,
                CreateStartMenuShortcut = startMenuShortcut,
                LaunchAfterInstall = launchAfter,
                InstallWebView2 = installWebView
            };

            _isBusy = true;
            ProgressKicker.Text = "Выполнение";
            ProgressTitle.Text = _isUpdate ? "Обновление HeroTweaker" : "Установка HeroTweaker";
            ProgressSubtitle.Text = _isUpdate
                ? "Замена файлов и обновление регистрации программы в системе."
                : "Распаковка файлов, создание ярлыков и регистрация программы в системе.";
            StartProgressUi();
            ShowPage(ProgressPage);
            SetStep(3);

            var progress = new Progress<InstallerProgress>(UpdateProgressUi);
            try
            {
                InstallResult result = await Task.Run(() => _engine.Install(request, progress));
                ShowInstallFinish(result);
            }
            catch (Exception ex)
            {
                _log.Exception("Installation failed in UI", ex);
                ShowError(
                    "Не удалось установить HeroTweaker",
                    ex.Message,
                    "Установка прервана. Предыдущая версия (если она существовала) восстановлена автоматически, если это удалось.",
                    "options");
            }
            finally
            {
                _isBusy = false;
            }
        }

        private void UninstallConfirm_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            string target = !string.IsNullOrWhiteSpace(_uninstallTarget) ? _uninstallTarget : _installDirectory;
            if (string.IsNullOrWhiteSpace(target))
            {
                ShowError("HeroTweaker не найден", "Не удалось определить папку установки HeroTweaker.", "Удаление отменено.", null);
                return;
            }

            var running = InstallerEngine.FindRunningProcesses(target);
            if (running.Count > 0)
            {
                foreach (Process process in running) { try { process.Dispose(); } catch { } }
                bool confirmed = ConfirmDialog.Show(
                    this,
                    "HeroTweaker запущен",
                    "Приложение сейчас запущено. Для удаления его нужно закрыть. Несохранённые данные могут быть потеряны.",
                    "Закрыть и удалить",
                    "Отмена",
                    true);
                if (!confirmed) return;
            }

            bool deleteUserData = DeleteUserDataCheckBox.IsChecked == true;
            _logOperation = "uninstall";
            _isBusy = true;
            ProgressKicker.Text = "Удаление";
            ProgressTitle.Text = "Удаление HeroTweaker";
            ProgressSubtitle.Text = deleteUserData
                ? "Удаление программы, ярлыков и пользовательских данных."
                : "Удаление программы и ярлыков. Пользовательские данные сохраняются.";
            StartProgressUi();
            ShowPage(ProgressPage);

            var request = new UninstallRequest
            {
                InstallDirectory = target,
                DeleteUserData = deleteUserData
            };
            var progress = new Progress<InstallerProgress>(UpdateProgressUi);
            Task.Run(() => _engine.Uninstall(request, progress)).ContinueWith(task =>
            {
                if (task.IsFaulted)
                {
                    Exception ex = task.Exception?.GetBaseException() ?? new Exception("Неизвестная ошибка удаления.");
                    _log.Exception("Uninstall failed in UI", ex);
                    Dispatcher.Invoke(() =>
                    {
                        _isBusy = false;
                        ShowError(
                            "Не удалось удалить HeroTweaker",
                            ex.Message,
                            "Удаление не завершено. Проверьте подробности в логе и повторите попытку.",
                            _startedInUninstall ? "uninstallConfirm" : "welcome");
                    });
                }
                else
                {
                    UninstallResult result = task.Result;
                    Dispatcher.Invoke(() =>
                    {
                        _isBusy = false;
                        ShowUninstallFinish(result);
                    });
                }
            });
        }

        private void UninstallCancel_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            if (_startedInUninstall)
            {
                Close();
                return;
            }
            ShowPage(WelcomePage);
            SetStep(1);
        }

        private void StartProgressUi()
        {
            ProgressLogBox.Clear();
            ProgressLogBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] Операция запущена." + Environment.NewLine);
            OperationProgressBar.Value = 0;
            ProgressPercentText.Text = "0%";
            ProgressStatusText.Text = "Подготовка…";
        }

        private void UpdateProgressUi(InstallerProgress progress)
        {
            if (progress == null) return;
            double percent = Math.Max(0, Math.Min(100, progress.Percent));
            OperationProgressBar.Value = percent;
            ProgressPercentText.Text = ((int)Math.Round(percent)) + "%";
            if (!string.IsNullOrWhiteSpace(progress.Status))
                ProgressStatusText.Text = progress.Status;
            if (!string.IsNullOrWhiteSpace(progress.LogLine))
            {
                ProgressLogBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + progress.LogLine + Environment.NewLine);
                ProgressLogBox.ScrollToEnd();
            }
        }

        private void ShowInstallFinish(InstallResult result)
        {
            _installDirectory = result.InstallDirectory;
            FinishTitle.Text = result.WasUpdate ? "HeroTweaker обновлён" : "HeroTweaker установлен";
            FinishSubtitle.Text = "Версия " + result.Version + " готова к работе.";
            FinishDetailsText.Text =
                "Версия: " + result.Version + Environment.NewLine +
                "Папка установки: " + result.InstallDirectory + Environment.NewLine +
                "Файлов установлено: " + result.FileCount + Environment.NewLine +
                "Ярлыки: " + BuildShortcutSummary(result.DesktopShortcutCreated, result.StartMenuShortcutCreated);

            if (!string.IsNullOrWhiteSpace(result.WebView2Warning))
            {
                FinishWarningBorder.Visibility = Visibility.Visible;
                FinishWarningText.Text = result.WebView2Warning;
            }
            else
            {
                FinishWarningBorder.Visibility = Visibility.Collapsed;
            }

            FinishLogPathText.Text = "Лог операции: " + result.LogPath;
            FinishActionButton.Content = _launchAfterInstall ? "Запустить HeroTweaker" : "Готово";
            ShowPage(FinishPage);
            SetStep(4);
        }

        private void ShowUninstallFinish(UninstallResult result)
        {
            FinishTitle.Text = "HeroTweaker удалён";
            FinishSubtitle.Text = "Программа удалена с этого компьютера.";
            FinishDetailsText.Text =
                "Папка установки: " + result.InstallDirectory + Environment.NewLine +
                (result.RemovedUserData ? "Пользовательские данные и настройки удалены." : "Пользовательские данные и настройки сохранены.");

            if (result.Warnings != null && result.Warnings.Count > 0)
            {
                FinishWarningBorder.Visibility = Visibility.Visible;
                FinishWarningText.Text = string.Join(Environment.NewLine, result.Warnings);
            }
            else
            {
                FinishWarningBorder.Visibility = Visibility.Collapsed;
            }

            FinishLogPathText.Text = "Лог операции: " + result.LogPath;
            FinishActionButton.Content = "Готово";
            ShowPage(FinishPage);
        }

        private static string BuildShortcutSummary(bool desktop, bool startMenu)
        {
            if (desktop && startMenu) return "рабочий стол и меню «Пуск»";
            if (desktop) return "рабочий стол";
            if (startMenu) return "меню «Пуск»";
            return "не создавались";
        }

        private void ShowError(string title, string details, string subtitle, string backTo)
        {
            ErrorTitle.Text = title ?? "Ошибка";
            ErrorDetailsText.Text = details ?? string.Empty;
            ErrorSubtitle.Text = subtitle ?? string.Empty;
            ErrorLogPathText.Text = "Лог операции: " + _log.LogPath;
            ErrorRetryButton.Visibility = string.IsNullOrEmpty(backTo) ? Visibility.Collapsed : Visibility.Visible;
            ErrorRetryButton.Tag = backTo;
            ShowPage(ErrorPage);
        }

        private void ErrorRetry_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            string backTo = ErrorRetryButton.Tag as string;
            if (backTo == "options")
            {
                ShowPage(OptionsPage);
                SetStep(2);
            }
            else if (backTo == "welcome")
            {
                ShowPage(WelcomePage);
                SetStep(1);
            }
            else if (backTo == "uninstallConfirm")
            {
                ShowPage(UninstallConfirmPage);
            }
            else
            {
                Close();
            }
        }

        private void FinishAction_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            if (_logOperation == "install" && _launchAfterInstall)
            {
                try
                {
                    InstallerEngine.LaunchApplication(_installDirectory);
                }
                catch (Exception ex)
                {
                    _log.Exception("Could not launch HeroTweaker", ex);
                    ShowError(
                        "Не удалось запустить HeroTweaker",
                        ex.Message,
                        "Установка завершена, но приложение не запустилось. Запустите его вручную из папки установки или ярлыка.",
                        null);
                    return;
                }
            }
            Close();
        }

        private void OpenLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (File.Exists(_log.LogPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "notepad.exe",
                        Arguments = "\"" + _log.LogPath + "\"",
                        UseShellExecute = true
                    });
                }
            }
            catch { }
        }

        private void RepoLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = e.Uri.AbsoluteUri,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                _log.Exception("Could not open GitHub Releases link", ex);
            }
            e.Handled = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            Close();
        }

        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            Close();
        }

        private void RootSurface_MouseMove(object sender, MouseEventArgs e)
        {
            if (PointerGlow == null) return;
            try
            {
                Point point = e.GetPosition(RootSurface);
                if (PointerGlow.RenderTransform is TranslateTransform transform)
                {
                    transform.X = point.X - PointerGlow.Width / 2;
                    transform.Y = point.Y - PointerGlow.Height / 2;
                }
            }
            catch { }
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            try { DragMove(); } catch { }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || _isBusy) return;
            if (WelcomePage.Visibility == Visibility.Visible || UninstallConfirmPage.Visibility == Visibility.Visible)
            {
                if (UninstallConfirmPage.Visibility == Visibility.Visible)
                {
                    UninstallCancel_Click(sender, e);
                    e.Handled = true;
                }
                else
                {
                    Close();
                    e.Handled = true;
                }
            }
            else if (OptionsPage.Visibility == Visibility.Visible)
            {
                ShowPage(WelcomePage);
                SetStep(1);
                e.Handled = true;
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_isBusy)
            {
                e.Cancel = true;
                return;
            }
            base.OnClosing(e);
        }
    }
}
