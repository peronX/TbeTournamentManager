using CommunityToolkit.Mvvm.Input;
using TbeTournamentManager.Wpf.Domain.Models;

namespace TbeTournamentManager.Wpf.ViewModels
{
    /// <summary>
    /// Ein Spielername in der Hauptansicht (auf dem Feld, bei den Aussetzern oder bei den Ausgeschiedenen)
    /// mit dem kleinen Knopf daneben: „ausgeschieden“ bzw. „wieder mitspielen“.
    /// </summary>
    public class PlayerSlotViewModel
    {
        /// <summary>Reiner Name ohne Knopf (leeres Feld, Stechen).</summary>
        public PlayerSlotViewModel(string name)
        {
            Name = name;
            ActionCommand = new RelayCommand(() => { }, () => false);
        }

        /// <param name="action">Was der Knopf auslöst; null = kein Knopf.</param>
        /// <param name="skipCount">Wie oft der Spieler schon ausgesetzt hat; wird als „Name (n)“ angezeigt, null = nicht anzeigen.</param>
        public PlayerSlotViewModel(Player player, bool isRetired, Action<Player>? action, int? skipCount = null)
        {
            Name = skipCount == null ? player.Name : $"{player.Name} ({skipCount})";
            Gender = player.Gender;
            IsRetired = isRetired;
            CanAct = action != null;
            ActionCommand = new RelayCommand(() => action?.Invoke(player), () => action != null);
        }

        public string Name { get; }

        /// <summary>„M“ (Herr) oder „F“ (Dame); bestimmt die Farbe des Namens. null = neutral (leeres Feld).</summary>
        public string? Gender { get; }

        /// <summary>Spieler ist ausgeschieden (Name wird durchgestrichen dargestellt).</summary>
        public bool IsRetired { get; }

        /// <summary>Knopf anzeigen?</summary>
        public bool CanAct { get; }

        public IRelayCommand ActionCommand { get; }

        public override string ToString() => Name;
    }
}
