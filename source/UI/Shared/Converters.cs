using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace RevitDevKit.UI.Shared
{
    // BoolToVisibility / InverseBoolToVisibility in Theme.xaml.
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public bool Invert { get; set; }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            (value is bool flag && flag) != Invert ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            (value is Visibility visibility && visibility == Visibility.Visible) != Invert;
    }

    // Compared as text, e.g. (SelectedTabIndex, 2) or (Items.Count, 0). EqualsToVisibility in Theme.xaml.
    public sealed class EqualsToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            string.Equals(System.Convert.ToString(value, CultureInfo.InvariantCulture),
                System.Convert.ToString(parameter, CultureInfo.InvariantCulture), StringComparison.Ordinal)
                ? Visibility.Visible
                : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
