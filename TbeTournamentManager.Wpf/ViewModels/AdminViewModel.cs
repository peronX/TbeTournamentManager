using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TbeTournamentManager.Wpf.Domain.Services;
using TbeTournamentManager.Wpf.Services;

namespace TbeTournamentManager.Wpf.ViewModels
{
    /// <summary>Eine Audiodatei der Rundenmusik im Admin-Fenster (verfügbar oder in der Reihenfolge).</summary>
    public partial class AudioTrackViewModel : ObservableObject
    {
        public AudioTrackViewModel(string fileName) => FileName = fileName;

        public string FileName { get; }

        /// <summary>Name ohne Endung – gut lesbar in der Liste.</summary>
        public string Title => Path.GetFileNameWithoutExtension(FileName);

        /// <summary>Dateityp in Großbuchstaben (MP3 / MP4).</summary>
        public string Kind => Path.GetExtension(FileName).TrimStart('.').ToUpperInvariant();

        /// <summary>Platz in der Reihenfolge (leer, solange die Datei nicht eingeplant ist).</summary>
        [ObservableProperty]
        private string number = string.Empty;

        /// <summary>In welchen Runden die Datei läuft, z. B. „Runde 2 · 7“.</summary>
        [ObservableProperty]
        private string roundsText = string.Empty;

        /// <summary>Spieldauer, z. B. „14:32“ (leer, solange sie noch ermittelt wird oder unbekannt ist).</summary>
        [ObservableProperty]
        private string duration = string.Empty;

        /// <summary>Beim Ziehen: Hier würde eingefügt (Markierung über der Zeile).</summary>
        [ObservableProperty]
        private bool isDropTarget;

        /// <summary>Beim Ziehen ans Ende der Liste: Markierung unter der Zeile.</summary>
        [ObservableProperty]
        private bool isDropAfter;
    }

    /// <summary>Vorschlag für die Rundenzahl (Knopf neben „Anzahl Runden festlegen“).</summary>
    public partial class RoundSuggestionViewModel : ObservableObject
    {
        public RoundSuggestionViewModel(TournamentService.RoundSuggestion suggestion)
        {
            Rounds = suggestion.Rounds;
            IsFair = suggestion.IsFair;
            int min = suggestion.MinSkips;
            int extra = suggestion.PlayersWithExtraSkip;

            Hint = min == 0 && extra == 0 ? "ohne Pause"
                 : extra == 0 ? $"je {min}× Pause"
                 : $"{min}–{min + 1}× Pause";

            Details = $"{Rounds} Runden: " + (min == 0 && extra == 0
                ? "niemand muss aussetzen."
                : extra == 0
                    ? $"Jeder setzt genau {min}× aus."
                    : min == 0
                        ? $"{extra} Spieler setzen 1× aus, {suggestion.Players - extra} Spieler gar nicht."
                        : $"{suggestion.Players - extra} Spieler setzen {min}× aus, {extra} Spieler {min + 1}×.");
        }

        public int Rounds { get; }
        public string Hint { get; }
        public string Details { get; }

        /// <summary>Alle setzen gleich oft aus.</summary>
        public bool IsFair { get; }

        [ObservableProperty]
        private bool isSelected;
    }

    /// <summary>Auswahl der Feldzahl (Knöpfe 1 bis 6).</summary>
    public partial class CourtOptionViewModel : ObservableObject
    {
        public CourtOptionViewModel(int courts) => Courts = courts;

        public int Courts { get; }

        [ObservableProperty]
        private bool isSelected;
    }

    /// <summary>Neues Turnier anlegen, Tabellen öffnen, Start-/Stop-Sound und Rundenmusik (vorher FormAdmin).</summary>
    public partial class AdminViewModel : ObservableValidator, IDisposable
    {
        private readonly TournamentService _tournamentService;
        private readonly AudioService _audioService;
        private readonly IDialogService _dialog;
        private readonly IWindowService _windows;

        public AdminViewModel(TournamentService tournamentService, AudioService audioService,
            IDialogService dialog, IWindowService windows)
        {
            _tournamentService = tournamentService;
            _audioService = audioService;
            _dialog = dialog;
            _windows = windows;

            _audioService.ErrorOccurred += OnAudioError;

            for (int c = 1; c <= RoundPlanner.MaxCourts; c++)
                CourtOptions.Add(new CourtOptionViewModel(c));
            try
            {
                // vorbelegt mit der Feldzahl des bisherigen Turniers
                Courts = _tournamentService.GetCourts();
            }
            catch
            {
                Courts = RoundPlanner.DefaultCourts;
            }
            UpdateCourtOptions();

            InitAudioViews();
            RefreshActivePlayers();
            LoadAudioPlaylist();
            LoadSignalSounds();
            LoadSingleMusic();
            LoadStartDelay();
        }

        /// <summary>Turnier wurde angelegt: (Anzahl Runden, Minuten pro Runde).</summary>
        public event Action<int, int>? TournamentCreated;
        public event Action? CloseRequested;
        /// <summary>„Daten löschen“ wurde ausgeführt: die Hauptansicht muss sich leeren.</summary>
        public event Action? DataDeleted;

        [ObservableProperty]
        private int activePlayers;

        /// <summary>Sinnvolle Rundenzahlen für die aktiven Spieler (Knöpfe neben dem Eingabefeld).</summary>
        public ObservableCollection<RoundSuggestionViewModel> RoundSuggestions { get; } = new();

        public bool HasRoundSuggestions => RoundSuggestions.Count > 0;

