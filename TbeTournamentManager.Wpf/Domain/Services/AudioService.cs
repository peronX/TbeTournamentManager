using NAudio.Wave;

namespace TbeTournamentManager.Wpf.Domain.Services
{
    /// <summary>
    /// Spielt Rundenmusik sowie den in der Einstellung gewählten Start- und Stop-Sound ab (NAudio). Die Rundenmusik
    /// kommt aus dem gewählten Musikordner; mit der App werden keine Audiodateien ausgeliefert und es gibt keine
    /// fest vorgegebenen Dateinamen.
    /// Fehler werden nicht mehr per MessageBox angezeigt, sondern über <see cref="ErrorOccurred"/> gemeldet.
    /// </summary>
    public class AudioService
    {
        private IWavePlayer? waveOut;
        private AudioFileReader? audioFile;
        private bool isFadingOut = false;

        /// <summary>Spielt gerade die Datei für alle Runden? Dann wird beim Anhalten die Stelle gespeichert.</summary>
        private bool playingSingleMusic;

        public event Action<string>? ErrorOccurred;

        /// <summary>Im Admin gewählter Musikordner, wenn er existiert; sonst null.</summary>
        public static string? AudioFolder
        {
            get
            {
                try
                {
                    string? folder = DatabaseService.GetAudioFolder();
                    return !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder) ? folder : null;
                }
                catch
                {
                    return null;
                }
            }
        }

        /// <summary>Gewählter Stop-Sound (läuft zum Rundenende bzw. beim Stoppen); null = keiner, dann bleibt es still.</summary>
        public static string? StopSoundPath => GetSignalSoundPath(false);

        /// <summary>
        /// Dateinamen des gewählten Start-/Stop-Sounds, sofern sie im Ordner <paramref name="folder"/> liegen –
        /// sie werden dort nicht als Rundenmusik eingeplant.
        /// </summary>
        public static List<string> SignalFileNamesIn(string? folder)
        {
            var names = new List<string>();
            if (string.IsNullOrWhiteSpace(folder))
                return names;

            foreach (var path in new[] { GetSignalSoundPath(true), GetSignalSoundPath(false) })
            {
                if (path != null && string.Equals(Path.GetDirectoryName(path)?.TrimEnd('\\'), folder.TrimEnd('\\'),
                        StringComparison.OrdinalIgnoreCase))
                    names.Add(Path.GetFileName(path));
            }
            return names;
        }

