using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TbeTournamentManager.Wpf.Domain.Models;
using TbeTournamentManager.Wpf.Domain.Services;
using TbeTournamentManager.Wpf.Infrastructure;
using TbeTournamentManager.Wpf.Services;

namespace TbeTournamentManager.Wpf.ViewModels
{
    /// <summary>Welche Spieler die Tabelle zeigt.</summary>
    public enum PlayerFilter { All, Active, Disabled }

    /// <summary>
    /// Eine Zeile der Spieler-Tabelle. Hält eine Kopie der gespeicherten Werte, damit Änderungen erkannt und
    /// markiert werden können, bevor sie gespeichert sind.
    /// </summary>
    public partial class PlayerRow : ObservableObject
    {
        private readonly Player _saved;

        public PlayerRow(Player player, bool isInTournament)
        {
            _saved = Clone(player);
            IsInTournament = isInTournament;

            Id = player.Id;
            name = player.Name;
            strength = player.Strength;
            strengthOrigin = player.StrengthOrigin;
            points = player.Points;
            playedMatches = player.PlayedMatches;
            skippedTime = player.SkippedTime;
            gender = player.Gender;
            isDisabled = player.Disabled == 1;
        }

        public int Id { get; private set; }

        public bool IsNew => Id == 0;

        /// <summary>Spielt im laufenden Turnier schon mit: nicht umbenennen und nicht löschen, nur deaktivieren.</summary>
        public bool IsInTournament { get; }

        public string LockHint => "Spielt im laufenden Turnier mit – Name ändern und Löschen gehen erst wieder " +
                                  "nach einem neuen Turnier. Deaktivieren geht jederzeit.";

