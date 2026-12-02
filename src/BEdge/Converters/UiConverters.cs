using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using BEdge.Core;

namespace BEdge.Converters
{
    public sealed class BoolToStatusTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool flag = value is bool b && b;
            var spec = parameter as string;
            if (!string.IsNullOrEmpty(spec) && spec.Contains("|"))
            {
                var parts = spec.Split('|');
                return flag ? parts[0] : parts[1];
            }
            return flag ? "Yes" : "—";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class SafetyCheckStatusConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is SafetyCheck sc)
                return sc.Passed ? "Pass" : sc.Blocking ? "Blocked" : "Warning";
            return value?.ToString() ?? "";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class SemanticBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string tone = "Neutral";
            if (value is SafetyCheck sc)
            {
                tone = sc.Passed ? "Good" : sc.Blocking ? "Critical" : "Warning";
            }
            else if (value is bool b)
            {
                tone = b ? "Good" : "Warning";
            }
            else if (value != null)
            {
                var s = value.ToString();
                if (s.Equals("Succeeded", StringComparison.OrdinalIgnoreCase) ||
                    s.Equals("Success", StringComparison.OrdinalIgnoreCase) ||
                    s.Equals("Safe", StringComparison.OrdinalIgnoreCase) ||
                    s.Equals("Good", StringComparison.OrdinalIgnoreCase))
                    tone = "Good";
                else if (s.Equals("Failed", StringComparison.OrdinalIgnoreCase) ||
                         s.Equals("Error", StringComparison.OrdinalIgnoreCase) ||
                         s.Equals("Blocked", StringComparison.OrdinalIgnoreCase) ||
                         s.Equals("Critical", StringComparison.OrdinalIgnoreCase))
                    tone = "Critical";
                else if (s.Equals("Warning", StringComparison.OrdinalIgnoreCase) ||
                         s.Equals("Advanced", StringComparison.OrdinalIgnoreCase))
                    tone = "Warning";
                else
                    tone = "Neutral";
            }

            var role = (parameter as string ?? "fg").ToLowerInvariant();
            var suffix = role == "bg" ? "SurfaceBrush" : role == "border" ? "BorderBrush" : "Brush";
            var key = tone + suffix;
            return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class StringEmptyToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => string.IsNullOrEmpty(value as string) ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class InverseBoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => (value is bool b && b) ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public sealed class ZeroToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            int count = 0;
            if (value is int i) count = i;
            bool invert = string.Equals(parameter as string, "invert", StringComparison.OrdinalIgnoreCase);
            bool isZero = count == 0;
            return (invert ? !isZero : isZero) ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
