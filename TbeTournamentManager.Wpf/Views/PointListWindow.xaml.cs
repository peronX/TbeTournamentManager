using System.Windows;
using System.Windows.Input;
using TbeTournamentManager.Wpf.ViewModels;

namespace TbeTournamentManager.Wpf.Views
{
    public partial class PointListWindow : Window
    {
        public PointListWindow()
        {
            InitializeComponent();
        }

        private PointListViewModel? ViewModel => DataContext as PointListViewModel;

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && ViewModel is { SearchText.Length: > 0 } vm)
            {
                // Esc: erst die Suche leeren, beim zweiten Mal schließen (IsCancel am Schließen-Knopf)
                vm.SearchText = string.Empty;
                e.Handled = true;
            }
        }

        private void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null) ViewModel.SearchText = string.Empty;
            SearchBox.Focus();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void Playoff_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null) ViewModel.PlayoffRequested = true;
            Close();
        }
    }
}
