using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using TbeTournamentManager.Wpf.Domain.Services;
using TbeTournamentManager.Wpf.ViewModels;
using TbeTournamentManager.Wpf.Views;

namespace TbeTournamentManager.Wpf.Services
{
    public interface IWindowService
    {
        /// <summary>Admin-Fenster nicht-modal als Einzelinstanz öffnen (bzw. nach vorne holen).</summary>
        /// <param name="onDataDeleted">Nach „Daten löschen“ (Hauptansicht leeren).</param>
        void ShowAdmin(Action<int, int> onTournamentCreated, Action? onDataDeleted = null);
        void ShowPlayerList();
        /// <summary>Übersicht der Turnierregeln.</summary>
        void ShowRules();
        /// <summary>Die Spieler-Tabelle wurde gespeichert bzw. ein Spieler gelöscht (nach dem Schließen des Fensters).</summary>
        event Action? PlayersChanged;
        /// <summary>
        /// Punktetabelle als Dialog. Mit <paramref name="playoffText"/> erscheint unten ein Knopf fürs Stechen;
        /// liefert true, wenn dieser geklickt wurde.
        /// </summary>
        bool ShowPointList(string? playoffText = null, bool canPlayoff = false);
        /// <summary>Übersicht vor dem Stechen. Liefert die gewählte Spieldauer in Minuten oder null bei Abbruch.</summary>
        int? ShowPlayoffStart(PlayoffPreview preview, int defaultMinutes);
        void ShowPodium(PodiumResult result);
    }

    public class WindowService : IWindowService
    {
        private readonly IServiceProvider _services;
        private AdminWindow? _adminWindow;

        public WindowService(IServiceProvider services)
        {
            _services = services;
        }

        public void ShowAdmin(Action<int, int> onTournamentCreated, Action? onDataDeleted = null)
        {
            if (_adminWindow != null)
            {
                // already open → bring it to front
                if (_adminWindow.WindowState == WindowState.Minimized)
                    _adminWindow.WindowState = WindowState.Normal;
                _adminWindow.Activate();
                return;
            }

            var vm = _services.GetRequiredService<AdminViewModel>();
            var window = new AdminWindow { DataContext = vm, Owner = GetActiveWindow() };

            void OnCreated(int rounds, int minutes) => onTournamentCreated(rounds, minutes);
            void OnCloseRequested() => window.Close();
            void OnDataDeleted() => onDataDeleted?.Invoke();

            vm.TournamentCreated += OnCreated;
            vm.CloseRequested += OnCloseRequested;
            vm.DataDeleted += OnDataDeleted;

            window.Closed += (_, _) =>
            {
                vm.TournamentCreated -= OnCreated;
                vm.CloseRequested -= OnCloseRequested;
                vm.DataDeleted -= OnDataDeleted;
                vm.Dispose();
                _adminWindow = null; // allow reopening later
            };

            _adminWindow = window;
            window.Show();
        }

        public event Action? PlayersChanged;

        public void ShowPlayerList()
        {
            var vm = _services.GetRequiredService<PlayerListViewModel>();
            var window = new PlayerListWindow
            {
                DataContext = vm,
                Owner = GetActiveWindow()
            };
            window.ShowDialog();

            if (vm.HasChanges)
                PlayersChanged?.Invoke();
        }

        public void ShowRules()
        {
            var window = new RulesWindow
            {
                DataContext = new RulesViewModel(),
                Owner = GetActiveWindow()
            };
            window.ShowDialog();
        }

        public bool ShowPointList(string? playoffText = null, bool canPlayoff = false)
        {
            var vm = _services.GetRequiredService<PointListViewModel>();
            vm.PlayoffText = playoffText;
            vm.CanPlayoff = canPlayoff;

            var window = new PointListWindow
            {
                DataContext = vm,
                Owner = GetActiveWindow()
            };
            window.ShowDialog();
            return vm.PlayoffRequested;
        }

        public int? ShowPlayoffStart(PlayoffPreview preview, int defaultMinutes)
        {
            var window = new PlayoffStartWindow
            {
                DataContext = new PlayoffStartViewModel(preview, defaultMinutes),
                Owner = GetActiveWindow()
            };

            return window.ShowDialog() == true ? window.SelectedMinutes : null;
        }

        public void ShowPodium(PodiumResult result)
        {
            var window = new PodiumWindow
            {
                DataContext = new PodiumViewModel(result),
                Owner = GetActiveWindow()
            };
            window.ShowDialog();
        }

        private static Window? GetActiveWindow()
        {
            var app = System.Windows.Application.Current;
            return app?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? app?.MainWindow;
        }
    }
}
