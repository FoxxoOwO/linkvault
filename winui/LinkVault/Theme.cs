using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Windows.UI.Text;

namespace LinkVault;

/// <summary>
/// Fluent styling helpers. Every colour comes from the WinUI theme resources, so the app follows
/// the system light/dark setting and the user's accent colour instead of a fixed palette.
/// </summary>
public static class Theme
{
    static object? Resource(string key) =>
        Application.Current.Resources.TryGetValue(key, out var value) ? value : null;

    static Color ResourceColor(string key, Color fallback) =>
        Resource(key) is SolidColorBrush brush ? brush.Color : fallback;

    static Style? ResourceStyle(string key) => Resource(key) as Style;

    public static Color Text => ResourceColor("TextFillColorPrimaryBrush", Hex("#1A1A1A"));
    public static Color TextSubtle => ResourceColor("TextFillColorSecondaryBrush", Hex("#5D5D5D"));
    public static Color Muted => ResourceColor("TextFillColorTertiaryBrush", Hex("#8A8A8A"));
    public static Color Bg => ResourceColor("ApplicationPageBackgroundThemeBrush", Hex("#F3F3F3"));
    public static Color Panel => ResourceColor("CardBackgroundFillColorSecondaryBrush", Hex("#EBEBEB"));
    public static Color CardBg => ResourceColor("CardBackgroundFillColorDefaultBrush", Hex("#FBFBFB"));
    public static Color CardHover => ResourceColor("CardBackgroundFillColorSecondaryBrush", Hex("#EBEBEB"));
    public static Color Border => ResourceColor("CardStrokeColorDefaultBrush", Hex("#0F000000"));
    public static Color Track => ResourceColor("ControlFillColorSecondaryBrush", Hex("#0A000000"));
    public static Color Accent => ResourceColor("AccentFillColorDefaultBrush", Hex("#005FB8"));
    public static Color AccentDim => ResourceColor("AccentFillColorSecondaryBrush", Hex("#005FB8"));
    public static Color Good => ResourceColor("SystemFillColorSuccessBrush", Hex("#0F7B0F"));
    public static Color Warn => ResourceColor("SystemFillColorCautionBrush", Hex("#9D5D00"));
    public static Color WarnDim => ResourceColor("SystemFillColorCautionBackgroundBrush", Hex("#FFF4CE"));
    public static Color Error => ResourceColor("SystemFillColorCriticalBrush", Hex("#C42B1C"));
    public static Color ErrorDim => ResourceColor("SystemFillColorCriticalBackgroundBrush", Hex("#FDE7E9"));
    public static Color Purple => ResourceColor("SystemFillColorAttentionBrush", Hex("#8764B8"));

    public static Color Hex(string value)
    {
        var hex = value.TrimStart('#');
        return Color.FromArgb(
            255,
            Convert.ToByte(hex[..2], 16),
            Convert.ToByte(hex[2..4], 16),
            Convert.ToByte(hex[4..6], 16));
    }

    public static SolidColorBrush Brush(Color color) => new(color);
    public static Color AlphaColor(Color color, double factor) =>
        Color.FromArgb((byte)(255 * Math.Clamp(factor, 0, 1)), color.R, color.G, color.B);
    public static SolidColorBrush Alpha(Color color, double factor) => new(AlphaColor(color, factor));

    public const string Mono = "Consolas";

    /// <summary>Maps the layout's font sizes onto the Fluent type ramp (caption 12, body 14, subtitle 16+).</summary>
    static double Ramp(double size) => size switch
    {
        <= 11.6 => 12,
        <= 13.6 => 14,
        <= 15.0 => 16,
        _ => Math.Round(size + 3),
    };

    public static TextBlock Txt(string text, double size = 12.5, Color? color = null,
        FontWeight? weight = null, bool mono = false, bool wrap = false)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = Ramp(size),
            Foreground = Brush(color ?? Text),
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (weight is not null) block.FontWeight = weight.Value;
        if (mono) block.FontFamily = new FontFamily(Mono);
        return block;
    }

    public static Border Card(double radius = 8, double padding = 16)
    {
        return new Border
        {
            Background = Brush(CardBg),
            BorderBrush = Brush(Border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Padding = new Thickness(padding),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
    }

    /// <summary>Fluent "pill" used for status tags.</summary>
    public static Border Chip(string text, Color color)
    {
        return new Border
        {
            Background = Brush(AlphaColor(color, 0.12)),
            BorderBrush = Brush(AlphaColor(color, 0.35)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(10, 2, 10, 2),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = Txt(text, 11.5, color),
        };
    }

    public static Button Button(string text, RoutedEventHandler onClick, bool primary = false,
        bool danger = false, bool ghost = true, string? glyph = null)
    {
        var button = new Button
        {
            Content = glyph is null ? text : $"{glyph}  {text}",
            MinHeight = 32,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        if (primary)
        {
            button.Style = ResourceStyle("AccentButtonStyle");
        }
        else if (danger)
        {
            button.Foreground = Brush(Error);
        }
        button.Click += onClick;
        return button;
    }

    /// <summary>Smaller inline button for dense rows.</summary>
    public static Button SmallButton(Button button)
    {
        button.FontSize = 12;
        button.Padding = new Thickness(10, 3, 10, 3);
        button.MinHeight = 28;
        return button;
    }

    public static ProgressBar Bar(Color color, double height = 6)
    {
        return new ProgressBar
        {
            Minimum = 0,
            Maximum = 1,
            Value = 0,
            Height = height,
            Foreground = Brush(color),
            Background = Brush(Track),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(height / 2),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
    }

    public static StackPanel Row(double spacing = 8, bool horizontal = true)
    {
        return new StackPanel
        {
            Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical,
            Spacing = spacing,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    public static Grid KvRow(string key, string value)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2), ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var keyBlock = Txt(key, 12, Muted);
        var valueBlock = Txt(value, 12, Text, wrap: true, mono: true);
        Grid.SetColumn(valueBlock, 1);
        grid.Children.Add(keyBlock);
        grid.Children.Add(valueBlock);
        return grid;
    }

    public static CheckBox Check(string text, bool isChecked, RoutedEventHandler onClick, bool enabled = true)
    {
        var box = new CheckBox
        {
            Content = text,
            IsChecked = isChecked,
            MinWidth = 0,
            IsEnabled = enabled,
            VerticalAlignment = VerticalAlignment.Center,
        };
        box.Click += onClick;
        return box;
    }

    public static Rectangle Divider() => new()
    {
        Height = 1,
        Fill = Brush(Border),
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Margin = new Thickness(0, 8, 0, 8),
    };

    public static TextBlock SectionTitle(string text, string? subtitle = null)
    {
        var block = Txt(text, 16, Text, FontWeights.SemiBold);
        return block;
    }
}
