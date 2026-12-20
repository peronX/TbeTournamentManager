using System.Windows;
using System.Windows.Threading;
using TbeTournamentManager.Wpf.ViewModels;

namespace TbeTournamentManager.Wpf.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            // Versionsnummer in der Titelleiste, z. B. „TBE Schleifchenturnier 0.9.0“
            if (typeof(MainWindow).Assembly.GetName().Version is { } version)
                Title += $" {version.ToString(3)}";
        }

        private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (DataContext is MainViewModel vm)
            {
                if (!vm.ConfirmClose())
                    e.Cancel = true;
                else
                    vm.Shutdown();
            }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // erst nach dem ersten Rendern laden, damit Meldungen das Hauptfenster als Owner haben
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                if (DataContext is MainViewModel vm)
                    vm.Initialize();
            });
        }
    }
}
