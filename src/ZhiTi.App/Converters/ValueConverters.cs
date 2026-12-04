using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace ZhiTi.App.Converters;

/// <summary>布尔值转控件可见性（true -> Visible，false -> Collapsed）。</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility.Visible;
}

/// <summary>非空对象转控件可见性（非 null -> Visible，null -> Collapsed）。</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is not null ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>将字号数值格式化为“32 pt”文本用于界面展示。</summary>
public sealed class DoubleToIntStringConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is double d ? $"{Math.Round(d):0} pt" : "32 pt";

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
