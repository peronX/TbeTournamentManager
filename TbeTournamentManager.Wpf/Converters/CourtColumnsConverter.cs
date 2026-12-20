using System.Globalization;
using System.Windows.Data;

namespace TbeTournamentManager.Wpf.Converters
{
    /// <summary>
    /// Wählt die Spaltenanzahl für die Spielfelder so, dass die Felder bei der verfügbaren Fläche möglichst groß werden
    /// (z. B. breites Fenster: 4 nebeneinander, eher quadratisches Fenster: 2x2).
    /// Werte: [0] = verfügbare Breite, [1] = verfügbare Höhe, [2] = Anzahl der Felder.
    /// </summary>
    public class CourtColumnsConverter : IMultiValueConverter
    {
        /// <summary>Platzbedarf eines Feldes inkl. Rand (Designgröße der CourtView + Margin).</summary>
        public double ItemWidth { get; set; } = 696;
        public double ItemHeight { get; set; } = 1176;

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            double width = values.Length > 0 && values[0] is double w ? w : 0;
            double height = values.Length > 1 && values[1] is double h ? h : 0;
            int count = values.Length > 2 && values[2] is int c ? c : 4;

            if (count <= 1 || width <= 0 || height <= 0)
                return Math.Max(1, count);

            int bestColumns = count;
            double bestScale = 0;
            for (int columns = 1; columns <= count; columns++)
            {
                int rows = (int)Math.Ceiling(count / (double)columns);
                double scale = Math.Min(width / (columns * ItemWidth), height / (rows * ItemHeight));
                if (scale > bestScale + 0.0001)
                {
                    bestScale = scale;
                    bestColumns = columns;
                }
            }
            return bestColumns;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
