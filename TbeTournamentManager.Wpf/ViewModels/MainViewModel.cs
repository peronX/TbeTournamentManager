using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TbeTournamentManager.Wpf.Application.Enums;
using TbeTournamentManager.Wpf.Domain.Models;
using TbeTournamentManager.Wpf.Domain.Services;
using TbeTournamentManager.Wpf.Services;

namespace TbeTournamentManager.Wpf.ViewModels
{
    /// <summary>Turnierboard (vorher FormTournament).</summary>
    public partial class MainViewModel : ObservableObject
    {
        /// <summary>Eingestellte Feldzahl des Turniers: so viele Felder zeigt die Hauptansicht.</summary>
        private int _courtCount = RoundPlanner.DefaultCourts;
        private const int FadeOutSeconds = 2;
        private const int DefaultPlayoffMinutes = 5;


        private readonly TournamentService _tournamentService;
        private readonly AudioService _audioService;
        private readonly IDialogService _dialog;
        private readonly IWindowService _windows;
        private readonly DispatcherTimer _roundTimer;

        /// <summary>Stoppuhr für die Pause: läuft ab dem Ende einer Runde bis zum Start der nächsten.</summary>
        private readonly DispatcherTimer _pauseTimer;

        /// <summary>Countdown der Startverzögerung (vor Start-Sound/Musik und Spielzeit).</summary>
        private readonly DispatcherTimer _startDelayTimer;
        private int _startDelayRemaining;
        private int _pendingRoundSeconds;
        private int _pendingMusicRound;
        private DateTime _pauseStartedAt;

        /// <summary>Geplante Pause zwischen den Runden (aus dem Admin; 3 Min., wenn ein altes Turnier keine hat).</summary>
        private const int DefaultPauseMinutes = 3;
        private int _pauseMinutes = DefaultPauseMinutes;

        private List<Matches> _matches = new();
        private List<Player> _skippedPlayers = new();
        private int _remainingSeconds;

        // Stechen um die Plätze 1–3
        private List<PlayoffMatch> _playoffMatches = new();
        private int _playoffRound;
        private int _stopSoundSeconds;
        /// <summary>Stelle der Datei für alle Runden beim Rundenstart (für „Start zurück“).</summary>
        private double _singleMusicPositionAtStart;

        public MainViewModel(TournamentService tournamentService, AudioService audioService,
            IDialogService dialog, IWindowService windows)
        {
            _tournamentService = tournamentService;
            _audioService = audioService;
            _dialog = dialog;
            _windows = windows;

            _audioService.ErrorOccurred += msg => _dialog.ShowError(msg, "Audio");

            _roundTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _roundTimer.Tick += RoundTimer_Tick;

            _startDelayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _startDelayTimer.Tick += StartDelayTimer_Tick;

            _pauseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _pauseTimer.Tick += (_, _) =>
            {
                UpdatePauseText();
                // dauert die Pause länger als geplant, verschiebt sich das Ende
                UpdateExpectedEnd();
            };

            _windows.PlayersChanged += OnPlayersChanged;

            ShowCourts();
        }

        public ObservableCollection<CourtViewModel> Courts { get; } = new();
        public ObservableCollection<PlayerSlotViewModel> SkippedPlayers { get; } = new();

