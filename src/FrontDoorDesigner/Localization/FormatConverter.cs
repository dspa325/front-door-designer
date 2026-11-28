using System;
using System.Globalization;
using System.Linq;
using System.Windows.Data;

namespace FrontDoorDesigner.Localization;

/// <summary>Текст по шаблону на выбранном языке: первая привязка — шаблон из <see cref="Strings"/> («{0:0.0} мм» / «{0:0.0} mm»),
/// остальные — значения. Через MultiBinding: при смене языка меняется шаблон — и текст пересобирается сам.</summary>
public sealed class FormatConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length > 0 && values[0] is string format && values.Skip(1).All(v => v is not null && v != System.Windows.DependencyProperty.UnsetValue)
            ? string.Format(Strings.Instance.Culture, format, values.Skip(1).ToArray())
            : "";

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
