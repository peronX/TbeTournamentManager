using System.Windows;
using TbeTournamentManager.Wpf.ViewModels;

namespace TbeTournamentManager.Wpf.Views
{
    public partial class PlayoffStartWindow : Window
    {
        public const int MinMinutes = 1;
        public const int MaxMinutes = 60;

        public PlayoffStartWindow()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                MinutesBox.Focus();
                MinutesBox.SelectAll();
            };
        }

        /// <summary>Gewählte Spieldauer in Minuten (nur gültig, wenn der Dialog mit OK geschlossen wurde).</summary>
        public int SelectedMinutes { get; private set; }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            string text = (DataContext as PlayoffStartViewModel)?.Minutes ?? string.Empty;

            if (!int.TryParse(text.Trim(), out int minutes) || minutes < MinMinutes || minutes > MaxMinutes)
            {
                MessageBox.Show(this, $"Bitte eine Zeit zwischen {MinMinutes} und {MaxMinutes} Minuten eintragen.",
                    "Zeit je Stechrunde", MessageBoxButton.OK, MessageBoxImage.Warning);
                MinutesBox.Focus();
                MinutesBox.SelectAll();
                return;
            }

            SelectedMinutes = minutes;
            DialogResult = true;
        }
    }
}
