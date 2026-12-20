using System.Windows;
using System.Windows.Input;

namespace TbeTournamentManager.Wpf.Views
{
    public partial class RulesWindow : Window
    {
        public RulesWindow()
        {
            InitializeComponent();
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Close, (_, _) => Close()));
        }
    }
}
