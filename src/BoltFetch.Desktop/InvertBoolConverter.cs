using System.Globalization;
using System.Windows.Data;

namespace BoltFetch.Desktop;

/// <summary>RadioButton çifti için bool tersleme.</summary>
public sealed class InvertBoolConverter : IValueConverter
{
    public static InvertBoolConverter Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is false;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is false;
}