        partial void OnActivePlayersChanged(int value) => RefreshRoundSuggestions();

        private void RefreshRoundSuggestions()
        {
            RoundSuggestions.Clear();
            foreach (var suggestion in TournamentService.SuggestRounds(ActivePlayers, courts: Courts))
                RoundSuggestions.Add(new RoundSuggestionViewModel(suggestion) { IsSelected = suggestion.Rounds == CountRounds });
            OnPropertyChanged(nameof(HasRoundSuggestions));
            OnPropertyChanged(nameof(CourtsHint));
        }

        // ---------------------------------------------------------------- Spielfelder

        /// <summary>Knöpfe 1 bis 6 für die Zahl der Spielfelder.</summary>
        public ObservableCollection<CourtOptionViewModel> CourtOptions { get; } = new();

        /// <summary>Zahl der Spielfelder in der Halle (1–6).</summary>
        [ObservableProperty]
        private int courts = RoundPlanner.DefaultCourts;

        partial void OnCourtsChanged(int value)
        {
            UpdateCourtOptions();
            RefreshRoundSuggestions();

            // eine schon ermittelte Mindestrundenzahl gilt nur für die alte Feldzahl
            if (MinCountOfRounds != "0" && _tournamentService.GetMinRounds(ActivePlayers, value) is { } min)
                MinCountOfRounds = min.ToString();
        }

        private void UpdateCourtOptions()
        {
            foreach (var option in CourtOptions)
                option.IsSelected = option.Courts == Courts;
        }

        [RelayCommand]
        private void SelectCourts(CourtOptionViewModel? option)
        {
            if (option != null)
                Courts = option.Courts;
        }

        /// <summary>Wie viele spielen und aussetzen, z. B. „16 spielen je Runde, 1 setzt aus.“</summary>
        public string CourtsHint
        {
            get
            {
                if (ActivePlayers < RoundPlanner.PlayersPerCourt)
                    return $"{Courts} {(Courts == 1 ? "Feld" : "Felder")} – zu wenige aktive Spieler für ein Doppel.";

                int used = RoundPlanner.CourtsInUse(ActivePlayers, Courts);
                int playing = used * RoundPlanner.PlayersPerCourt;
                int skipping = ActivePlayers - playing;
                string skip = skipping == 0 ? "niemand setzt aus" : skipping == 1 ? "1 setzt aus" : $"{skipping} setzen aus";
                string text = $"{playing} von {ActivePlayers} Spielern spielen je Runde, {skip}.";

                return used < Courts
                    ? $"Für {Courts} Felder reichen die Spieler nicht: gespielt wird auf {used} {(used == 1 ? "Feld" : "Feldern")}. {text}"
                    : text;
            }
        }

        [RelayCommand]
        private void SelectRounds(RoundSuggestionViewModel? suggestion)
        {
            if (suggestion != null)
                CountRounds = suggestion.Rounds;
        }

        [ObservableProperty]
        private string minCountOfRounds = "0";

        [ObservableProperty]
        [NotifyDataErrorInfo]
        [Range(1, 99, ErrorMessage = "Bitte eine Rundenanzahl zwischen 1 und 99 eintragen.")]
        [NotifyPropertyChangedFor(nameof(DurationText), nameof(EndTimeText))]
        private int countRounds;

        [ObservableProperty]
        [NotifyDataErrorInfo]
        [Range(1, 60, ErrorMessage = "Bitte eine Zeit zwischen 1 und 60 Minuten eintragen.")]
        [NotifyPropertyChangedFor(nameof(DurationText), nameof(EndTimeText))]
        private int roundTimeMinutes;

        // ---------------------------------------------------------------- Zeitplan (nur zur Planung, wird nicht gespeichert)

        /// <summary>Geplanter Beginn, z. B. „18:30“. Vorbelegt mit der nächsten vollen Viertelstunde.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DurationText), nameof(EndTimeText))]
        private string startTimeText = NextQuarterHour(DateTime.Now).ToString("HH:mm");

        /// <summary>Geplante Pause zwischen zwei Runden (Auslosen, Ergebnisse eintragen, Feldwechsel).</summary>
        [ObservableProperty]
        [NotifyDataErrorInfo]
        [Range(0, 60, ErrorMessage = "Bitte eine Pause zwischen 0 und 60 Minuten eintragen.")]
        [NotifyPropertyChangedFor(nameof(DurationText), nameof(EndTimeText))]
        private int pauseMinutes = 3;

        private static DateTime NextQuarterHour(DateTime now)
        {
            var next = now.Date.AddHours(now.Hour).AddMinutes((now.Minute / 15 + 1) * 15);
            return next;
        }

        /// <summary>Gesamtdauer: alle Runden (inkl. Startverzögerung) plus die Pausen dazwischen (ohne Stechen).</summary>
        public TimeSpan? PlannedDuration =>
            CountRounds is >= 1 and <= 99 && RoundTimeMinutes is >= 1 and <= 60 && PauseMinutes is >= 0 and <= 60
                ? TimeSpan.FromMinutes(CountRounds * RoundTimeMinutes + (CountRounds - 1) * PauseMinutes)
                  + TimeSpan.FromSeconds(CountRounds * StartDelaySeconds)
                : null;

        public string DurationText => PlannedDuration is { } d
            ? $"Dauer ca. {FormatDuration(d)}  ·  {CountRounds} × {RoundTimeMinutes} Min. Spielzeit" +
              (CountRounds > 1 && PauseMinutes > 0 ? $" + {CountRounds - 1} × {PauseMinutes} Min. Pause" : "") +
              (StartDelaySeconds > 0 ? $" + {CountRounds} × {StartDelaySeconds} s Startverzögerung" : "") + ", ohne Stechen"
            : "Runden und Zeit eintragen, dann wird das Ende berechnet.";

