using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using BuildLedger.Core;
using BuildLedger.Core.Models;

namespace BuildLedger.App.Infrastructure;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }
    public bool UseHidden { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool b = value is true;
        if (Invert) b = !b;
        return b ? Visibility.Visible : UseHidden ? Visibility.Hidden : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is Visibility.Visible) ^ Invert;
}

/// <summary>Visible when the value is not null / not an empty string.</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool has = value switch { null => false, string s => s.Length > 0, _ => true };
        if (Invert) has = !has;
        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Visible when the number is greater than zero (or the parameter).</summary>
public sealed class CountToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double n = value switch { int i => i, long l => l, double d => d, _ => 0 };
        double min = parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var p) ? p : 0;
        bool show = n > min;
        if (Invert) show = !show;
        return show ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>value.ToString() == parameter. ConvertBack returns the parameter when checked (radio buttons).</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter ?? Binding.DoNothing : Binding.DoNothing;
}

public sealed class EqualsToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool eq = string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);
        if (Invert) eq = !eq;
        return eq ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public static class BrushCache
{
    static readonly Dictionary<string, SolidColorBrush> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Color? ParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try { return (Color)ColorConverter.ConvertFromString(hex.Trim()); }
        catch (FormatException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    public static SolidColorBrush? Get(string? hex, double alpha = 1)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var key = alpha >= 1 ? hex : $"{hex}@{alpha:0.00}";
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var b)) return b;
            var c = ParseColor(hex);
            if (c == null) return null;
            var color = c.Value;
            if (alpha < 1) color.A = (byte)(color.A * Math.Clamp(alpha, 0, 1));
            b = new SolidColorBrush(color);
            b.Freeze();
            Cache[key] = b;
            return b;
        }
    }
}

/// <summary>"#RRGGBB" → brush. ConverterParameter = opacity (0..1) for soft backgrounds.
/// When the color is empty, <see cref="FallbackKey"/> names a theme brush to use instead.</summary>
public sealed class HexToBrushConverter : IValueConverter
{
    public string? FallbackKey { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double alpha = parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var a) ? a : 1;
        var b = BrushCache.Get(value as string, alpha);
        if (b != null) return b;
        if (FallbackKey != null && Application.Current?.TryFindResource(FallbackKey) is SolidColorBrush fb)
        {
            if (alpha >= 1) return fb;
            var c = fb.Color;
            c.A = (byte)(c.A * Math.Clamp(alpha, 0, 1));
            var soft = new SolidColorBrush(c);
            soft.Freeze();
            return soft;
        }
        return Brushes.Transparent;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>"#RRGGBB" → Color. ConverterParameter = opacity (0..1).</summary>
public sealed class HexToColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var c = BrushCache.ParseColor(value as string) ?? Colors.Transparent;
        if (parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var a))
            c.A = (byte)Math.Round(c.A * Math.Clamp(a, 0, 1));
        return c;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Entry kind → glyph. Parameter "asset" maps asset kinds instead.</summary>
public sealed class KindGlyphConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var kind = value as string ?? "";
        if (parameter as string == "asset") return AssetKinds.Glyph(kind);
        if (kind == ItemTypes.Project) return "";
        if (kind == "tag") return "";
        if (kind == ItemTypes.BoardNote) return "";
        if (AssetKinds.FromPath("x." + kind) != AssetKinds.Other) return AssetKinds.Glyph(AssetKinds.FromPath("x." + kind));
        return EntryKinds.IsValid(kind) ? EntryKinds.Get(kind).Glyph : AssetKinds.Glyph(kind);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Entry kind → its color brush. Parameter = opacity.</summary>
public sealed class KindBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double alpha = parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var a) ? a : 1;
        var kind = value as string;
        var hex = kind == ItemTypes.Project ? "#2FBF71" : kind == "tag" ? "#22D3EE" : EntryKinds.Get(kind).Color;
        return (object?)BrushCache.Get(hex, alpha) ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class KindNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var info = EntryKinds.Get(value as string);
        return parameter as string == "plural" ? info.Plural : info.Singular;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class StatusBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double alpha = parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var a) ? a : 1;
        return (object?)BrushCache.Get(Statuses.Get(value as string).Color, alpha) ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class StatusNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Statuses.Get(value as string).Name;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Unix ms → "just now", "5 min ago", "yesterday", "Mar 3".</summary>
