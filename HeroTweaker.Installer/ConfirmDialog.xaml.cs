using System.Windows;
using System.Windows.Input;

namespace HeroTweaker.Installer
{
    public partial class ConfirmDialog : Window
    {
        public ConfirmDialog(string title, string message, string confirmText, string cancelText, bool danger)
        {
            InitializeComponent();
            TitleText.Text = title ?? "HeroTweaker";
            MessageText.Text = message ?? string.Empty;
            ConfirmButton.Content = string.IsNullOrWhiteSpace(confirmText) ? "Продолжить" : confirmText;
            CancelButton.Content = string.IsNullOrWhiteSpace(cancelText) ? "Отмена" : cancelText;
            if (danger) ConfirmButton.Style = (Style)FindResource("DialogDangerButton");
        }

        public static bool Show(Window owner, string title, string message, string confirmText, string cancelText, bool danger)
        {
            var dialog = new ConfirmDialog(title, message, confirmText, cancelText, danger);
            if (owner != null) dialog.Owner = owner;
            return dialog.ShowDialog() == true;
        }

        private void Confirm_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            try { DragMove(); } catch { }
        }
    }
}