        // ---------------------------------------------------------------- Startverzögerung

        /// <summary>Maximale Startverzögerung in Sekunden.</summary>
        public const int MaxStartDelaySeconds = 300;

        /// <summary>Gespeicherte Startverzögerung in Sekunden (0 = sofort).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DurationText), nameof(EndTimeText))]
        private int startDelaySeconds;

        /// <summary>Eingabefeld der Startverzögerung; gültige Werte werden sofort gespeichert.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(StartDelayHint), nameof(HasStartDelayError))]
        private string startDelayText = "0";

        public bool HasStartDelayError => !TryParseStartDelay(StartDelayText, out _);

        public string StartDelayHint => !TryParseStartDelay(StartDelayText, out int s)
            ? $"Bitte 0 bis {MaxStartDelaySeconds} Sekunden eintragen."
            : s == 0 ? "Sekunden – 0 = die Runde startet sofort."
            : $"Sekunden – nach „Start“ läuft erst ein Countdown von {s} s, dann beginnen Start-Sound bzw. Musik und Spielzeit.";

        private static bool TryParseStartDelay(string? text, out int seconds) =>
            int.TryParse((text ?? "").Trim(), out seconds) && seconds is >= 0 and <= MaxStartDelaySeconds;

        private bool _loadingStartDelay;

        private void LoadStartDelay()
        {
            try
            {
                _loadingStartDelay = true;
                StartDelaySeconds = DatabaseService.GetStartDelaySeconds();
                StartDelayText = StartDelaySeconds.ToString();
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Startverzögerung konnte nicht geladen werden: " + ex.Message, "Einstellung");
            }
            finally
            {
                _loadingStartDelay = false;
            }
        }

        partial void OnStartDelayTextChanged(string value)
        {
            if (_loadingStartDelay || !TryParseStartDelay(value, out int seconds) || seconds == StartDelaySeconds)
                return;

            try
            {
                DatabaseService.SaveStartDelaySeconds(seconds);
                StartDelaySeconds = seconds;
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Startverzögerung konnte nicht gespeichert werden: " + ex.Message, "Einstellung");
            }
        }

        public string EndTimeText
        {
            get
            {
                if (PlannedDuration is not { } d)
                    return "–";
                if (!TryParseTime(StartTimeText, out var start))
                    return "Startzeit als hh:mm eintragen";

                var end = start + d;
                string day = end.Days > 0 ? " (nächster Tag)" : "";
                return $"Ende ca. {new DateTime(1, 1, 1).Add(new TimeSpan(end.Hours, end.Minutes, 0)):HH:mm} Uhr{day}";
            }
        }

        private static string FormatDuration(TimeSpan d) =>
            d.TotalHours >= 1 ? $"{(int)d.TotalHours} Std. {d.Minutes:00} Min." : $"{d.Minutes} Min.";

