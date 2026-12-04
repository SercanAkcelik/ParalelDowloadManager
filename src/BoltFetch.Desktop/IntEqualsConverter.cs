using System.Globalization;
using System.Windows.Data;

namespace BoltFetch.Desktop;

/// <summary>RadioButton grubunu bir int özelliğe bağlar: parametre eşitse işaretli, işaretlenince parametreyi yazar.</summary>
public sealed class IntEqualsConverter : IValueConverter
{
    public static IntEqualsConverter Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int i && int.TryParse(parameter?.ToString(), CultureInfo.InvariantCulture, out var p) && i == p;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true && int.TryParse(parameter?.ToString(), CultureInfo.InvariantCulture, out var p) ? p : Binding.DoNothing;
}
