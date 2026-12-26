using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Terminal.Wpf;
using SessionDeck.Core;

namespace SessionDeck.App;

/// <summary>Turns a <see cref="Look"/> into brushes and terminal colors, and offers the controls to choose one.</summary>
internal static class Looks
{
    public static void ApplyToApplication(Look look)
    {
        Application.Current.ThemeMode = look.IsDark ? ThemeMode.Dark : ThemeMode.Light;
        Palette.IsDark = look.IsDark;
        Fill(Application.Current.Resources, look);
    }

    /// <summary>Overrides the application colors inside one element; null goes back to them.</summary>
    public static void ApplyTo(FrameworkElement element, Look? look)
    {
        if (look is null) element.Resources.Clear();
        else Fill(element.Resources, look);
    }

    public static Color ToColor(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static TerminalTheme ToTerminal(Look look) => new()
    {
        DefaultBackground = Bgr(look.Back),
        DefaultForeground = Bgr(look.Text),
        DefaultSelectionBackground = Bgr(look.Selection),
        CursorStyle = CursorStyle.BlinkingBar,
        ColorTable = [.. look.Ansi.Select(Bgr)],
    };

    /// <summary>The same colors as escape sequences: the control does not repaint an open terminal after SetTheme.</summary>
    public static string ToSequence(Look look)
    {
        static string Rgb(uint c) => $"rgb:{c >> 16 & 0xFF:x2}/{c >> 8 & 0xFF:x2}/{c & 0xFF:x2}";
        return string.Concat(look.Ansi.Select((c, i) => $"\x1b]4;{i};{Rgb(c)}\x1b\\")) + $"\x1b]10;{Rgb(look.Text)}\x1b\\\x1b]11;{Rgb(look.Back)}\x1b\\";
    }

    public static void FillMenu(ItemsControl menu, Deck deck, ChatViewModel chat)
    {
        menu.Items.Clear();
        Add("Same as the app", null);
        menu.Items.Add(new Separator());
        foreach (var look in Look.All) Add(look.Name, look);

        void Add(string text, Look? look)
        {
            var item = new MenuItem { Header = new TextBlock { Text = text }, IsChecked = chat.Entry.Theme == look?.Id };
            if (look is not null)
                item.Icon = new Border
                {
                    Width = 16, Height = 16, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(2),
                    Background = Brush(look.Back), BorderBrush = Brush(look.Accent),
                };
            item.Click += (_, _) => deck.SetTheme(chat, look?.Id);
            menu.Items.Add(item);
        }
    }

    public static Panel Picker(string? current, Action<string> chosen)
    {
        var panel = new UniformGrid { Columns = 4, Margin = new Thickness(-4, 6, -4, 0) };
        foreach (var look in Look.All)
        {
            var option = new RadioButton { GroupName = "Theme", IsChecked = Look.Find(current) == look, Template = Card(look), MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(4), Cursor = System.Windows.Input.Cursors.Hand };
            AutomationProperties.SetName(option, look.Name);
            option.Checked += (_, _) => chosen(look.Id);
            panel.Children.Add(option);
        }
        return panel;
    }

    private static ControlTemplate Card(Look look)
    {
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetValue(TextBlock.TextProperty, look.Name);
        name.SetValue(TextBlock.ForegroundProperty, Brush(look.Ink));
        name.SetValue(TextBlock.FontSizeProperty, 12.0);
        name.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 7, 0, 0));
        var stripe = new FrameworkElementFactory(typeof(Border));
        stripe.SetValue(Border.BackgroundProperty, Brush(look.Accent));
        stripe.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        stripe.SetValue(FrameworkElement.HeightProperty, 4.0);
        stripe.SetValue(FrameworkElement.WidthProperty, 26.0);
        stripe.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        var content = new FrameworkElementFactory(typeof(StackPanel));
        content.AppendChild(stripe);
        content.AppendChild(name);
        var card = new FrameworkElementFactory(typeof(Border), "Card");
        card.SetValue(Border.BackgroundProperty, Brush(look.Back));
        card.SetValue(Border.BorderBrushProperty, Brush(look.Line));
        card.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        card.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        card.SetValue(Border.PaddingProperty, new Thickness(9, 10, 9, 8));
        card.AppendChild(content);
        var template = new ControlTemplate(typeof(RadioButton)) { VisualTree = card };
        template.Triggers.Add(new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true, Setters = { new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Accent"), "Card") } });
        return template;
    }

    private static void Fill(ResourceDictionary target, Look look)
    {
        (string Key, uint Color)[] colors =
        [
            ("Back", look.Back), ("Side", look.Side), ("Raised", look.Raised), ("Hover", look.Hover), ("Chosen", look.Chosen), ("Line", look.Line),
            ("Ink", look.Ink), ("Ink2", look.Ink2), ("Ink3", look.Ink3), ("Accent", look.Accent), ("Focus", look.Focus),
            ("Badge", look.Badge), ("BadgeInk", look.BadgeInk), ("Warning", look.Warning),
        ];
        foreach (var (key, color) in colors) target[key] = Brush(color);
    }

    private static SolidColorBrush Brush(uint rgb)
    {
        var brush = new SolidColorBrush(ToColor(rgb));
        brush.Freeze();
        return brush;
    }

    private static uint Bgr(uint rgb) => (rgb & 0xFF) << 16 | rgb & 0xFF00 | rgb >> 16;
}