        /// <summary>
        /// In der Einstellung gewählter Start- bzw. Stop-Sound, wenn die Datei vorhanden ist; sonst null (dann kein Ton).
        /// </summary>
        public static string? GetSignalSoundPath(bool startSound)
        {
            try
            {
                var (start, stop) = DatabaseService.GetSignalSounds();
                string? path = startSound ? start : stop;
                return path != null && File.Exists(path) ? path : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Spielt den im Admin gewählten Start-Sound und danach <paramref name="next"/>. Ohne Start-Sound geht es
        /// sofort mit <paramref name="next"/> weiter. Wird vorher gestoppt oder ausgeblendet, folgt nichts mehr.
        /// </summary>
        private void PlayStartSoundThen(Action next)
        {
            StopAudio();

            string? startSound = GetSignalSoundPath(true);
            if (startSound == null)
            {
                next();
                return;
            }

            try
            {
                var player = new WaveOutEvent();
                var file = new AudioFileReader(startSound);
                player.Init(file);

                waveOut = player;
                audioFile = file;

                player.PlaybackStopped += (sender, _) =>
                {
                    // nach Stop/Ausblenden ist der Player nicht mehr der aktuelle → nichts weiter abspielen
                    if (!ReferenceEquals(sender, waveOut))
                        return;

                    waveOut = null;
                    audioFile = null;
                    player.Dispose();
                    file.Dispose();
                    next();
                };

                player.Play();
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke("Start-Sound konnte nicht abgespielt werden: " + ex.Message);
                next();
            }
        }

        /// <summary>Spielt den gewählten Stop-Sound einmal ab (Rundenende bzw. Stoppen). Ohne Stop-Sound bleibt es still.</summary>
        public void PlayStopSound()
        {
            StopAudio();

            if (StopSoundPath is { } filePath)
                PlayFile(filePath);
        }

        /// <summary>Zwischenspeicher der Spieldauern (Pfad + Änderungszeit).</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Path, DateTime Changed), TimeSpan?> DurationCache = new();

        /// <summary>Spieldauer einer beliebigen Audiodatei (null, wenn sie nicht gelesen werden kann).</summary>
        public static TimeSpan? GetDuration(string filePath)
        {
            try
            {
                if (!File.Exists(filePath))
                    return null;

                var key = (filePath, File.GetLastWriteTimeUtc(filePath));
                return DurationCache.GetOrAdd(key, k =>
                {
                    try
                    {
                        using var reader = new AudioFileReader(k.Path);
                        return reader.TotalTime;
                    }
                    catch
                    {
                        return null;
                    }
                });
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Länge des gewählten Stop-Sounds in Sekunden (aufgerundet); 0, wenn keiner gewählt ist.</summary>
        public int GetStopSoundSeconds()
        {
            string? filePath = StopSoundPath;
            var length = filePath == null ? null : GetDuration(filePath);
            return length is { } t ? (int)Math.Ceiling(t.TotalSeconds) : 0;
        }

        /// <summary>Hört eine beliebige Datei an (Admin: Vorhören der Rundenmusik), ohne Folgedatei.</summary>
        public void PlayPreview(string filePath)
        {
            StopAudio();

            try
            {
                if (!File.Exists(filePath))
                {
                    ErrorOccurred?.Invoke("Audiodatei nicht gefunden: " + filePath);
                    return;
                }

                waveOut = new WaveOutEvent();
                audioFile = new AudioFileReader(filePath);
                waveOut.Init(audioFile);
                waveOut.Play();
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke("Audiodatei konnte nicht abgespielt werden: " + ex.Message);
            }
        }

        /// <summary>
        /// Musik einer Runde (nach dem Start-Sound, falls gewählt). Ohne Musikordner oder Datei bleibt es still.
        /// Der Stop-Sound zum Rundenende kommt zeitgesteuert aus dem Hauptfenster.
        /// </summary>
        public void PlayRoundMusic(int roundId) => PlayStartSoundThen(() =>
        {
            if (SingleMusicFile is { } single)
            {
                PlaySingleMusic(single);
                return;
            }

            string? file = ResolveRoundFile(roundId);
            if (file != null)
                PlayPreview(file);
        });

        /// <summary>
        /// Gewählte Datei für alle Runden, wenn dieser Modus eingestellt ist und die Datei existiert; sonst null
        /// (dann gilt „je Runde eine Datei“).
        /// </summary>
        public static string? SingleMusicFile
        {
            get
            {
                try
                {
                    var (single, file, _) = DatabaseService.GetSingleMusic();
                    return single && file != null && File.Exists(file) ? file : null;
                }
                catch
                {
                    return null;
                }
            }
        }

        /// <summary>Stelle in Sekunden, an der die Datei für alle Runden in der nächsten Runde weiterspielt.</summary>
        public static double SingleMusicPosition
        {
            get
            {
                try { return DatabaseService.GetSingleMusic().Position; }
                catch { return 0; }
            }
            set
            {
                try { DatabaseService.SaveSingleMusicPosition(value); }
                catch { /* Stelle nicht gespeichert: dann beginnt die nächste Runde an der alten Stelle */ }
            }
        }

        /// <summary>
        /// Datei für alle Runden an der gespeicherten Stelle fortsetzen; am Dateiende geht es nahtlos von vorn weiter.
        /// Beim Anhalten (Stoppen, Ausblenden) wird die Stelle gespeichert.
        /// </summary>
        private void PlaySingleMusic(string filePath)
        {
            try
            {
                var file = new AudioFileReader(filePath);
                double position = SingleMusicPosition;
                if (position > 0 && position < file.TotalTime.TotalSeconds - 1)
                    file.CurrentTime = TimeSpan.FromSeconds(position);

                waveOut = new WaveOutEvent();
                audioFile = file;
                waveOut.Init(new LoopStream(file));
                playingSingleMusic = true;
                waveOut.Play();
            }
            catch (Exception ex)
            {
                playingSingleMusic = false;
                ErrorOccurred?.Invoke($"{Path.GetFileName(filePath)} konnte nicht abgespielt werden: " + ex.Message);
            }
        }

        /// <summary>Beim Anhalten der Datei für alle Runden die aktuelle Stelle merken.</summary>
        private void RememberSingleMusicPosition(AudioFileReader? file)
        {
            if (!playingSingleMusic || file == null)
                return;

            playingSingleMusic = false;
            try
            {
                SingleMusicPosition = file.CurrentTime.TotalSeconds;
            }
            catch
            {
                // Datei schon geschlossen – Stelle bleibt wie zuletzt gespeichert
            }
        }

        /// <summary>
        /// Musikdatei einer Runde aus dem Musikordner in der im Admin festgelegten Reihenfolge (bei mehr Runden als
        /// Dateien wieder von vorn). Ist nichts eingeplant, laufen alle Musikdateien des Ordners der Reihe nach.
        /// Null, wenn kein Ordner gewählt ist oder er keine Musik enthält.
        /// </summary>
        public static string? ResolveRoundFile(int roundId)
        {
            string? folder = AudioFolder;
            if (folder == null)
                return null;

            try
            {
                var signals = SignalFileNamesIn(folder);
                var tracks = AudioPlaylist.Merge(DatabaseService.LoadAudioTracks(), AudioPlaylist.Scan(folder), signals);
                string? fileName = AudioPlaylist.TrackForRound(tracks, roundId)
                    ?? AudioPlaylist.TrackForRound(tracks.Where(t => !signals.Contains(t.FileName, StringComparer.OrdinalIgnoreCase))
                                                         .Select(t => t with { Enabled = true }), roundId);
                return fileName != null ? Path.Combine(folder, fileName) : null;
            }
            catch
            {
                return null;
            }
        }

        private void PlayFile(string filePath)
        {
            try
            {
                waveOut = new WaveOutEvent();
                audioFile = new AudioFileReader(filePath);
                waveOut.Init(audioFile);
                waveOut.Play();
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke($"{Path.GetFileName(filePath)} konnte nicht abgespielt werden: " + ex.Message);
            }
        }

        public async Task FadeOutAndStop(int fadeDurationMs = 800)
        {
            if (waveOut == null || audioFile == null)
                return;

            if (isFadingOut)
                return;

            isFadingOut = true;

            var player = waveOut;
            var file = audioFile;

            float startVolume = file.Volume;
            int steps = 20;
            int delay = fadeDurationMs / steps;

            for (int i = 0; i < steps; i++)
            {
                // inzwischen gestoppt oder schon etwas anderes gestartet (z. B. der Stop-Sound) → nicht weiter ausblenden
                if (!ReferenceEquals(waveOut, player))
                {
                    isFadingOut = false;
                    return;
                }

                file.Volume = startVolume * (1f - (i / (float)steps));
                await Task.Delay(delay);
            }

            // erst Referenzen lösen, damit PlaybackStopped keine Folgedatei startet – aber nur, wenn sie noch zu
            // diesem Player gehören und nicht schon zu einer neu gestarteten Datei
            if (ReferenceEquals(waveOut, player))
            {
                file.Volume = 0f;
                RememberSingleMusicPosition(file);
                waveOut = null;
                audioFile = null;
                player.Stop();
                player.Dispose();
                file.Dispose();
            }

            isFadingOut = false;
        }

        public void StopAudio()
        {
            try
            {
                var player = waveOut;
                var file = audioFile;
                RememberSingleMusicPosition(file);

                // erst Referenzen lösen, damit PlaybackStopped keine Folgedatei startet
                waveOut = null;
                audioFile = null;

                player?.Stop();
                player?.Dispose();
                file?.Dispose();

                isFadingOut = false; // reset state
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke("Error stopping audio: " + ex.Message);
            }
        }
    }

    /// <summary>Spielt eine Datei endlos: am Ende geht es nahtlos wieder von vorn los (Datei für alle Runden).</summary>
    internal sealed class LoopStream : WaveStream
    {
        private readonly WaveStream _source;

        public LoopStream(WaveStream source) => _source = source;

        public override WaveFormat WaveFormat => _source.WaveFormat;
        public override long Length => _source.Length;

        public override long Position
        {
            get => _source.Position;
            set => _source.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = _source.Read(buffer, offset + total, count - total);
                if (read == 0)
                {
                    if (_source.Length == 0 || _source.Position == 0)
                        break; // leere Datei: nicht endlos versuchen
                    _source.Position = 0;
                }
                total += read;
            }
            return total;
        }
    }
}