        /// <summary>Uhrzeit lesen: „18:30“, „18.30“, „1830“ oder „18“.</summary>
        public static bool TryParseTime(string? text, out TimeSpan time)
        {
            time = default;
            string t = (text ?? "").Trim().Replace('.', ':').Replace(',', ':');
            if (t.Length == 0)
                return false;

            if (!t.Contains(':'))
                t = t.Length <= 2 ? t + ":00" : t.Length is 3 or 4 ? t[..^2] + ":" + t[^2..] : t;

            var parts = t.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], out int h) || !int.TryParse(parts[1], out int m)
                || h is < 0 or > 23 || m is < 0 or > 59)
                return false;

            time = new TimeSpan(h, m, 0);
            return true;
        }

        [RelayCommand]
        private void GetMinRounds()
        {
            RefreshActivePlayers();

            int? rounds = _tournamentService.GetMinRounds(ActivePlayers, Courts);
            if (rounds == null)
            {
                _dialog.ShowWarning($"Anzahl an Spielern ({ActivePlayers}) ist falsch! (muss zwischen {TournamentService.MinPlayers} und {TournamentService.MaxPlayers} liegen)",
                    "Mindestanzahl Runden");
                return;
            }

            MinCountOfRounds = rounds.Value.ToString();
            if (CountRounds <= 0)
                CountRounds = rounds.Value;
        }

        [RelayCommand]
        private void CreateTournament()
        {
            if (!DatabaseService.CanOpenDatabase())
            {
                _dialog.ShowError($"Datenbank konnte nicht geöffnet werden:\n{DatabaseService.DbPath}", "Datenbank");
                return;
            }

            ValidateAllProperties();
            if (HasErrors)
            {
                string message = string.Join("\n", GetErrors().Select(e => e.ErrorMessage));
                _dialog.ShowWarning(message, "Eingaben prüfen");
                return;
            }

            // ohne Musikordner bzw. Datei für alle Runden gäbe es keine Rundenmusik
            if (IsSingleMusicMode ? AudioService.SingleMusicFile == null : AudioService.AudioFolder == null)
            {
                _dialog.ShowWarning(IsSingleMusicMode
                        ? "Bitte zuerst unter „Rundenmusik“ die Musikdatei für alle Runden wählen."
                        : "Bitte zuerst unter „Rundenmusik“ den Ordner mit der Musik wählen.", "Rundenmusik fehlt");
                return;
            }

            if (!_dialog.Confirm("Achtung, ein neues Turnier wird gestartet.\n" +
                                 "Ein aktuell laufendes Turnier wird ggf. gelöscht!\nSind Sie sicher?",
                                 "Neues Turnier starten?", MessageBoxImage.Warning))
                return;

            // Sicherung des bisherigen Turniers, bevor es überschrieben wird
            try
            {
                _tournamentService.BackupDatabase();
            }
            catch (Exception ex)
            {
                if (!_dialog.Confirm("Die Sicherung des bisherigen Turniers ist fehlgeschlagen:\n" + ex.Message +
                                     "\n\nTrotzdem ein neues Turnier anlegen? Das bisherige Turnier geht dann verloren.",
                                     "Sicherung fehlgeschlagen", MessageBoxImage.Warning))
                    return;
            }

            // im bisherigen Turnier Ausgeschiedene sind noch deaktiviert: wieder mitspielen lassen?
            var reactivate = new List<int>();
            try
            {
                var retired = _tournamentService.GetRetiredPlayers();
                if (retired.Count > 0 &&
                    _dialog.AskYesNo("Diese Spieler sind im bisherigen Turnier ausgeschieden und noch deaktiviert:\n\n" +
                                     string.Join("\n", retired.Select(p => "•  " + p.Name)) +
                                     "\n\nSollen sie im neuen Turnier wieder mitspielen?", "Ausgeschiedene Spieler"))
                    reactivate = retired.Select(p => p.Id).ToList();
            }
            catch
            {
                // ohne Liste der Ausgeschiedenen: alle bleiben, wie sie sind
            }

            try
            {
                _tournamentService.CreateNewTournament(CountRounds, RoundTimeMinutes, reactivate, PauseMinutes, Courts);
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Turnier konnte nicht erstellt werden: " + ex.Message);
                return;
            }

            TournamentCreated?.Invoke(CountRounds, RoundTimeMinutes);
            CloseRequested?.Invoke();
        }

        // ---------------------------------------------------------------- Daten löschen

        /// <summary>
        /// Löscht nach zweifacher Rückfrage alle Spieler, Turnierdaten, Musik-Einstellungen und Sicherungen,
        /// z. B. um die Software mit sauberer Datenbank weiterzugeben. Danach schließt sich das Fenster.
        /// </summary>
        [RelayCommand]
        private void DeleteAllData()
        {
            if (!_dialog.Confirm(
                    "Folgendes wird endgültig aus der Datenbank gelöscht:\n\n" +
                    "•  alle Spieler\n" +
                    "•  das Turnier mit allen Runden, Ergebnissen und Punkten\n" +
                    "•  wer mit wem bzw. gegen wen gespielt hat, Aussetzer und Stechen\n" +
                    "•  Musik-Einstellungen (Musikordner, Reihenfolge, Start-/Stop-Sound)\n" +
                    "•  alle Sicherungen im Ordner „Backups“\n\n" +
                    "Die Musikdateien selbst bleiben unberührt.\n\n" +
                    "Das kann NICHT rückgängig gemacht werden. Fortfahren?",
                    "Daten löschen", MessageBoxImage.Warning))
                return;

            if (!_dialog.Confirm("Wirklich alle Daten unwiderruflich löschen?", "Daten löschen – letzte Rückfrage",
                    MessageBoxImage.Warning))
                return;

            StopAudioPreview();

            int backups;
            try
            {
                backups = _tournamentService.DeleteAllData();
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Daten konnten nicht vollständig gelöscht werden: " + ex.Message);
                return;
            }

            DataDeleted?.Invoke();
            _dialog.ShowInfo("Alle Daten wurden gelöscht" +
                             (backups > 0 ? $" (inkl. {backups} Sicherung{(backups == 1 ? "" : "en")})" : "") +
                             ".\n\nDie Datenbank ist jetzt leer und kann weitergegeben werden.", "Daten löschen");
            CloseRequested?.Invoke();
        }

        // ---------------------------------------------------------------- Start- und Stop-Sound

        private const string SoundFileFilter = "Audiodateien (*.mp3;*.mp4)|*.mp3;*.mp4";

        /// <summary>Gewählter Start-Sound (vollständiger Pfad) oder null = keiner.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(StartSoundText), nameof(HasStartSound))]
        private string? startSound;

        /// <summary>Gewählter Stop-Sound (vollständiger Pfad) oder null = keiner.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(StopSoundText), nameof(HasStopSound))]
        private string? stopSound;

        public bool HasStartSound => StartSound != null;
        public bool HasStopSound => StopSound != null;

        public string StartSoundText => SoundText(StartSound, "Keiner – die Rundenmusik beginnt sofort.");
        public string StopSoundText => SoundText(StopSound, "Keiner – die Musik wird zum Rundenende ausgeblendet.");

        private static string SoundText(string? path, string fallback) =>
            path == null ? fallback
            : File.Exists(path) ? Path.GetFileName(path)
            : $"{Path.GetFileName(path)} – nicht gefunden";

        private void LoadSignalSounds()
        {
            try
            {
                (StartSound, StopSound) = DatabaseService.GetSignalSounds();
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Start- und Stop-Sound konnten nicht geladen werden: " + ex.Message, "Audio");
            }
        }

        [RelayCommand]
        private void ChooseStartSound() => ChooseSignalSound(true);

        [RelayCommand]
        private void ChooseStopSound() => ChooseSignalSound(false);

        [RelayCommand]
        private void ClearStartSound() => SaveSignalSound(true, null);

        [RelayCommand]
        private void ClearStopSound() => SaveSignalSound(false, null);

        [RelayCommand]
        private void PreviewStartSound()
        {
            if (StartSound != null)
                _audioService.PlayPreview(StartSound);
        }

        [RelayCommand]
        private void PreviewStopSound()
        {
            if (AudioService.StopSoundPath is { } path)
                _audioService.PlayPreview(path);
        }

        private void ChooseSignalSound(bool start)
        {
            string? file = _dialog.PickFile(start ? "Start-Sound wählen" : "Stop-Sound wählen", SoundFileFilter,
                                            (start ? StartSound : StopSound) ?? AudioFolder + "\\");
            if (file != null)
                SaveSignalSound(start, file);
        }

        private void SaveSignalSound(bool start, string? file)
        {
            try
            {
                _audioService.StopAudio();
                DatabaseService.SaveSignalSound(start, file);

                if (start)
                    StartSound = file;
                else
                    StopSound = file;
            }
            catch (Exception ex)
            {
                _dialog.ShowError((start ? "Start-Sound" : "Stop-Sound") + " konnte nicht gespeichert werden: " + ex.Message, "Audio");
            }
        }

        // ---------------------------------------------------------------- Rundenmusik: eine Datei für alle Runden

        private bool _loadingSingleMusic;

        /// <summary>true = eine Datei für alle Runden (wird fortgesetzt), false = je Runde eine Datei aus dem Ordner.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsPerRoundMusicMode))]
        private bool isSingleMusicMode;

        public bool IsPerRoundMusicMode => !IsSingleMusicMode;

        /// <summary>Gewählte Datei für alle Runden (vollständiger Pfad) oder null.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSingleMusicFile), nameof(SingleMusicText), nameof(SingleMusicPositionText))]
        private string? singleMusicFile;

        /// <summary>Stelle in Sekunden, an der die nächste Runde weiterspielt.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SingleMusicPositionText), nameof(CanRestartSingleMusic))]
        private double singleMusicPosition;

        public bool HasSingleMusicFile => SingleMusicFile != null;
        public bool CanRestartSingleMusic => HasSingleMusicFile && SingleMusicPosition > 0;

        public string SingleMusicText => SingleMusicFile == null
            ? "Keine Datei gewählt – bitte eine Musikdatei wählen."
            : File.Exists(SingleMusicFile) ? Path.GetFileName(SingleMusicFile)
            : Path.GetFileName(SingleMusicFile) + " (nicht gefunden)";

        public string SingleMusicPositionText
        {
            get
            {
                if (SingleMusicFile == null)
                    return string.Empty;

                string length = AudioService.GetDuration(SingleMusicFile) is { } t ? $" · Länge {Clock(t)}" : string.Empty;
                return (SingleMusicPosition > 0
                           ? $"Nächste Runde spielt ab {Clock(TimeSpan.FromSeconds(SingleMusicPosition))} weiter"
                           : "Nächste Runde beginnt am Anfang") + length +
                       ". Am Ende der Datei geht es von vorn los; ein neues Turnier beginnt am Anfang.";
            }
        }

        private static string Clock(TimeSpan t) =>
            t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

        private void LoadSingleMusic()
        {
            try
            {
                _loadingSingleMusic = true;
                var (single, file, position) = DatabaseService.GetSingleMusic();
                IsSingleMusicMode = single;
                SingleMusicFile = file;
                SingleMusicPosition = position;
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Einstellung der Rundenmusik konnte nicht geladen werden: " + ex.Message, "Audio");
            }
            finally
            {
                _loadingSingleMusic = false;
            }
        }

        partial void OnIsSingleMusicModeChanged(bool value)
        {
            if (_loadingSingleMusic)
                return;

            try
            {
                _audioService.StopAudio();
                DatabaseService.SaveMusicMode(value);
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Einstellung der Rundenmusik konnte nicht gespeichert werden: " + ex.Message, "Audio");
            }
        }

        /// <summary>Umschalten: "single" = eine Datei für alle Runden, sonst je Runde eine Datei.</summary>
        [RelayCommand]
        private void SelectMusicMode(string? mode) => IsSingleMusicMode = mode == "single";

        [RelayCommand]
        private void ChooseSingleMusicFile()
        {
            string? file = _dialog.PickFile("Musikdatei für alle Runden wählen", SoundFileFilter,
                                            SingleMusicFile ?? (HasAudioFolder ? AudioFolder + "\\" : null));
            if (file != null)
                SaveSingleMusicFile(file);
        }

        [RelayCommand]
        private void ClearSingleMusicFile() => SaveSingleMusicFile(null);

        /// <summary>Die nächste Runde beginnt wieder am Anfang der Datei.</summary>
        [RelayCommand]
        private void RestartSingleMusic()
        {
            try
            {
                DatabaseService.SaveSingleMusicPosition(0);
                SingleMusicPosition = 0;
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Stelle konnte nicht zurückgesetzt werden: " + ex.Message, "Audio");
            }
        }

        [RelayCommand]
        private void PreviewSingleMusic()
        {
            if (SingleMusicFile != null)
                _audioService.PlayPreview(SingleMusicFile);
        }

        private void SaveSingleMusicFile(string? file)
        {
            try
            {
                _audioService.StopAudio();
                DatabaseService.SaveSingleMusicFile(file);
                SingleMusicFile = file;
                SingleMusicPosition = 0;
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Musikdatei konnte nicht gespeichert werden: " + ex.Message, "Audio");
            }
        }

        // ---------------------------------------------------------------- Rundenmusik

        // Gespeichert wird wie bisher eine Liste aus Dateiname + „genutzt“: erst die Reihenfolge (genutzt),
        // danach die übrigen Dateien (nicht genutzt). Die Oberfläche zeigt beides als zwei Listen.

        /// <summary>Eingeplante Dateien in der Reihenfolge der Runden.</summary>
        public ObservableCollection<AudioTrackViewModel> PlaylistTracks { get; } = new();

        /// <summary>Übrige Dateien des Ordners, nach Namen sortiert.</summary>
        public ObservableCollection<AudioTrackViewModel> AvailableTracks { get; } = new();

        /// <summary>Gefilterte Sicht auf <see cref="AvailableTracks"/> (Suche).</summary>
        public ICollectionView AvailableView { get; private set; } = null!;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AudioFolderText), nameof(HasAudioFolder))]
        private string? audioFolder;

        [ObservableProperty]
        private string audioSummary = string.Empty;

        [ObservableProperty]
        private string availableSearch = string.Empty;

        [ObservableProperty]
        private string availableHeader = string.Empty;

        [ObservableProperty]
        private string playlistHeader = string.Empty;

        public bool HasAudioFolder => !string.IsNullOrWhiteSpace(AudioFolder);
        public string AudioFolderText => HasAudioFolder ? AudioFolder! : "Kein Ordner gewählt – bitte den Ordner mit der Musik wählen.";

        public bool HasPlaylist => PlaylistTracks.Count > 0;

        /// <summary>Linke Liste leer (alles eingeplant oder Suche ohne Treffer)?</summary>
        public bool IsAvailableEmpty => HasAudioFolder && (AvailableView == null || AvailableView.IsEmpty);

        public string AvailableEmptyText => AvailableTracks.Count == 0
            ? "Alle Dateien sind eingeplant."
            : $"Keine Datei gefunden für „{AvailableSearch.Trim()}“.";

        partial void OnAvailableSearchChanged(string value)
        {
            AvailableView.Refresh();
            UpdateAudioTexts();
        }

        partial void OnCountRoundsChanged(int value)
        {
            UpdateAudioNumbers();
            foreach (var suggestion in RoundSuggestions)
                suggestion.IsSelected = suggestion.Rounds == value;
        }

        private void InitAudioViews()
        {
            AvailableView = CollectionViewSource.GetDefaultView(AvailableTracks);
            AvailableView.Filter = o => o is AudioTrackViewModel t &&
                (string.IsNullOrWhiteSpace(AvailableSearch) ||
                 t.FileName.Contains(AvailableSearch.Trim(), StringComparison.CurrentCultureIgnoreCase));
        }

        private void LoadAudioPlaylist()
        {
            try
            {
                DatabaseService.EnsureSchema();
                AudioFolder = DatabaseService.GetAudioFolder();
                ShowAudioTracks(AudioPlaylist.Merge(DatabaseService.LoadAudioTracks(), AudioPlaylist.Scan(AudioFolder),
                    AudioService.SignalFileNamesIn(AudioFolder)));
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Einstellungen der Rundenmusik konnten nicht geladen werden: " + ex.Message, "Audio");
            }
        }

        [RelayCommand]
        private void ChooseAudioFolder()
        {
            string? folder = _dialog.PickFolder("Ordner mit den Audiodateien wählen", AudioFolder);
            if (folder == null)
                return;

            // gleicher Ordner: Reihenfolge behalten und nur neu einlesen; anderer Ordner: neu beginnen
            bool sameFolder = string.Equals(folder, AudioFolder, StringComparison.OrdinalIgnoreCase);
            var saved = sameFolder ? CurrentTracks() : new List<AudioTrack>();

            AudioFolder = folder;
            AvailableSearch = string.Empty;
            ShowAudioTracks(AudioPlaylist.Merge(saved, AudioPlaylist.Scan(folder), AudioService.SignalFileNamesIn(folder)));
            SaveAudioPlaylist();

            if (PlaylistTracks.Count + AvailableTracks.Count == 0)
                _dialog.ShowWarning("In diesem Ordner liegen keine mp3- oder mp4-Dateien.", "Rundenmusik");
        }

        /// <summary>Ordner neu einlesen (Dateien hinzugekommen oder entfernt).</summary>
        [RelayCommand]
        private void RefreshAudioFiles()
        {
            if (!HasAudioFolder)
                return;

            ShowAudioTracks(AudioPlaylist.Merge(CurrentTracks(), AudioPlaylist.Scan(AudioFolder),
                AudioService.SignalFileNamesIn(AudioFolder)));
            SaveAudioPlaylist();
        }

        /// <summary>Ordner-Auswahl aufheben: dann läuft kein Ton, bis wieder ein Ordner gewählt ist.</summary>
        [RelayCommand]
        private void ClearAudioFolder()
        {
            if (!HasAudioFolder ||
                !_dialog.Confirm("Ordner-Auswahl aufheben?\n\nOhne Musikordner läuft keine Rundenmusik. " +
                                 "Die festgelegte Reihenfolge geht dabei verloren.", "Rundenmusik"))
                return;

            _audioService.StopAudio();
            AudioFolder = null;
            AvailableSearch = string.Empty;
            ShowAudioTracks(new List<AudioTrack>());
            SaveAudioPlaylist();
        }

        // ---- Zusammenstellen

        /// <summary>Gewählte Dateien ans Ende der Reihenfolge (oder an <paramref name="index"/>) übernehmen.</summary>
        public void AddToPlaylist(IEnumerable<AudioTrackViewModel> tracks, int? index = null)
        {
            var list = tracks.Where(AvailableTracks.Contains).OrderBy(AvailableTracks.IndexOf).ToList();
            if (list.Count == 0)
                return;

            int insertAt = Math.Clamp(index ?? PlaylistTracks.Count, 0, PlaylistTracks.Count);
            foreach (var track in list)
            {
                AvailableTracks.Remove(track);
                PlaylistTracks.Insert(insertAt++, track);
            }

            OnAudioTracksChanged();
        }

        /// <summary>Dateien aus der Reihenfolge nehmen; sie kommen sortiert zurück zu den verfügbaren.</summary>
        public void RemoveFromPlaylist(IEnumerable<AudioTrackViewModel> tracks)
        {
            var list = tracks.Where(PlaylistTracks.Contains).ToList();
            if (list.Count == 0)
                return;

            foreach (var track in list)
            {
                PlaylistTracks.Remove(track);
                track.Number = track.RoundsText = string.Empty;
                InsertSorted(AvailableTracks, track);
            }

            OnAudioTracksChanged();
        }

        /// <summary>Dateien der Reihenfolge an eine Stelle verschieben (Ziehen &amp; Ablegen, an den Anfang/ans Ende).</summary>
        public void MoveInPlaylist(IEnumerable<AudioTrackViewModel> tracks, int index)
        {
            var list = tracks.Where(PlaylistTracks.Contains).OrderBy(PlaylistTracks.IndexOf).ToList();
            if (list.Count == 0)
                return;

            // Zielplatz um die davor liegenden, verschobenen Einträge korrigieren
            int target = Math.Clamp(index, 0, PlaylistTracks.Count) - list.Count(t => PlaylistTracks.IndexOf(t) < index);
            foreach (var track in list)
                PlaylistTracks.Remove(track);

            target = Math.Clamp(target, 0, PlaylistTracks.Count);
            foreach (var track in list)
                PlaylistTracks.Insert(target++, track);

            OnAudioTracksChanged();
        }

        [RelayCommand]
        private void AddSelectedTracks(System.Collections.IList? selected) =>
            AddToPlaylist(selected?.Cast<AudioTrackViewModel>().ToList() ?? new());

        /// <summary>Alle (bei aktiver Suche: alle gefundenen) Dateien übernehmen.</summary>
        [RelayCommand]
        private void AddAllTracks() => AddToPlaylist(AvailableView.Cast<AudioTrackViewModel>().ToList());

        [RelayCommand]
        private void RemoveSelectedTracks(System.Collections.IList? selected) =>
            RemoveFromPlaylist(selected?.Cast<AudioTrackViewModel>().ToList() ?? new());

        [RelayCommand]
        private void ClearPlaylist()
        {
            if (PlaylistTracks.Count == 0 ||
                !_dialog.Confirm($"Alle {PlaylistTracks.Count} Dateien aus der Reihenfolge nehmen?", "Rundenmusik"))
                return;

            RemoveFromPlaylist(PlaylistTracks.ToList());
        }

        [RelayCommand]
        private void MoveTracksUp(System.Collections.IList? selected) => Shift(selected, -1);

        [RelayCommand]
        private void MoveTracksDown(System.Collections.IList? selected) => Shift(selected, +1);

        [RelayCommand]
        private void MoveTracksToTop(System.Collections.IList? selected) =>
            MoveInPlaylist(selected?.Cast<AudioTrackViewModel>().ToList() ?? new(), 0);

        [RelayCommand]
        private void MoveTracksToBottom(System.Collections.IList? selected) =>
            MoveInPlaylist(selected?.Cast<AudioTrackViewModel>().ToList() ?? new(), PlaylistTracks.Count);

        /// <summary>Gewählte Einträge um einen Platz verschieben; die Lücken dazwischen bleiben erhalten.</summary>
        private void Shift(System.Collections.IList? selected, int direction)
        {
            var chosen = selected?.Cast<AudioTrackViewModel>().Where(PlaylistTracks.Contains).ToHashSet() ?? new();
            if (chosen.Count == 0)
                return;

            var order = direction < 0
                ? PlaylistTracks.Where(chosen.Contains).OrderBy(PlaylistTracks.IndexOf).ToList()
                : PlaylistTracks.Where(chosen.Contains).OrderByDescending(PlaylistTracks.IndexOf).ToList();

            bool moved = false;
            foreach (var track in order)
            {
                int i = PlaylistTracks.IndexOf(track);
                int j = i + direction;
                if (j < 0 || j >= PlaylistTracks.Count || chosen.Contains(PlaylistTracks[j]))
                    continue; // am Rand oder vom Nachbarn blockiert
                PlaylistTracks.Move(i, j);
                moved = true;
            }

            if (moved)
                OnAudioTracksChanged();
        }

        /// <summary>Reihenfolge zufällig mischen.</summary>
        [RelayCommand]
        private void ShufflePlaylist()
        {
            if (PlaylistTracks.Count < 2)
                return;

            var rng = new Random();
            var shuffled = PlaylistTracks.OrderBy(_ => rng.Next()).ToList();
            for (int i = 0; i < shuffled.Count; i++)
                PlaylistTracks.Move(PlaylistTracks.IndexOf(shuffled[i]), i);

            OnAudioTracksChanged();
        }

        [RelayCommand]
        private void PreviewAudioTrack(AudioTrackViewModel? track)
        {
            if (track != null && HasAudioFolder)
                _audioService.PlayPreview(Path.Combine(AudioFolder!, track.FileName));
        }

        [RelayCommand]
        private void StopAudioPreview() => _audioService.StopAudio();

        private static readonly IComparer<string> NameOrder = Comparer<string>.Create((a, b) =>
            string.Compare(NaturalKey(a), NaturalKey(b), StringComparison.CurrentCultureIgnoreCase));

        private static string NaturalKey(string name) =>
            System.Text.RegularExpressions.Regex.Replace(name, @"\d+", m => m.Value.PadLeft(10, '0'));

        private static void InsertSorted(ObservableCollection<AudioTrackViewModel> list, AudioTrackViewModel track)
        {
            int i = 0;
            while (i < list.Count && NameOrder.Compare(list[i].FileName, track.FileName) < 0)
                i++;
            list.Insert(i, track);
        }

        private List<AudioTrack> CurrentTracks() =>
            PlaylistTracks.Select(t => new AudioTrack(t.FileName, true))
                .Concat(AvailableTracks.Select(t => new AudioTrack(t.FileName, false)))
                .ToList();

        private void ShowAudioTracks(List<AudioTrack> tracks)
        {
            PlaylistTracks.Clear();
            AvailableTracks.Clear();

            foreach (var track in tracks.Where(t => t.Enabled))
                PlaylistTracks.Add(new AudioTrackViewModel(track.FileName));

            foreach (var track in tracks.Where(t => !t.Enabled).OrderBy(t => t.FileName, NameOrder))
                AvailableTracks.Add(new AudioTrackViewModel(track.FileName));

            UpdateAudioNumbers();
            _ = LoadDurationsAsync(PlaylistTracks.Concat(AvailableTracks).ToList(), AudioFolder);
        }

        /// <summary>
        /// Spieldauer der Dateien im Hintergrund ermitteln, damit das Fenster nicht hängt.
        /// Ergebnisse bleiben je Datei (Pfad + Änderungszeit) zwischengespeichert.
        /// </summary>
        private static async Task LoadDurationsAsync(IReadOnlyList<AudioTrackViewModel> tracks, string? folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                return;

            foreach (var track in tracks)
            {
                string path = Path.Combine(folder, track.FileName);
                var length = await Task.Run(() => AudioService.GetDuration(path));
                track.Duration = length is { } t ? FormatTrackLength(t) : "?";
            }
        }

        public static string FormatTrackLength(TimeSpan t) =>
            t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

        /// <summary>Reihenfolge oder Auswahl geändert: Nummern neu vergeben und sofort speichern.</summary>
        private void OnAudioTracksChanged()
        {
            UpdateAudioNumbers();
            SaveAudioPlaylist();
        }

        private void UpdateAudioNumbers()
        {
            int count = PlaylistTracks.Count;
            int rounds = CountRounds;

            for (int i = 0; i < count; i++)
            {
                var track = PlaylistTracks[i];
                track.Number = (i + 1).ToString();

                // bei mehr Runden als Dateien beginnt die Reihenfolge von vorn
                var inRounds = rounds > 0
                    ? Enumerable.Range(1, rounds).Where(r => (r - 1) % count == i).ToList()
                    : new List<int> { i + 1 };
                track.RoundsText = inRounds.Count == 0 ? "–" : "Runde " + string.Join(" · ", inRounds);
            }

            OnPropertyChanged(nameof(HasPlaylist));
            UpdateAudioTexts();
        }

        private void UpdateAudioTexts()
        {
            int count = PlaylistTracks.Count;
            int visible = AvailableView?.Cast<object>().Count() ?? AvailableTracks.Count;

            AvailableHeader = string.IsNullOrWhiteSpace(AvailableSearch)
                ? $"Verfügbar ({AvailableTracks.Count})"
                : $"Verfügbar ({visible} von {AvailableTracks.Count})";
            PlaylistHeader = $"Reihenfolge der Runden ({count})";
            OnPropertyChanged(nameof(IsAvailableEmpty));
            OnPropertyChanged(nameof(AvailableEmptyText));

            int rounds = CountRounds;
            AudioSummary = !HasAudioFolder
                ? string.Empty
                : count == 0
                    ? "Noch keine Datei eingeplant – es laufen alle Musikdateien des Ordners der Reihe nach."
                    : rounds > count
                        ? $"{count} Dateien für {rounds} Runden: ab Runde {count + 1} beginnt die Reihenfolge wieder von vorn."
                        : rounds > 0 && rounds < count
                            ? $"{count} Dateien eingeplant, bei {rounds} Runden laufen nur die ersten {rounds}."
                            : $"{count} Dateien eingeplant – Runde 1 spielt Nr. 1, Runde 2 Nr. 2 usw.";
        }

        private void SaveAudioPlaylist()
        {
            try
            {
                DatabaseService.SaveAudioPlaylist(AudioFolder, CurrentTracks());
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Rundenmusik konnte nicht gespeichert werden: " + ex.Message, "Audio");
            }
        }

        [RelayCommand]
        private void OpenPlayerList()
        {
            _windows.ShowPlayerList();
            RefreshActivePlayers(); // Spieler könnten (de)aktiviert worden sein
        }

        private void RefreshActivePlayers()
        {
            try
            {
                ActivePlayers = _tournamentService.GetActivePlayerCount();
            }
            catch
            {
                ActivePlayers = 0;
            }
        }

        private void OnAudioError(string message) => _dialog.ShowError(message, "Audio");

        public void Dispose()
        {
            _audioService.ErrorOccurred -= OnAudioError;
            _audioService.StopAudio();
        }
    }
}
