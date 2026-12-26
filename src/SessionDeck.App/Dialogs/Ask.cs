using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SessionDeck.App.Dialogs;

internal static class Ask
{
    public static bool Confirm(Window owner, string title, string text, string action) => Show(owner, title, text, action, true);
    public static void Tell(Window owner, string title, string text) => Show(owner, title, text, "OK", false);

    /// <summary>Dialog window with the common look of the application.</summary>
    public static Window Frame(Window? owner, string title, UIElement content, double width) => new()
    {
        Title = title, Owner = owner, Content = content, Width = width, SizeToContent = SizeToContent.Height,
        ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Background = (Brush)Application.Current.FindResource("Side"), Foreground = (Brush)Application.Current.FindResource("Ink"),
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 13, UseLayoutRounding = true,
    };

    private static bool Show(Window owner, string title, string text, string action, bool cancel)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        var ok = new Button { Content = action, Padding = new Thickness(16, 6, 16, 6), IsDefault = !cancel };
        if (cancel) buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, IsDefault = true, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) });
        buttons.Children.Add(ok);
        var panel = new StackPanel
        {
            Margin = new Thickness(22, 18, 22, 20),
            Children =
            {
                new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = text, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.FindResource("Ink2") },
                buttons,
            },
        };
        var window = Frame(owner.IsVisible ? owner : null, "SessionDeck", panel, 440);
        ok.Click += (_, _) => window.DialogResult = true;
        return window.ShowDialog() == true;
    }
}
