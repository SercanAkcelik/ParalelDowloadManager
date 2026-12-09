using System.Globalization;
using System.Windows.Data;

namespace BoltFetch.Desktop;

/// <summary>Menü işareti için tek yönlü eşitlik: değer, parametre olarak verilen enum değerine eşitse true.</summary>
public sealed class EnumEqualsConverter : IValueConverter
{
    public static EnumEqualsConverter Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is not null && parameter is not null && value.Equals(parameter);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
