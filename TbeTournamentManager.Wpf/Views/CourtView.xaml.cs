using System.Windows.Controls;
using System.Windows.Input;

namespace TbeTournamentManager.Wpf.Views
{
    public partial class CourtView : UserControl
    {
        public CourtView()
        {
            InitializeComponent();
        }

        // Stechen: vorhandene Spielpunkte beim Hineinklicken markieren, damit sie direkt überschrieben werden
        private void ScoreBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is TextBox textBox)
                textBox.SelectAll();
        }
    }
}
