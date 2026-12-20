using System.Globalization;
using System.Windows.Data;

namespace TbeTournamentManager.Wpf.Converters
{
    /// <summary>
    /// Breite eines Balkens als Anteil der verfügbaren Breite.
    /// Werte: [0] = Anteil (0–1), [1] = verfügbare Breite.
    /// </summary>
    public class ShareWidthConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length < 2 || values[0] is not double share || values[1] is not double width
                || double.IsNaN(width) || width <= 0)
            {
                return 0d;
            }

            return Math.Clamp(share, 0, 1) * width;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
