using System.Globalization;
using System.Windows.Data;

namespace TbeTournamentManager.Wpf.Converters
{
    /// <summary>
    /// Skalierungsfaktor für Kopf- und Fußleiste: Das Layout ist für <see cref="DesignWidth"/> x <see cref="DesignHeight"/>
    /// entworfen und wird per LayoutTransform proportional zur Fenstergröße vergrößert bzw. verkleinert.
    /// Werte: [0] = verfügbare Breite, [1] = verfügbare Höhe.
    /// </summary>
    public class UiScaleConverter : IMultiValueConverter
    {
        public double DesignWidth { get; set; } = 1920;
        public double DesignHeight { get; set; } = 1080;
        public double MinScale { get; set; } = 0.55;
        public double MaxScale { get; set; } = 3.0;

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            double width = values.Length > 0 && values[0] is double w && w > 0 ? w : DesignWidth;
            double height = values.Length > 1 && values[1] is double h && h > 0 ? h : DesignHeight;

            double scale = Math.Min(width / DesignWidth, height / DesignHeight);
            return Math.Clamp(scale, MinScale, MaxScale);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