        [ObservableProperty] private string name;
        [ObservableProperty] private int strength;
        [ObservableProperty] private int? strengthOrigin;
        [ObservableProperty] private double? points;
        [ObservableProperty] private int? playedMatches;
        [ObservableProperty] private int skippedTime;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsFemale))]
        private string? gender;

        [ObservableProperty] private bool isDisabled;

        /// <summary>
        /// Eine geänderte Start-Stärke gilt sofort auch als Stärke (neue und bestehende Spieler). Wird sie wieder auf den
        /// gespeicherten Wert gesetzt, gilt wieder die gespeicherte Stärke.
        /// </summary>
        partial void OnStrengthOriginChanged(int? value)
        {
            Strength = value != null && value != _saved.StrengthOrigin ? value.Value : _saved.Strength;
        }

        /// <summary>Dame (F) oder Herr (M) – für den Umschalter in der Tabelle.</summary>
        public bool IsFemale
        {
            get => Gender == "F";
            set => Gender = value ? "F" : "M";
        }

        /// <summary>Weicht die Zeile vom gespeicherten Stand ab (oder ist sie neu)?</summary>
        public bool IsDirty =>
            IsNew
            || Name != _saved.Name
            || Strength != _saved.Strength
            || StrengthOrigin != _saved.StrengthOrigin
            || Points != _saved.Points
            || PlayedMatches != _saved.PlayedMatches
            || SkippedTime != _saved.SkippedTime
            || Gender != _saved.Gender
            || IsDisabled != (_saved.Disabled == 1);

        protected override void OnPropertyChanged(PropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.PropertyName != nameof(IsDirty))
                base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsDirty)));
        }

        public Player ToPlayer() => new()
        {
            Id = Id,
            Name = Name.Trim(),
            Strength = Strength,
            StrengthOrigin = StrengthOrigin,
            Points = Points,
            PlayedMatches = PlayedMatches,
            SkippedTime = SkippedTime,
            Gender = Gender,
            // nur bei einer Änderung schreiben, sonst den gespeicherten Wert (auch null) unverändert lassen
            Disabled = IsDisabled == (_saved.Disabled == 1) ? _saved.Disabled : (IsDisabled ? 1 : 0)
        };

        private static Player Clone(Player p) => new()
        {
            Id = p.Id, Name = p.Name, Strength = p.Strength, StrengthOrigin = p.StrengthOrigin,
            Points = p.Points, PlayedMatches = p.PlayedMatches, SkippedTime = p.SkippedTime, Gender = p.Gender, Disabled = p.Disabled
        };
    }

    /// <summary>Spieler anzeigen und bearbeiten (vorher FormPlayerList).</summary>
    public partial class PlayerListViewModel : ObservableObject
    {
        /// <summary>Startwerte für einen neuen Spieler.</summary>
        private const int DefaultStrength = 20;

        private readonly PlayerService _playerService;
        private readonly IDialogService _dialog;

        public PlayerListViewModel(PlayerService playerService, IDialogService dialog)
        {
            _playerService = playerService;
            _dialog = dialog;

            PlayersView = CollectionViewSource.GetDefaultView(Rows);
            PlayersView.Filter = o => o is PlayerRow row && Matches(row);
            PlayersView.SortDescriptions.Add(new SortDescription(nameof(PlayerRow.Id), ListSortDirection.Ascending));

            LoadPlayers();
        }

        public ObservableCollection<PlayerRow> Rows { get; } = new();

        /// <summary>Gefilterte und sortierte Sicht auf <see cref="Rows"/> für die Tabelle.</summary>
        public ICollectionView PlayersView { get; }

        /// <summary>Wurde gespeichert oder gelöscht? Dann frischt die Hauptansicht nach dem Schließen auf.</summary>
        public bool HasChanges { get; private set; }

        /// <summary>Eine neue Zeile wurde angelegt: das Fenster setzt den Cursor in ihr Namensfeld.</summary>
        public event Action<PlayerRow>? RowAdded;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
        private PlayerRow? selectedRow;

        [ObservableProperty] private string statusText = "";

        // ---------------------------------------------------------------- Filter und Suche

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsFilterAll), nameof(IsFilterActive), nameof(IsFilterDisabled))]
        private PlayerFilter filter = PlayerFilter.All;

        [ObservableProperty] private string searchText = "";

        public bool IsFilterAll { get => Filter == PlayerFilter.All; set { if (value) Filter = PlayerFilter.All; } }
        public bool IsFilterActive { get => Filter == PlayerFilter.Active; set { if (value) Filter = PlayerFilter.Active; } }
        public bool IsFilterDisabled { get => Filter == PlayerFilter.Disabled; set { if (value) Filter = PlayerFilter.Disabled; } }

        partial void OnFilterChanged(PlayerFilter value) => RefreshView();
        partial void OnSearchTextChanged(string value) => RefreshView();

        private bool Matches(PlayerRow row)
        {
            // neue, noch leere Zeilen immer zeigen, damit sie nicht beim Tippen verschwinden
            if (row.IsNew)
                return true;

            bool byState = Filter switch
            {
                PlayerFilter.Active => !row.IsDisabled,
                PlayerFilter.Disabled => row.IsDisabled,
                _ => true
            };

            return byState && (string.IsNullOrWhiteSpace(SearchText)
                               || row.Name.Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase));
        }

        private void RefreshView()
        {
            PlayersView.Refresh();
            OnPropertyChanged(nameof(VisibleCount));
            OnPropertyChanged(nameof(EmptyText));
        }

        public int TotalCount => Rows.Count(r => !r.IsNew);
        public int ActiveCount => Rows.Count(r => !r.IsNew && !r.IsDisabled);
        public int DisabledCount => Rows.Count(r => !r.IsNew && r.IsDisabled);
        public int VisibleCount => PlayersView.Cast<object>().Count();

        public string EmptyText => !string.IsNullOrWhiteSpace(SearchText)
            ? $"Kein Spieler gefunden für „{SearchText.Trim()}“."
            : Filter == PlayerFilter.Disabled ? "Keine deaktivierten Spieler." : "Keine Spieler vorhanden.";

        public string Summary =>
            $"{TotalCount} Spieler · {ActiveCount} aktiv · {DisabledCount} deaktiviert";

        // ---------------------------------------------------------------- Änderungen

        public bool HasUnsavedChanges => Rows.Any(r => r.IsDirty);

        public int UnsavedCount => Rows.Count(r => r.IsDirty);

        private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(PlayerRow.IsDirty))
                return;

            NotifyCounts();
            SaveCommand.NotifyCanExecuteChanged();
            DiscardCommand.NotifyCanExecuteChanged();

            // Ein Häkchen bei „Deaktiviert“ ändert, ob die Zeile in den Filter passt. Nicht sofort neu filtern
            // (die Zeile würde unter dem Mauszeiger verschwinden) – das passiert beim nächsten Filterwechsel.
        }

        private void NotifyCounts()
        {
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(ActiveCount));
            OnPropertyChanged(nameof(DisabledCount));
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(HasUnsavedChanges));
            OnPropertyChanged(nameof(UnsavedCount));
        }

        // ---------------------------------------------------------------- Befehle

        [RelayCommand]
        private void AddPlayer()
        {
            var row = new PlayerRow(new Player
            {
                Name = "",
                Strength = DefaultStrength,
                StrengthOrigin = DefaultStrength,
                Points = 0,
                PlayedMatches = 0,
                SkippedTime = 0,
                Gender = "M",
                Disabled = 0
            }, false);

            row.PropertyChanged += Row_PropertyChanged;
            Rows.Add(row);

            if (Filter == PlayerFilter.Disabled)
                Filter = PlayerFilter.All;
            SearchText = "";

            RefreshView();
            NotifyCounts();
            SaveCommand.NotifyCanExecuteChanged();
            DiscardCommand.NotifyCanExecuteChanged();

            SelectedRow = row;
            StatusText = "Neuer Spieler – Namen eingeben und speichern.";
            RowAdded?.Invoke(row);
        }

        private bool CanSave() => HasUnsavedChanges;

        [RelayCommand(CanExecute = nameof(CanSave))]
        private void Save() => TrySave();

        /// <summary>Speichert alle geänderten Zeilen. Liefert false, wenn etwas nicht stimmt oder fehlschlägt.</summary>
        public bool TrySave()
        {
            var dirty = Rows.Where(r => r.IsDirty).ToList();
            if (dirty.Count == 0)
                return true;

            string? problem = Validate();
            if (problem != null)
            {
                _dialog.ShowWarning(problem, "Speichern");
                return false;
            }

            try
            {
                // Die gespeicherten Runden verweisen über den Namen auf die Spieler: wer im laufenden Turnier
                // vorkommt, darf deshalb nicht umbenannt werden
                var savedNames = PlayerRepository.GetAll(true).ToDictionary(p => p.Id, p => p.Name);
                var renamed = dirty
                    .Where(r => !r.IsNew && r.IsInTournament && savedNames.TryGetValue(r.Id, out var oldName) && oldName != r.Name.Trim())
                    .Select(r => $"{savedNames[r.Id]} → {r.Name.Trim()}")
                    .ToList();

                if (renamed.Count > 0)
                {
                    _dialog.ShowWarning("Spieler, die im laufenden Turnier schon dabei waren, können nicht umbenannt werden:\n\n" +
                                        string.Join("\n", renamed) +
                                        "\n\nUmbenennen geht wieder, sobald ein neues Turnier angelegt wurde.", "Speichern");
                    return false;
                }

                foreach (var row in dirty)
                    _playerService.SavePlayer(row.ToPlayer());

                HasChanges = true;
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Speichern fehlgeschlagen: " + ex.Message);
                return false;
            }

            int? selectedId = SelectedRow?.IsNew == false ? SelectedRow.Id : null;
            LoadPlayers();
            SelectedRow = Rows.FirstOrDefault(r => r.Id == selectedId);
            StatusText = $"{dirty.Count} Spieler gespeichert ({DateTime.Now:HH:mm} Uhr).";
            return true;
        }

        /// <summary>Prüft alle Zeilen vor dem Speichern; liefert die Meldung oder null.</summary>
        private string? Validate()
        {
            if (Rows.Any(r => string.IsNullOrWhiteSpace(r.Name)))
                return "Jeder Spieler braucht einen Namen.";

            // Runden verweisen über den Namen auf die Spieler – Namen müssen eindeutig sein
            var duplicates = Rows.GroupBy(r => r.Name.Trim(), StringComparer.CurrentCultureIgnoreCase)
                                 .Where(g => g.Count() > 1)
                                 .Select(g => g.Key)
                                 .ToList();
            if (duplicates.Count > 0)
                return "Jeder Name darf nur einmal vorkommen:\n\n" + string.Join("\n", duplicates);

            // nur die Start-Stärke wird eingegeben; ungeänderte Altdaten ohne Start-Stärke werden nicht beanstandet
            var badStrength = Rows.Where(r => r.IsDirty
                                              && r.StrengthOrigin is null or < DatabaseService.MinStrength or > DatabaseService.MaxStrength)
                                  .Select(r => r.Name.Trim())
                                  .ToList();
            if (badStrength.Count > 0)
                return $"Die Start-Stärke muss zwischen {DatabaseService.MinStrength} und {DatabaseService.MaxStrength} liegen:\n\n" +
                       string.Join("\n", badStrength);

            return null;
        }

        private bool CanDiscard() => HasUnsavedChanges;

        [RelayCommand(CanExecute = nameof(CanDiscard))]
        private void Discard()
        {
            if (!_dialog.Confirm($"{UnsavedCount} ungespeicherte Änderung(en) verwerfen?", "Änderungen verwerfen"))
                return;

            LoadPlayers();
            StatusText = "Änderungen verworfen.";
        }

        private bool CanDelete() => SelectedRow != null && !SelectedRow.IsInTournament;

        [RelayCommand(CanExecute = nameof(CanDelete))]
        private void Delete()
        {
            var row = SelectedRow;
            if (row == null)
                return;

            if (row.IsNew)
            {
                // noch nicht gespeicherte Zeile
                row.PropertyChanged -= Row_PropertyChanged;
                Rows.Remove(row);
                NotifyCounts();
                SaveCommand.NotifyCanExecuteChanged();
                DiscardCommand.NotifyCanExecuteChanged();
                RefreshView();
                return;
            }

            try
            {
                if (DatabaseService.IsPlayerInTournament(row.Id))
                {
                    _dialog.ShowWarning($"\"{row.Name}\" war im laufenden Turnier schon dabei und kann deshalb nicht gelöscht werden.\n\n" +
                                        "Zum Ausscheiden bitte das Häkchen bei „Deaktiviert“ setzen und speichern.\n" +
                                        "Löschen geht wieder, sobald ein neues Turnier angelegt wurde.", "Spieler löschen");
                    return;
                }
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Löschen fehlgeschlagen: " + ex.Message);
                return;
            }

            if (!_dialog.Confirm($"Spieler \"{row.Name}\" wirklich löschen?\nDies kann nicht rückgängig gemacht werden.",
                                 "Spieler löschen", MessageBoxImage.Warning))
                return;

            try
            {
                _playerService.DeletePlayer(row.Id);
                HasChanges = true;
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Löschen fehlgeschlagen: " + ex.Message);
                return;
            }

            // andere, noch ungespeicherte Änderungen bleiben erhalten
            row.PropertyChanged -= Row_PropertyChanged;
            Rows.Remove(row);
            NotifyCounts();
            RefreshView();
            StatusText = $"\"{row.Name}\" gelöscht.";
        }

        /// <summary>Beim Schließen: ungespeicherte Änderungen speichern, verwerfen oder das Schließen abbrechen.</summary>
        public bool ConfirmClose()
        {
            if (!HasUnsavedChanges)
                return true;

            bool? answer = _dialog.AskYesNoCancel(
                $"Es gibt {UnsavedCount} ungespeicherte Änderung(en).\n\nJetzt speichern?", "Spieler-Tabelle schließen");

            return answer switch
            {
                true => TrySave(),
                false => true,
                null => false
            };
        }

        private void LoadPlayers()
        {
            foreach (var row in Rows)
                row.PropertyChanged -= Row_PropertyChanged;
            Rows.Clear();

            try
            {
                foreach (var player in PlayerRepository.GetAll(true))
                {
                    var row = new PlayerRow(player, DatabaseService.IsPlayerInTournament(player.Id));
                    row.PropertyChanged += Row_PropertyChanged;
                    Rows.Add(row);
                }
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Spieler konnten nicht geladen werden: " + ex.Message);
            }

            RefreshView();
            NotifyCounts();
            SaveCommand.NotifyCanExecuteChanged();
            DiscardCommand.NotifyCanExecuteChanged();
        }
    }
}
