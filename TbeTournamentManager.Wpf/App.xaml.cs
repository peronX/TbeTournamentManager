using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using TbeTournamentManager.Wpf.Domain.Services;
using TbeTournamentManager.Wpf.Services;
using TbeTournamentManager.Wpf.ViewModels;
using TbeTournamentManager.Wpf.Views;

namespace TbeTournamentManager.Wpf
{
    // Hinweis: Der Namespace TbeTournamentManager.Wpf.Application verdeckt System.Windows.Application,
    // daher hier voll qualifiziert.
    public partial class App : System.Windows.Application
    {
        private ServiceProvider? _services;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += OnDispatcherUnhandledException;

            var services = new ServiceCollection();

            // Domäne
            services.AddSingleton<TournamentService>();
            services.AddTransient<PlayerService>();
            // eigene Instanz je Fenster (Vorhören im Einstellungsfenster darf die Rundenmusik nicht überschreiben)
            services.AddTransient<AudioService>();

            // UI-Services
            services.AddSingleton<IDialogService, DialogService>();
            services.AddSingleton<IWindowService, WindowService>();

            // ViewModels
            services.AddSingleton<MainViewModel>();
            services.AddTransient<AdminViewModel>();
            services.AddTransient<PlayerListViewModel>();
            services.AddTransient<PointListViewModel>();

            _services = services.BuildServiceProvider();

            var mainWindow = new MainWindow { DataContext = _services.GetRequiredService<MainViewModel>() };
            MainWindow = mainWindow;
            mainWindow.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _services?.Dispose();
            base.OnExit(e);
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show("Unerwarteter Fehler: " + e.Exception.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