        /// <summary>Im laufenden Turnier ausgeschiedene Spieler (Fußleiste), mit Knopf zum Wiedereinsteigen.</summary>
        public ObservableCollection<PlayerSlotViewModel> RetiredPlayers { get; } = new();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DrawButtonState), nameof(IsRoundNumberActive))]
        [NotifyCanExecuteChangedFor(nameof(DrawCommand), nameof(StartCommand), nameof(StopCommand), nameof(PlayoffCommand), nameof(UndoStartCommand))]
        private TournamentState state = TournamentState.NoTournament;

        /// <summary>Zuletzt gestartete Runde (in der DB: Tournament.ActualRound).</summary>
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(UndoStartCommand))]
        private int actRoundId;

        /// <summary>Angezeigte Rundennummer (bei Auslosung bereits die nächste Runde).</summary>
        [ObservableProperty]
        private int displayedRound;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DisplayedTotalRounds))]
        private int totalRounds;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(TimePerRoundText))]
        private int minutesPerRound;

        /// <summary>Das Stechen um die Plätze läuft bzw. ist gespielt; die Felder zeigen dann die Stechspiele.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(RoundCaption), nameof(DisplayedTotalRounds), nameof(TimePerRoundText), nameof(PlayoffButtonText))]
        [NotifyCanExecuteChangedFor(nameof(UndoStartCommand))]
        private bool isPlayoff;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DisplayedTotalRounds))]
        private int playoffRounds;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(TimePerRoundText))]
        private int playoffMinutes;

        public string RoundCaption => IsPlayoff ? "STECHEN" : "RUNDE";
        public int DisplayedTotalRounds => IsPlayoff ? PlayoffRounds : TotalRounds;
        public string PlayoffButtonText => IsPlayoff ? "Plätze anzeigen" : "Plätze ausspielen";

        [ObservableProperty]
        private string remainingTimeText = "00:00";

        /// <summary>Wie lange die Pause seit dem Ende der letzten Runde schon dauert (mm:ss).</summary>
        [ObservableProperty]
        private string pauseText = "00:00";

        [ObservableProperty]
        private bool isPauseRunning;

        /// <summary>Runde zu Ende → Pausen-Stoppuhr ab 0; Runde gestartet, neues Turnier o. Ä. → Stoppuhr aus.</summary>
        partial void OnStateChanged(TournamentState oldValue, TournamentState newValue)
        {
            if (oldValue == TournamentState.RoundStarted && newValue == TournamentState.RoundFinished)
            {
                _pauseStartedAt = DateTime.Now;
                UpdatePauseText();
                IsPauseRunning = true;
                _pauseTimer.Start();
            }
            else if (newValue is TournamentState.RoundStarted or TournamentState.NoTournament or TournamentState.TournamentCreated)
            {
                _pauseTimer.Stop();
                IsPauseRunning = false;
            }

            UpdateExpectedEnd();
        }

        partial void OnActRoundIdChanged(int value) => UpdateExpectedEnd();
        partial void OnTotalRoundsChanged(int value) => UpdateExpectedEnd();
        partial void OnMinutesPerRoundChanged(int value) => UpdateExpectedEnd();
        partial void OnIsPlayoffChanged(bool value) => UpdateExpectedEnd();

        /// <summary>Voraussichtliches Turnierende, z. B. „Ende ca. 21:40 Uhr · noch 5 Runden“ (leer im Stechen / ohne Turnier).</summary>
        [ObservableProperty]
        private string expectedEndText = string.Empty;

        /// <summary>
        /// Ende = Restzeit der laufenden Runde bzw. Rest der geplanten Pause + alle noch nicht gestarteten Runden
        /// mit je einer Pause davor. Wird bei Rundenstart, Rundenende und während einer überzogenen Pause neu berechnet.
        /// </summary>
        private void UpdateExpectedEnd()
        {
            if (IsPlayoff || TotalRounds <= 0 || State == TournamentState.NoTournament)
            {
                ExpectedEndText = string.Empty;
                return;
            }

            var now = DateTime.Now;
            int roundSeconds = MinutesPerRound * 60;
            int pauseSeconds = _pauseMinutes * 60;
            int notStarted = Math.Max(0, TotalRounds - ActRoundId);
            int restSeconds;
            int roundsLeft;

            if (State == TournamentState.RoundStarted)
            {
                restSeconds = Math.Max(0, _remainingSeconds) + (IsStartDelayRunning ? _startDelayRemaining : 0)
                              + notStarted * (pauseSeconds + roundSeconds);
                roundsLeft = notStarted + 1;
            }
            else
            {
                if (notStarted == 0)
                {
                    ExpectedEndText = "Alle Runden gespielt";
                    return;
                }

                // vor der ersten Runde keine Pause; nach einer Runde nur noch der Rest der geplanten Pause
                int pauseBeforeNext = ActRoundId == 0 ? 0
                    : IsPauseRunning ? Math.Max(0, pauseSeconds - (int)(now - _pauseStartedAt).TotalSeconds)
                    : pauseSeconds;
                restSeconds = pauseBeforeNext + notStarted * roundSeconds + (notStarted - 1) * pauseSeconds;
                roundsLeft = notStarted;
            }

            ExpectedEndText = $"Ende ca. {now.AddSeconds(restSeconds):HH:mm} Uhr  ·  noch {roundsLeft} {(roundsLeft == 1 ? "Runde" : "Runden")}";
        }

        private void UpdatePauseText()
        {
            var elapsed = DateTime.Now - _pauseStartedAt;
            PauseText = elapsed.TotalHours >= 1 ? elapsed.ToString(@"h\:mm\:ss") : elapsed.ToString(@"mm\:ss");
        }

        [ObservableProperty]
        private string infoMessage = string.Empty;

        public string TimePerRoundText => TimeSpan.FromMinutes(IsPlayoff ? PlayoffMinutes : MinutesPerRound).ToString(@"mm\:ss");

        /// <summary>Rundennummer grün, solange die gestartete Runde aktuell ist (vorher ForeColor 34,177,76).</summary>
        public bool IsRoundNumberActive => State is TournamentState.RoundStarted or TournamentState.RoundFinished;

        public DrawButtonState DrawButtonState => State switch
        {
            TournamentState.DrawDone => DrawButtonState.Active,
            TournamentState.TournamentCreated or TournamentState.RoundFinished => DrawButtonState.Ready,
            _ => DrawButtonState.Disabled
        };

        /// <summary>Beim Start des Fensters: letztes Turnier laden (vorher Konstruktor + Round_Load).</summary>
        public void Initialize()
        {
            if (!DatabaseService.CanOpenDatabase())
            {
                _dialog.ShowError($"Datenbank konnte nicht geöffnet werden:\n{DatabaseService.DbPath}", "Datenbank");
                return;
            }

            TournamentSnapshot snapshot;
            try
            {
                DatabaseService.EnsureSchema();
                snapshot = _tournamentService.LoadCurrentTournament();
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Turnier konnte nicht geladen werden: " + ex.Message);
                return;
            }

            if (!snapshot.Exists)
            {
                State = TournamentState.NoTournament;
                _dialog.ShowInfo("Kein vorhandenes Turnier gefunden! Bitte neues erstellen.", "Kein Turnier gefunden");
                return;
            }

            ActRoundId = snapshot.ActualRoundId;
            DisplayedRound = snapshot.ActualRoundId;
            TotalRounds = snapshot.NumberOfRounds;
            MinutesPerRound = snapshot.MinutesPerRound;
            _pauseMinutes = snapshot.PauseMinutes ?? DefaultPauseMinutes;
            _courtCount = snapshot.Courts;
            ShowCourts(snapshot.Matches, snapshot.SkippedPlayers);
            State = TournamentState.TournamentCreated;

            if (snapshot.Matches.Count > 0)
                InfoMessage = "Turnier geladen";

            // ein begonnenes Stechen nach einem Neustart fortsetzen
            try
            {
                PlayoffSnapshot playoff = _tournamentService.LoadPlayoff();
                if (playoff.Exists)
                {
                    EnterPlayoff(playoff);
                    InfoMessage = "Turnier geladen – Stechen um die Plätze wird fortgesetzt.";
                }
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Stechen konnte nicht geladen werden: " + ex.Message);
            }
        }

        // ---------------------------------------------------------------- Auslosen

        private bool CanDraw() => State is TournamentState.TournamentCreated or TournamentState.DrawDone or TournamentState.RoundFinished;

        [RelayCommand(CanExecute = nameof(CanDraw))]
        private void Draw()
        {
            // Doppelklick auf „Auslosen“: der zweite Klick kommt direkt nach der eben erstellten Auslosung
            // und soll weder fragen noch neu auslosen
            if (State == TournamentState.DrawDone && DateTime.Now - _lastDrawAt < DrawRepeatGuard)
                return;

            // während des Stechens ist das normale Auslosen gesperrt – es sei denn, das Stechen wird verworfen
            if (IsPlayoff)
            {
                if (!_dialog.Confirm("Es läuft ein Stechen um die Plätze bzw. die Plätze wurden bereits ausgespielt.\n\n" +
                                     "Soll das Stechen verworfen werden (alle Stech-Ergebnisse gehen verloren) " +
                                     "und normal weiter ausgelost werden?",
                                     "Stechen verwerfen", MessageBoxImage.Warning))
                    return;

                try
                {
                    LeavePlayoff();
                }
                catch (Exception ex)
                {
                    _dialog.ShowError("Stechen konnte nicht verworfen werden: " + ex.Message);
                    return;
                }
            }

            // check if all winners has been set from last round
            if (ActRoundId > 0 && _tournamentService.GetOpenMatchesCount(ActRoundId) > 0)
            {
                _dialog.ShowWarning("Bitte vor neuer Auslosung erst alle Gewinner festlegen!", "Gewinner festlegen");
                return;
            }

            if (State == TournamentState.DrawDone &&
                !_dialog.Confirm("Warnung: Auslosung wurde bereits vorgenommen! Erneut auslosen?", "!!!! WARNUNG !!!!"))
                return;

            if (TotalRounds > 0 && ActRoundId >= TotalRounds &&
                !_dialog.Confirm($"Warnung: Es wurden bereits {ActRoundId} von {TotalRounds} Runden gespielt!\n" +
                                 "Soll trotzdem eine neue Auslosung vorgenommen werden?",
                                 "Gesamtanzahl an Runden erreicht"))
                return;

            if (!CreateDraw())
                return;

            InfoMessage = (_tournamentService.IsDrawStrengthRound ? "Neue Auslosung erstellt (Stärkerunde)! " : "Neue Auslosung erstellt! ")
                          + DateTime.Now.ToString("HH:mm:ss");
        }

        /// <summary>
        /// Neue Auslosung erstellen und anzeigen. Gibt es zu wenige aktive Spieler für ein Feld, wird die
        /// Auslosung verworfen und wieder die letzte Runde angezeigt. Liefert true, wenn ausgelost wurde.
        /// </summary>
        /// <summary>Zeitpunkt der letzten Auslosung (Schutz gegen Doppelklick auf „Auslosen“).</summary>
        private DateTime _lastDrawAt = DateTime.MinValue;
        private static readonly TimeSpan DrawRepeatGuard = TimeSpan.FromSeconds(1.5);

        private bool CreateDraw()
        {
            try
            {
                var (matches, skipped) = _tournamentService.CreateDraw(ActRoundId);

                if (matches.Count == 0)
                {
                    _dialog.ShowWarning($"Es sind nur noch {_tournamentService.GetActivePlayerCount()} Spieler aktiv.\n\n" +
                                        $"Für eine Runde werden mindestens {TournamentService.MinPlayers} Spieler gebraucht. " +
                                        "Bitte Spieler wieder mitspielen lassen oder das Turnier beenden.",
                                        "Zu wenige Spieler");
                    ShowLastRound();
                    return false;
                }

                ShowCourts(matches, skipped, skipsPending: true);
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Auslosung fehlgeschlagen: " + ex.Message);
                return false;
            }

            DisplayedRound = ActRoundId + 1;
            State = TournamentState.DrawDone;
            _lastDrawAt = DateTime.Now;
            return true;
        }

        /// <summary>Ohne gültige Auslosung: wieder die zuletzt gestartete Runde anzeigen.</summary>
        private void ShowLastRound()
        {
            try
            {
                TournamentSnapshot snapshot = _tournamentService.LoadCurrentTournament();
                ShowCourts(snapshot.Matches, snapshot.SkippedPlayers);
            }
            catch
            {
                ShowCourts();
            }

            DisplayedRound = ActRoundId;
            State = ActRoundId > 0 ? TournamentState.RoundFinished : TournamentState.TournamentCreated;
        }

        // ---------------------------------------------------------------- Runde starten / stoppen

        private bool CanStart() => State == TournamentState.DrawDone;

        [RelayCommand(CanExecute = nameof(CanStart))]
        private void Start()
        {
            if (State != TournamentState.DrawDone)
            {
                _dialog.ShowWarning("Erst neue Auslosung vornehmen!", "Neue Auslosung erstellen!");
                return;
            }

            if (IsPlayoff)
            {
                StartPlayoffRound();
                return;
            }

            // Ist seit dem Auslosen jemand ausgeschieden (deaktiviert) oder dazugekommen, passt die Auslosung nicht mehr
            try
            {
                if (!_tournamentService.IsDrawCurrent(_matches, _skippedPlayers))
                {
                    _dialog.ShowWarning("Seit der Auslosung wurden Spieler deaktiviert oder aktiviert.\n\n" +
                                        "Es wird jetzt neu ausgelost. Bitte die neue Auslosung prüfen und dann erneut starten.",
                                        "Spielerliste geändert");

                    if (CreateDraw())
                        InfoMessage = "Neu ausgelost, weil sich die Spielerliste geändert hat! " + DateTime.Now.ToString("HH:mm:ss");
                    return;
                }
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Auslosung konnte nicht geprüft werden: " + ex.Message);
                return;
            }

            int newRoundId = ActRoundId + 1;
            bool skipCompensated;

            try
            {
                skipCompensated = _tournamentService.StartRound(_matches, _skippedPlayers, newRoundId);
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Runde konnte nicht gestartet werden: " + ex.Message);
                return;
            }

            ActRoundId = newRoundId;
            DisplayedRound = newRoundId;
            State = TournamentState.RoundStarted;
            InfoMessage = skipCompensated
                ? "Runde gestartet! Aussetzer erhalten Punkte wie bei Unentschieden."
                : "Runde gestartet!";

            if (_tournamentService.LastRetroCompensatedSkips > 0)
                InfoMessage += $" {_tournamentService.LastRetroCompensatedSkips} frühere Aussetzer wurden nachträglich ausgeglichen.";

            StartTimedAudio(MinutesPerRound * 60, newRoundId);
        }

        private bool CanStop() => State == TournamentState.RoundStarted;

        [RelayCommand(CanExecute = nameof(CanStop))]
        private void Stop()
        {
            // die Runde wird in jedem Fall gestoppt – die Abfrage entscheidet nur über den Stop-Sound (nur wenn einer gewählt ist)
            // während der Startverzögerung lief noch nichts – dann auch keinen Stop-Sound anbieten
            bool playStopSound = !IsStartDelayRunning && AudioService.StopSoundPath != null &&
                                 _dialog.AskYesNo("Soll der Stop-Sound abgespielt werden?", "Runde beenden");

            StopRoundTimers();
            _audioService.StopAudio();

            if (playStopSound)
                _audioService.PlayStopSound();

            RemainingTimeText = "00:00";
            State = TournamentState.RoundFinished;
            InfoMessage = IsPlayoff ? "Stechrunde gestoppt. Bitte Spielpunkte eintragen." : "Runde gestoppt.";

            if (IsPlayoff)
                CheckPlayoffRoundComplete();
        }

        // ---------------------------------------------------------------- Start zurücknehmen

        private bool CanUndoStart() =>
            !IsPlayoff
            && State is TournamentState.RoundStarted or TournamentState.RoundFinished
            && _tournamentService.HasUndoForRound(ActRoundId);

        /// <summary>
        /// Versehentlich gestartete Runde zurücknehmen: Die Datenbank steht wieder wie vor dem Start, die Auslosung
        /// bleibt und kann erneut gestartet werden. Geht nur, solange noch kein Ergebnis eingetragen ist.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanUndoStart))]
        private void UndoStart()
        {
            int round = ActRoundId;

            try
            {
                if (_tournamentService.HasResults(round))
                {
                    _dialog.ShowWarning($"In Runde {round} wurden schon Ergebnisse eingetragen.\n\n" +
                                        "Der Start kann deshalb nicht mehr zurückgenommen werden.", "Start zurücknehmen");
                    return;
                }
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Runde konnte nicht geprüft werden: " + ex.Message);
                return;
            }

            if (!_dialog.Confirm($"Den Start von Runde {round} zurücknehmen?\n\n" +
                                 "Musik und Zeit werden gestoppt. Die Auslosung bleibt erhalten und kann neu gestartet " +
                                 "oder neu ausgelost werden. Punkte fürs Aussetzen und die Zähler werden zurückgesetzt.",
                                 "Start zurücknehmen", MessageBoxImage.Question))
                return;

            try
            {
                _tournamentService.UndoRoundStart(round);
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Start konnte nicht zurückgenommen werden: " + ex.Message);
                return;
            }

            StopRoundTimers();
            _audioService.StopAudio();
            // Datei für alle Runden: die zurückgenommene Runde soll die Musik nicht weiterspulen
            AudioService.SingleMusicPosition = _singleMusicPositionAtStart;
            RemainingTimeText = "00:00";

            ActRoundId = round - 1;
            DisplayedRound = round;
            State = TournamentState.DrawDone;
            InfoMessage = $"Start von Runde {round} zurückgenommen. Bitte erneut starten.";
        }

        // ---------------------------------------------------------------- Schließen

        /// <summary>Fenster wird geschlossen: Ton beenden (bei einer Datei für alle Runden wird die Stelle gemerkt).</summary>
        public void Shutdown()
        {
            StopRoundTimers();
            _audioService.StopAudio();
        }

        /// <summary>Beim Schließen des Fensters: läuft gerade eine Runde, erst nachfragen.</summary>
        public bool ConfirmClose()
        {
            if (State != TournamentState.RoundStarted)
                return true;

            return _dialog.Confirm((IsPlayoff ? "Die Stechrunde" : "Die Runde") + " läuft noch.\n\n" +
                                   "Trotzdem beenden? Musik und Zeit werden gestoppt. Gespeichert ist alles; " +
                                   "nach dem nächsten Start der App können die Ergebnisse eingetragen werden.",
                                   "Programm beenden", MessageBoxImage.Warning);
        }

        /// <summary>
        /// Ton einer Runde zeitgesteuert: Rundenmusik, kurz vor Schluss ausblenden, dann der in der Einstellung gewählte
        /// Stop-Sound (z. B. Countdown mit Horn) so, dass er genau mit der Spielzeit endet (siehe <see cref="RoundTimer_Tick"/>).
        /// Ohne Stop-Sound läuft die Musik bis zum Ende der Spielzeit.
        /// Die Länge der Musikstücke spielt dafür keine Rolle mehr.
        /// </summary>
        private void StartTimedAudio(int totalSeconds, int musicRound)
        {
            _singleMusicPositionAtStart = AudioService.SingleMusicPosition;

            int delay = 0;
            try
            {
                delay = DatabaseService.GetStartDelaySeconds();
            }
            catch
            {
                // ohne lesbare Einstellung startet die Runde sofort
            }

            if (delay <= 0)
            {
                BeginTimedAudio(totalSeconds, musicRound);
                return;
            }

            // erst die Startverzögerung groß herunterzählen, dann Start-Sound/Musik und Spielzeit
            _pendingRoundSeconds = totalSeconds;
            _pendingMusicRound = musicRound;
            _remainingSeconds = totalSeconds;
            UpdateRemainingTime();
            _startDelayRemaining = delay;
            StartDelayText = delay.ToString();
            IsStartDelayRunning = true;
            _startDelayTimer.Start();
        }

        /// <summary>Großer Countdown der Startverzögerung läuft (Overlay in der Hauptansicht).</summary>
        [ObservableProperty]
        private bool isStartDelayRunning;

        [ObservableProperty]
        private string startDelayText = string.Empty;

        private void StartDelayTimer_Tick(object? sender, EventArgs e)
        {
            _startDelayRemaining--;
            if (_startDelayRemaining > 0)
            {
                StartDelayText = _startDelayRemaining.ToString();
                return;
            }

            CancelStartDelay();
            if (State == TournamentState.RoundStarted)
                BeginTimedAudio(_pendingRoundSeconds, _pendingMusicRound);
        }

        private void CancelStartDelay()
        {
            _startDelayTimer.Stop();
            IsStartDelayRunning = false;
            StartDelayText = string.Empty;
        }

        /// <summary>Rundenzeit und Startverzögerung anhalten.</summary>
        private void StopRoundTimers()
        {
            CancelStartDelay();
            _roundTimer.Stop();
        }

        private void BeginTimedAudio(int totalSeconds, int musicRound)
        {
            _stopSoundSeconds = _audioService.GetStopSoundSeconds();

            // Ist die Spielzeit kürzer als der Stop-Sound, läuft stattdessen sofort der Stop-Sound
            if (_stopSoundSeconds > 0 && _stopSoundSeconds >= totalSeconds)
                _audioService.PlayStopSound();
            else
                _audioService.PlayRoundMusic(musicRound);

            StartRoundCountdown(totalSeconds);
        }

        private void StartRoundCountdown(int lengthInSeconds)
        {
            _remainingSeconds = lengthInSeconds;
            UpdateExpectedEnd();
            UpdateRemainingTime();
            _roundTimer.Start();
        }

        private async void RoundTimer_Tick(object? sender, EventArgs e)
        {
            if (_remainingSeconds > 0)
            {
                _remainingSeconds--;
                UpdateRemainingTime();

                // Musik kurz vorher ausblenden, dann den Stop-Sound so starten, dass er mit der Spielzeit endet
                // (ohne Stop-Sound wird die Musik zum Ende hin ausgeblendet)
                if (_remainingSeconds > 0)
                {
                    // eine Sekunde Luft, damit das Ausblenden sicher fertig ist, bevor der Stop-Sound startet
                    if (_remainingSeconds == _stopSoundSeconds + FadeOutSeconds + 1)
                    {
                        try
                        {
                            await _audioService.FadeOutAndStop(FadeOutSeconds * 1000);
                        }
                        catch
                        {
                            // Runde wurde während des Ausblendens gestoppt – nichts weiter zu tun
                        }
                    }
                    else if (_stopSoundSeconds > 0 && _remainingSeconds == _stopSoundSeconds && State == TournamentState.RoundStarted)
                    {
                        _audioService.PlayStopSound();
                    }
                }
            }
            else if (_remainingSeconds == 0)
            {
                _remainingSeconds--;
                StopRoundTimers();

                if (State != TournamentState.RoundStarted)
                    return;

                // Spielzeit vorbei: der Stop-Sound endet genau jetzt, es wird nichts weiter abgespielt

                State = TournamentState.RoundFinished;
                if (IsPlayoff)
                {
                    InfoMessage = "Stechrunde beendet. Bitte Spielpunkte eintragen.";
                    CheckPlayoffRoundComplete();
                }
                else
                {
                    InfoMessage = "Runde beendet. Bitte Gewinner festlegen.";
                }
            }
        }

        private void UpdateRemainingTime() =>
            RemainingTimeText = TimeSpan.FromSeconds(Math.Max(0, _remainingSeconds)).ToString(@"mm\:ss");

        // ---------------------------------------------------------------- Ergebnisse

        private void OnResultRequested(CourtViewModel court, MatchResult result)
        {
            if (court.Match == null || court.Result == result)
                return;

            // new draw was created but round was not started, first round needs to start
            if (State == TournamentState.DrawDone)
            {
                _dialog.ShowWarning("Es wurde noch keine Runde für die Auslosung gestartet!\n\n" +
                                    "Bevor die Gewinner festgelegt werden können, muss zunächst die Runde gestartet werden!",
                                    "Zuerst die Runde starten");
                return;
            }

            try
            {
                _tournamentService.SetResult(ActRoundId, court.CourtNumber, court.Match, result);
                court.Result = result;
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Ergebnis konnte nicht gespeichert werden: " + ex.Message);
            }
        }

        // ---------------------------------------------------------------- Admin

        [RelayCommand]
        private void OpenAdmin() => _windows.ShowAdmin(OnTournamentCreated, OnDataDeleted);

        /// <summary>Nach „Daten löschen“ in der Einstellung: laufende Runde/Musik beenden und die Ansicht leeren.</summary>
        private void OnDataDeleted()
        {
            StopRoundTimers();
            _audioService.StopAudio();

            IsPlayoff = false;
            _playoffMatches = new List<PlayoffMatch>();
            _playoffRound = 0;

            ActRoundId = 0;
            DisplayedRound = 0;
            TotalRounds = 0;
            _courtCount = RoundPlanner.DefaultCourts;
            RemainingTimeText = "00:00";
            ShowCourts();
            State = TournamentState.NoTournament;
            InfoMessage = "Alle Daten gelöscht. Bitte in der Einstellung Spieler anlegen und ein neues Turnier erstellen.";
        }

        /// <summary>Icon-Knopf in der Kopfleiste (F1): Übersicht der Turnierregeln.</summary>
        [RelayCommand]
        private void OpenRules() => _windows.ShowRules();

        private void OnTournamentCreated(int numberOfRounds, int minutesPerRound)
        {
            StopRoundTimers();
            _audioService.StopAudio();

            IsPlayoff = false;
            _playoffMatches = new List<PlayoffMatch>();
            _playoffRound = 0;

            ActRoundId = 0;
            DisplayedRound = 0;
            TotalRounds = numberOfRounds;
            MinutesPerRound = minutesPerRound;
            var created = _tournamentService.LoadCurrentTournament();
            _pauseMinutes = created.PauseMinutes ?? DefaultPauseMinutes;
            _courtCount = created.Courts;
            RemainingTimeText = "00:00";
            ShowCourts();
            State = TournamentState.TournamentCreated;
            InfoMessage = "Neues Turnier erstellt! Bitte Auslosung vornehmen!";

            if (_tournamentService.LastBackupPath != null)
                InfoMessage += $" Das bisherige Turnier ist gesichert: Backups\\{System.IO.Path.GetFileName(_tournamentService.LastBackupPath)}";
        }

        // ---------------------------------------------------------------- Stechen um die Plätze 1–3

        /// <summary>
        /// „Punktestand“: öffnet die Punktetabelle. Dort gibt es den Knopf „Plätze ausspielen“ (bzw. während des
        /// Stechens „Plätze anzeigen“), der nach dem Schließen das Stechen startet bzw. fortsetzt.
        /// </summary>
        [RelayCommand]
        private void OpenPoints()
        {
            if (_windows.ShowPointList(PlayoffButtonText, CanPlayoff()) && CanPlayoff())
                Playoff();
        }

        private bool CanPlayoff() => State is TournamentState.TournamentCreated or TournamentState.DrawDone or TournamentState.RoundFinished;

        /// <summary>
        /// „Plätze ausspielen“: ermittelt Punktgleiche auf den Plätzen 1–3 und startet das Stechen (immer Doppel).
        /// Läuft bereits ein Stechen, geht es zur nächsten Stechrunde bzw. zeigt die Plätze.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanPlayoff))]
        private void Playoff()
        {
            if (IsPlayoff)
            {
                if (!TryAdvancePlayoffRound())
                    ShowPodium();
                return;
            }

            if (ActRoundId == 0)
            {
                _dialog.ShowWarning("Es wurde noch keine Runde gespielt.", "Plätze ausspielen");
                return;
            }

            if (_tournamentService.GetOpenMatchesCount(ActRoundId) > 0)
            {
                _dialog.ShowWarning("Bitte zuerst alle Gewinner der letzten Runde festlegen!", "Gewinner festlegen");
                return;
            }

            if (State == TournamentState.DrawDone &&
                !_dialog.Confirm("Die aktuelle Auslosung wurde noch nicht gestartet und wird verworfen.\n\nTrotzdem die Plätze ausspielen?",
                                 "Plätze ausspielen", MessageBoxImage.Warning))
                return;

            try
            {
                PlayoffPreview preview = _tournamentService.PreparePlayoff();

                if (!preview.HasTies)
                {
                    InfoMessage = "Die Plätze 1–3 stehen fest – kein Stechen nötig.";
                    ShowPodium();
                    return;
                }

                if (preview.Matches.Count == 0)
                {
                    _dialog.ShowWarning("Für ein Stechen im Doppel gibt es zu wenige weitere Spieler als Partner.\n\n" +
                                        "Die punktgleichen Spieler teilen sich ihre Plätze.", "Plätze ausspielen");
                    ShowPodium();
                    return;
                }

                int? minutes = _windows.ShowPlayoffStart(preview, DefaultPlayoffMinutes);
                if (minutes == null)
                    return;

                _tournamentService.SavePlayoff(preview.Matches, minutes.Value);
                EnterPlayoff(_tournamentService.LoadPlayoff());
                InfoMessage = "Stechen um die Plätze erstellt! Bitte Stechrunde starten.";
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Stechen konnte nicht erstellt werden: " + ex.Message);
            }
        }

        /// <summary>Stechen anzeigen: erste Runde mit offenen Spielen, sonst die letzte Runde.</summary>
        private void EnterPlayoff(PlayoffSnapshot playoff)
        {
            StopRoundTimers();
            RemainingTimeText = "00:00";

            _playoffMatches = playoff.Matches;
            PlayoffRounds = _playoffMatches.Max(m => m.Round);
            PlayoffMinutes = playoff.Minutes > 0 ? playoff.Minutes : DefaultPlayoffMinutes;
            IsPlayoff = true;

            int round = _playoffMatches.Where(m => !m.IsFinished).Select(m => m.Round).DefaultIfEmpty(PlayoffRounds).Min();
            ShowPlayoffRound(round);

            // bereits gestartete Runde (z. B. nach Neustart): nur noch Spielpunkte eintragen
            State = playoff.StartedRounds.Contains(round) ? TournamentState.RoundFinished : TournamentState.DrawDone;
        }

        /// <summary>Stechen verwerfen und wieder die letzte normale Runde anzeigen.</summary>
        private void LeavePlayoff()
        {
            _tournamentService.DiscardPlayoff();

            IsPlayoff = false;
            _playoffMatches = new List<PlayoffMatch>();

            TournamentSnapshot snapshot = _tournamentService.LoadCurrentTournament();
            ShowCourts(snapshot.Matches, snapshot.SkippedPlayers);
            DisplayedRound = ActRoundId;
            RemainingTimeText = "00:00";
            State = ActRoundId > 0 ? TournamentState.RoundFinished : TournamentState.TournamentCreated;
        }

        private void ShowPlayoffRound(int round)
        {
            _playoffRound = round;
            DisplayedRound = round;
            _matches = new List<Matches>();
            _skippedPlayers = new List<Player>();

            var roundMatches = _playoffMatches.Where(m => m.Round == round).OrderBy(m => m.Court).ToList();

            Courts.Clear();
            foreach (var match in roundMatches)
                Courts.Add(new CourtViewModel(match.Court, match, OnPlayoffScoreRequested));

            for (int i = Courts.Count; i < _courtCount; i++)
                Courts.Add(new CourtViewModel(i + 1, (Matches?)null, OnResultRequested));

            // „Aussetzen“: Punktgleiche der in dieser Runde spielenden Gruppen, die gerade kein Spiel haben
            var groupsInRound = roundMatches.Select(m => m.GroupPlace).ToHashSet();
            var playing = roundMatches.SelectMany(ContendersOf).Select(p => p.Id).ToHashSet();

            SkippedPlayers.Clear();
            foreach (var player in _playoffMatches
                         .Where(m => groupsInRound.Contains(m.GroupPlace))
                         .SelectMany(ContendersOf)
                         .Where(p => !playing.Contains(p.Id))
                         .DistinctBy(p => p.Id)
                         .OrderBy(p => p.Name))
                SkippedPlayers.Add(new PlayerSlotViewModel(player, false, null));

            RefreshRetiredPlayers();
        }

        private static IEnumerable<Player> ContendersOf(PlayoffMatch match)
        {
            yield return match.ContenderA;
            if (match.TeamBHasContender)
                yield return match.ContenderB;
        }

        private void StartPlayoffRound()
        {
            try
            {
                _tournamentService.StartPlayoffRound(_playoffRound);
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Stechrunde konnte nicht gestartet werden: " + ex.Message);
                return;
            }

            State = TournamentState.RoundStarted;
            InfoMessage = $"Stechrunde {_playoffRound} gestartet!";

            // Musik wie in den normalen Runden: die Liste läuft nach der letzten gespielten Runde weiter
            StartTimedAudio(PlayoffMinutes * 60, ActRoundId + _playoffRound);
        }

        private void OnPlayoffScoreRequested(CourtViewModel court, string scoreAText, string scoreBText)
        {
            if (court.PlayoffMatch == null)
                return;

            if (State == TournamentState.DrawDone)
            {
                _dialog.ShowWarning("Die Stechrunde wurde noch nicht gestartet!\n\n" +
                                    "Bevor die Spielpunkte eingetragen werden können, muss zunächst die Stechrunde gestartet werden!",
                                    "Zuerst die Stechrunde starten");
                return;
            }

            if (!int.TryParse(scoreAText.Trim(), out int scoreA) || !int.TryParse(scoreBText.Trim(), out int scoreB))
            {
                _dialog.ShowWarning("Bitte für beide Teams die Spielpunkte als ganze Zahl eintragen.", "Spielpunkte");
                return;
            }

            try
            {
                _tournamentService.SetPlayoffScore(court.PlayoffMatch, scoreA, scoreB);
                court.RefreshPlayoffResult();
            }
            catch (ArgumentException ex)
            {
                _dialog.ShowWarning(ex.Message, "Spielpunkte");
                return;
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Spielpunkte konnten nicht gespeichert werden: " + ex.Message);
                return;
            }

            InfoMessage = $"Feld {court.CourtNumber}: {scoreA}:{scoreB} gespeichert.";
            CheckPlayoffRoundComplete();
        }

        private bool IsPlayoffRoundComplete() =>
            _playoffMatches.Where(m => m.Round == _playoffRound).All(m => m.IsFinished);

        /// <summary>Sind alle Spielpunkte der beendeten Stechrunde eingetragen: nächste Runde anbieten bzw. Plätze zeigen.</summary>
        private void CheckPlayoffRoundComplete()
        {
            if (!IsPlayoff || State != TournamentState.RoundFinished || !IsPlayoffRoundComplete())
                return;

            if (TryAdvancePlayoffRound())
                return;

            if (_playoffRound >= PlayoffRounds)
            {
                InfoMessage = "Stechen beendet – die Plätze sind ausgespielt.";
                ShowPodium();
            }
        }

        /// <summary>Fragt nach der nächsten Stechrunde, wenn die aktuelle vollständig ist. Liefert true, wenn gewechselt wurde.</summary>
        private bool TryAdvancePlayoffRound()
        {
            if (State != TournamentState.RoundFinished || _playoffRound >= PlayoffRounds || !IsPlayoffRoundComplete())
                return false;

            if (!_dialog.AskYesNo($"Alle Spielpunkte der Stechrunde {_playoffRound} sind eingetragen.\n\n" +
                                  $"Weiter zur Stechrunde {_playoffRound + 1}?", "Stechen"))
                return false;

            ShowPlayoffRound(_playoffRound + 1);
            State = TournamentState.DrawDone;
            InfoMessage = $"Stechrunde {_playoffRound} von {PlayoffRounds} – bitte starten.";
            return true;
        }

        private void ShowPodium()
        {
            try
            {
                _windows.ShowPodium(_tournamentService.GetPodium());
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Plätze konnten nicht ermittelt werden: " + ex.Message);
            }
        }

        // ---------------------------------------------------------------- Anzeige

        /// <summary>Felder und Aussetzer anzeigen; leere Felder füllen bis mindestens 4 (vorher showPlayerNames/clearMatches).</summary>
        /// <param name="skipsPending">
        /// Auslosung noch nicht gestartet: Die angezeigten Aussetzer stehen noch nicht im Protokoll und werden mitgezählt,
        /// damit die Zahl hinter dem Namen beim Start gleich bleibt.
        /// </param>
        private void ShowCourts(List<Matches>? matches = null, List<Player>? skippedPlayers = null, bool skipsPending = false)
        {
            _matches = matches ?? new List<Matches>();
            _skippedPlayers = skippedPlayers ?? new List<Player>();

            var retiredIds = RefreshRetiredPlayers();
            var skipCounts = LoadSkipCounts(skipsPending);

            Courts.Clear();
            int courtCount = Math.Max(_courtCount, _matches.Count);
            for (int i = 0; i < courtCount; i++)
            {
                var match = i < _matches.Count ? _matches[i] : null;
                Courts.Add(new CourtViewModel(i + 1, match, OnResultRequested, RetirePlayer, retiredIds, skipCounts));
            }

            SkippedPlayers.Clear();
            foreach (var player in _skippedPlayers)
                SkippedPlayers.Add(new PlayerSlotViewModel(player, false, RetirePlayer, skipCounts?.GetValueOrDefault(player.Id)));
        }

        /// <summary>Wie oft jeder Spieler schon ausgesetzt hat; null, wenn kein Turnier läuft.</summary>
        private Dictionary<int, int>? LoadSkipCounts(bool skipsPending)
        {
            if (_matches.Count == 0 && _skippedPlayers.Count == 0)
                return null;

            Dictionary<int, int> counts;
            try
            {
                counts = _tournamentService.GetSkipCounts();
            }
            catch
            {
                // z. B. noch keine Datenbank: dann ohne Zahlen anzeigen
                return null;
            }

            if (skipsPending)
                foreach (var player in _skippedPlayers)
                    counts[player.Id] = counts.GetValueOrDefault(player.Id) + 1;

            return counts;
        }

        // ---------------------------------------------------------------- Ausscheiden

        /// <summary>Liste der Ausgeschiedenen neu laden; liefert ihre Ids.</summary>
        private HashSet<int> RefreshRetiredPlayers()
        {
            RetiredPlayers.Clear();

            try
            {
                var retired = _tournamentService.GetRetiredPlayers();
                foreach (var player in retired)
                    RetiredPlayers.Add(new PlayerSlotViewModel(player, true, ReactivatePlayer));

                return retired.Select(p => p.Id).ToHashSet();
            }
            catch
            {
                // z. B. noch keine Datenbank / Tabelle: dann gibt es auch keine Ausgeschiedenen
                return new HashSet<int>();
            }
        }

        /// <summary>Knopf am Namen: Spieler scheidet aus dem laufenden Turnier aus.</summary>
        private void RetirePlayer(Player player)
        {
            if (IsPlayoff)
                return;

            bool onCourt = _matches.Any(m => PlayersOf(m).Any(p => p.Id == player.Id));
            bool roundOpen = State == TournamentState.RoundStarted
                             || (ActRoundId > 0 && State != TournamentState.DrawDone && _tournamentService.GetOpenMatchesCount(ActRoundId) > 0);

            string consequence = State == TournamentState.DrawDone
                ? "Die Auslosung wird danach neu erstellt."
                : onCourt && roundOpen
                    ? "Die laufende Runde bleibt, wie sie ist: Das Ergebnis dieses Feldes muss trotzdem eingetragen werden."
                    : "Ab der nächsten Auslosung ist der Spieler nicht mehr dabei.";

            if (!_dialog.Confirm($"\"{player.Name}\" als ausgeschieden markieren?\n\n" +
                                 "Der Spieler wird nicht mehr ausgelost und erscheint nicht mehr in der Punkteliste. " +
                                 "Seine Punkte bleiben gespeichert.\n\n" + consequence,
                                 "Spieler scheidet aus", MessageBoxImage.Question))
                return;

            try
            {
                _tournamentService.RetirePlayer(player.Id);
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Spieler konnte nicht als ausgeschieden markiert werden: " + ex.Message);
                return;
            }

            AfterPlayerListChanged($"{player.Name} ist ausgeschieden.", player.Id);
        }

        /// <summary>Knopf in der Liste „Ausgeschieden“: Spieler spielt wieder mit.</summary>
        private void ReactivatePlayer(Player player)
        {
            if (IsPlayoff)
            {
                _dialog.ShowWarning("Während des Stechens um die Plätze kann niemand wieder einsteigen.", "Spieler wieder aktivieren");
                return;
            }

            if (!_dialog.Confirm($"\"{player.Name}\" wieder mitspielen lassen?\n\n" +
                                 "Der Spieler wird ab der nächsten Auslosung wieder berücksichtigt.",
                                 "Spieler wieder aktivieren", MessageBoxImage.Question))
                return;

            try
            {
                _tournamentService.ReactivatePlayer(player.Id);
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Spieler konnte nicht wieder aktiviert werden: " + ex.Message);
                return;
            }

            AfterPlayerListChanged($"{player.Name} spielt wieder mit.", null);
        }

        /// <summary>Nach Ausscheiden/Wiedereinstieg: eine noch nicht gestartete Auslosung neu erstellen, sonst nur die Anzeige auffrischen.</summary>
        private void AfterPlayerListChanged(string message, int? retiredPlayerId)
        {
            if (State == TournamentState.DrawDone)
            {
                InfoMessage = CreateDraw()
                    ? message + " Neu ausgelost! " + DateTime.Now.ToString("HH:mm:ss")
                    : message;
                return;
            }

            // wer gerade aussetzt und ausscheidet, verschwindet aus der Aussetzer-Liste
            var skippedNow = retiredPlayerId == null
                ? _skippedPlayers
                : _skippedPlayers.Where(p => p.Id != retiredPlayerId).ToList();

            ShowCourts(_matches, skippedNow);
            InfoMessage = message;
        }

        /// <summary>
        /// Nach dem Speichern in der Spieler-Tabelle: eine nicht mehr passende Auslosung neu erstellen und
        /// die Listen „Aussetzen“ und „Ausgeschieden“ auffrischen.
        /// </summary>
        private void OnPlayersChanged()
        {
            // geänderte Spielerdaten gingen beim Zurücknehmen eines Starts verloren
            _tournamentService.InvalidateUndo();
            UndoStartCommand.NotifyCanExecuteChanged();

            if (State == TournamentState.NoTournament)
                return;

            if (IsPlayoff)
            {
                RefreshRetiredPlayers();
                return;
            }

            try
            {
                if (State == TournamentState.DrawDone)
                {
                    if (!_tournamentService.IsDrawCurrent(_matches, _skippedPlayers) && CreateDraw())
                        InfoMessage = "Spielerliste geändert – neu ausgelost! " + DateTime.Now.ToString("HH:mm:ss");
                    else
                        ShowCourts(_matches, _skippedPlayers, skipsPending: true);
                    return;
                }

                // Aussetzer, die inzwischen deaktiviert sind, gehören zu „Ausgeschieden“
                var active = _tournamentService.GetActivePlayerIds();
                ShowCourts(_matches, _skippedPlayers.Where(p => active.Contains(p.Id)).ToList());
            }
            catch (Exception ex)
            {
                _dialog.ShowError("Anzeige konnte nicht aufgefrischt werden: " + ex.Message);
            }
        }

        private static IEnumerable<Player> PlayersOf(Matches match)
        {
            yield return match.TeamA.PlayerA;
            yield return match.TeamA.PlayerB;
            yield return match.TeamB.PlayerA;
            yield return match.TeamB.PlayerB;
        }
    }
}
