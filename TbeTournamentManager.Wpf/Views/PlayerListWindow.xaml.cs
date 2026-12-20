using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TbeTournamentManager.Wpf.ViewModels;

namespace TbeTournamentManager.Wpf.Views
{
    public partial class PlayerListWindow : Window
    {
        public PlayerListWindow()
        {
            InitializeComponent();
            DataContextChanged += (_, e) =>
            {
                if (e.OldValue is PlayerListViewModel oldVm)
                    oldVm.RowAdded -= FocusNewRow;
                if (e.NewValue is PlayerListViewModel newVm)
                    newVm.RowAdded += FocusNewRow;
            };
        }

        private PlayerListViewModel? ViewModel => DataContext as PlayerListViewModel;

        /// <summary>Wert des Feldes, in dem gerade getippt wird, übernehmen (z. B. Schleifchen erst beim Verlassen).</summary>
        private static void CommitFocusedField()
        {
            if (Keyboard.FocusedElement is TextBox box)
                box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }

        // Click läuft vor dem Command: zuerst das gerade bearbeitete Feld übernehmen
        private void Save_Click(object sender, RoutedEventArgs e) => CommitFocusedField();

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S)
            {
                CommitFocusedField();
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                // Esc: erst die Suche leeren, dann schließen
                if (ViewModel is { SearchText.Length: > 0 } vm)
                    vm.SearchText = "";
                else
                    Close();
                e.Handled = true;
            }
        }

        private void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null)
                ViewModel.SearchText = "";
            SearchBox.Focus();
        }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            CommitFocusedField();
            if (ViewModel != null && !ViewModel.ConfirmClose())
                e.Cancel = true;
        }

        /// <summary>Klick in ein Feld einer Zeile wählt die Zeile aus (für „Löschen“).</summary>
        private void Row_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is DataGridRow row)
                row.IsSelected = true;
        }

        /// <summary>Neue Zeile sichtbar machen und den Cursor in ihr Namensfeld setzen.</summary>
        private void FocusNewRow(PlayerRow row)
        {
            PlayersGrid.ScrollIntoView(row);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (PlayersGrid.ItemContainerGenerator.ContainerFromItem(row) is DataGridRow container
                    && FindChild<TextBox>(container, "NameBox") is { } nameBox)
                {
                    nameBox.Focus();
                    Keyboard.Focus(nameBox);
                }
            });
        }

        private static T? FindChild<T>(DependencyObject parent, string name) where T : FrameworkElement
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match && match.Name == name)
                    return match;
                if (FindChild<T>(child, name) is { } found)
                    return found;
            }
            return null;
        }
    }
}