public sealed class RelativeTimeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Format(value);

    public static string Format(object? value)
    {
        long ms = value switch { long l => l, int i => i, _ => 0 };
        if (ms <= 0) return "";
        var t = Clock.ToLocal(ms);
        var diff = DateTime.Now - t;
        if (diff.TotalSeconds < 45) return "just now";
        if (diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes} min ago";
        if (diff.TotalHours < 24 && t.Date == DateTime.Today) return $"{(int)diff.TotalHours} h ago";
        if (t.Date == DateTime.Today.AddDays(-1)) return "yesterday";
        if (diff.TotalDays < 7) return t.ToString("dddd", CultureInfo.CurrentCulture);
        return t.Year == DateTime.Now.Year ? t.ToString("MMM d", CultureInfo.CurrentCulture) : t.ToString("MMM d, yyyy", CultureInfo.CurrentCulture);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Unix ms → local date/time. Parameter = format (default "yyyy-MM-dd HH:mm").</summary>
public sealed class DateTimeTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        long ms = value switch { long l => l, int i => i, _ => 0 };
        if (ms <= 0) return "";
        return Clock.ToLocal(ms).ToString(parameter as string ?? "yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BytesConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Format(value switch { long l => l, int i => i, _ => 0 });

    public static string Format(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        int u = 0;
        while (size >= 1024 && u < units.Length - 1) { size /= 1024; u++; }
        return u == 0 ? $"{bytes} B" : $"{size:0.#} {units[u]}";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InitialsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var s = (value as string ?? "").Trim();
        if (s.Length == 0) return "?";
        var parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(p => char.IsLetterOrDigit(p[0])).ToList();
        if (parts.Count == 0) return s[..1].ToUpperInvariant();
        if (parts.Count == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
        return (parts[0][..1] + parts[1][..1]).ToUpperInvariant();
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class MultiplyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double v = value switch { double d => d, int i => i, long l => l, _ => 0 };
        double f = parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var p) ? p : 1;
        return v * f;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>(rating) + parameter star index (1..5) → filled or empty star glyph.</summary>
public sealed class StarGlyphConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        int rating = value is int i ? i : 0;
        int index = int.TryParse(parameter?.ToString(), out var p) ? p : 1;
        return rating >= index ? "" : "";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class UpperConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (value?.ToString() ?? "").ToUpperInvariant();
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Returns the first non-null / non-empty value of a MultiBinding.</summary>
public sealed class FirstNonEmptyConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.FirstOrDefault(v => v is string s ? s.Length > 0 : v != null && v != DependencyProperty.UnsetValue) ?? "";

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}

/// <summary>Visible when every value of a MultiBinding is true.</summary>
public sealed class AllTrueToVisibilityConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values.All(v => v is true) ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => [];
}

/// <summary>Visible when the number is zero.</summary>
public sealed class ZeroToVisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double n = value switch { int i => i, long l => l, double d => d, _ => 0 };
        return n == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Tag → its color brush (stored color or a stable color from its name). Parameter = opacity.</summary>
public sealed class TagBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double alpha = parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var a) ? a : 1;
        string? hex = value switch
        {
            Tag t => string.IsNullOrEmpty(t.Color) ? Palette.ForName(t.Name) : t.Color,
            string s when s.StartsWith('#') => s,
            string s => Palette.ForName(s),
            _ => null,
        };
        return (object?)BrushCache.Get(hex, alpha) ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Stamp / naming template → its text with tokens filled in from the current settings (for previews).</summary>
public sealed class TokenPreviewConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var template = value as string ?? (value as StampTemplate)?.Template ?? "";
        var s = BuildLedger.App.Services.AppServices.Settings;
        return BuildLedger.Core.Text.TokenFormatter.Format(template, new BuildLedger.Core.Text.TokenContext
        {
            Now = DateTime.Now, User = s.UserName, Project = "Ashen Crown", Entry = "Kael Varn", Kind = "Character", Counter = 1,
            DateFormat = s.DateFormat, TimeFormat = s.TimeFormat,
        });
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class LowerConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => (value?.ToString() ?? "").ToLower(culture);
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Picks "singular|plural" from the parameter by the bound count.</summary>
public sealed class PluralConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var forms = (parameter as string ?? "").Split('|');
        long n = value switch { int i => i, long l => l, _ => 0 };
        return n == 1 || forms.Length < 2 ? forms[0] : forms[1];
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
