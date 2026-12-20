using System.Windows;

namespace TbeTournamentManager.Wpf.Services
{
    public interface IDialogService
    {
        void ShowInfo(string message, string title);
        void ShowWarning(string message, string title);
        void ShowError(string message, string title = "Fehler");
        /// <summary>OK/Abbrechen-Abfrage. Liefert true bei OK.</summary>
        bool Confirm(string message, string title, MessageBoxImage icon = MessageBoxImage.Question);
        /// <summary>Ja/Nein-Abfrage. Liefert true bei Ja.</summary>
        bool AskYesNo(string message, string title);
        /// <summary>Ja/Nein/Abbrechen-Abfrage. Liefert true bei Ja, false bei Nein, null bei Abbrechen.</summary>
        bool? AskYesNoCancel(string message, string title);
        /// <summary>Ordner-Auswahl. Liefert den gewählten Ordner oder null bei Abbruch.</summary>
        string? PickFolder(string title, string? initialFolder = null);
        /// <summary>Datei wählen. Liefert den vollständigen Pfad oder null bei Abbruch.</summary>
        string? PickFile(string title, string filter, string? initialFile = null);
    }

    /// <summary>WPF-MessageBox mit dem aktiven Fenster als Owner.</summary>
    public class DialogService : IDialogService
    {
        public void ShowInfo(string message, string title) =>
            Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

        public void ShowWarning(string message, string title) =>
            Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

        public void ShowError(string message, string title = "Fehler") =>
            Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

        public bool Confirm(string message, string title, MessageBoxImage icon = MessageBoxImage.Question) =>
            Show(message, title, MessageBoxButton.OKCancel, icon) == MessageBoxResult.OK;

        public bool AskYesNo(string message, string title) =>
            Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

        public bool? AskYesNoCancel(string message, string title) =>
            Show(message, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
            {
                MessageBoxResult.Yes => true,
                MessageBoxResult.No => false,
                _ => null
            };

        public string? PickFolder(string title, string? initialFolder = null)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title, Multiselect = false };

            if (!string.IsNullOrWhiteSpace(initialFolder) && System.IO.Directory.Exists(initialFolder))
                dialog.InitialDirectory = initialFolder;

            var owner = GetOwner();
            bool? ok = owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
            return ok == true ? dialog.FolderName : null;
        }

        public string? PickFile(string title, string filter, string? initialFile = null)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter, Multiselect = false, CheckFileExists = true };

            string? folder = string.IsNullOrWhiteSpace(initialFile) ? null : System.IO.Path.GetDirectoryName(initialFile);
            if (!string.IsNullOrWhiteSpace(folder) && System.IO.Directory.Exists(folder))
                dialog.InitialDirectory = folder;

            var owner = GetOwner();
            bool? ok = owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
            return ok == true ? dialog.FileName : null;
        }

        private static MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage icon)
        {
            var owner = GetOwner();
            return owner != null
                ? MessageBox.Show(owner, message, title, buttons, icon)
                : MessageBox.Show(message, title, buttons, icon);
        }

        private static Window? GetOwner()
        {
            var app = System.Windows.Application.Current;
            if (app == null) return null;

            return app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible)
                   ?? (app.MainWindow?.IsVisible == true ? app.MainWindow : null);
        }
    }
}
