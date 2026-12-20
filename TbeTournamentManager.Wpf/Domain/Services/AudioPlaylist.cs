using System.Text.RegularExpressions;

namespace TbeTournamentManager.Wpf.Domain.Services
{
    /// <summary>Eine Audiodatei der Rundenmusik: Dateiname (ohne Ordner) und ob sie genutzt wird.</summary>
    public sealed record AudioTrack(string FileName, bool Enabled);

    /// <summary>
    /// Rundenmusik aus einem frei gewählten Ordner: welche Dateien es gibt, in welcher Reihenfolge sie den Runden
    /// zugeordnet sind und welche Datei eine Runde bekommt. Frei von Datenbank- und UI-Zugriffen.
    /// </summary>
    public static class AudioPlaylist
    {
        public static readonly string[] SupportedExtensions = { ".mp3", ".mp4" };

        /// <summary>Alle mp3/mp4-Dateien des Ordners (nur Dateinamen), natürlich sortiert (2 vor 10).</summary>
        public static List<string> Scan(string? folder)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                return new List<string>();

            return Directory.EnumerateFiles(folder)
                .Where(f => SupportedExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .Select(f => Path.GetFileName(f)!)
                .OrderBy(NaturalKey, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Gespeicherte Reihenfolge mit dem tatsächlichen Ordnerinhalt abgleichen: bekannte Dateien behalten Platz und
        /// Auswahl, fehlende fallen weg, neue kommen ans Ende. Neue Dateien werden nur bei einem frisch gewählten Ordner
        /// (noch keine Zusammenstellung) gleich genutzt; sonst bleiben sie verfügbar, damit eine fertige Reihenfolge
        /// beim Neu-Einlesen nicht durcheinanderkommt. <paramref name="signalFiles"/> (der gewählte Start-/Stop-Sound,
        /// falls er im Ordner liegt) wird dabei nicht als Rundenmusik vorgesehen.
        /// </summary>
        public static List<AudioTrack> Merge(IEnumerable<AudioTrack> saved, IEnumerable<string> filesInFolder,
            IEnumerable<string>? signalFiles = null)
        {
            var signals = new HashSet<string>(signalFiles ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var existing = new HashSet<string>(filesInFolder, StringComparer.OrdinalIgnoreCase);
            var result = new List<AudioTrack>();
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var track in saved)
            {
                if (existing.Contains(track.FileName) && known.Add(track.FileName))
                    result.Add(track);
            }

            bool freshFolder = result.Count == 0;

            foreach (var file in filesInFolder)
            {
                if (known.Add(file))
                    result.Add(new AudioTrack(file, freshFolder && !signals.Contains(file)));
            }

            return result;
        }

        /// <summary>
        /// Datei für eine Runde: Runde 1 bekommt die erste genutzte Datei usw.; gibt es mehr Runden als Dateien,
        /// geht es wieder mit der ersten weiter. Null, wenn keine Datei genutzt wird.
        /// </summary>
        public static string? TrackForRound(IEnumerable<AudioTrack> tracks, int round)
        {
            var enabled = tracks.Where(t => t.Enabled).ToList();
            if (enabled.Count == 0)
                return null;

            int index = ((Math.Max(round, 1) - 1) % enabled.Count);
            return enabled[index].FileName;
        }

        /// <summary>Zahlen im Namen auffüllen, damit „2.mp3“ vor „10.mp3“ einsortiert wird.</summary>
        private static string NaturalKey(string fileName) =>
            Regex.Replace(fileName, @"\d+", m => m.Value.PadLeft(10, '0'));
    }
}
