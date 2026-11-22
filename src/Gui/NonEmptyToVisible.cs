using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ERConventionChecker.Gui;

/// <summary>Visible for a non-empty string, collapsed otherwise (the group header's count tags).</summary>
sealed class NonEmptyToVisible : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
