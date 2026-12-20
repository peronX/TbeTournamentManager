using System.Windows;

namespace TbeTournamentManager.Wpf.Views
{
    public partial class PodiumWindow : Window
    {
        public PodiumWindow()
        {
            InitializeComponent();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
