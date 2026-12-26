using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SessionDeck.App.Dialogs;

internal static class GroupDialog
{
    public static (string Name, string Color)? Show(Window owner, string title, string name, string color)
    {
        var box = new TextBox { Text = name, MaxLength = 60, Margin = new Thickness(0, 6, 0, 16) };
        var colors = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var value in Palette.GroupColors)
        {
            var swatch = new RadioButton { Tag = value, IsChecked = value == color, MinWidth = 0, Margin = new Thickness(0, 0, 6, 0), Template = Swatch(value) };
            System.Windows.Automation.AutomationProperties.SetName(swatch, "Color " + value);
            colors.Children.Add(swatch);
        }
        var save = new Button { Content = "Save", IsDefault = true, Padding = new Thickness(16, 6, 16, 6), IsEnabled = name.Length > 0 };
        box.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(box.Text);
        var panel = new StackPanel
        {
            Margin = new Thickness(22, 18, 22, 20),
            Children =
            {
                new TextBlock { Text = "Name" }, box, new TextBlock { Text = "Color" }, colors,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0),
                    Children = { new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) }, save },
                },
            },
        };
        var window = Ask.Frame(owner, title, panel, 380);
        window.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        save.Click += (_, _) => window.DialogResult = true;
        if (window.ShowDialog() != true) return null;
        return (box.Text.Trim(), colors.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? color);
    }

    private static ControlTemplate Swatch(string color)
    {
        var ring = new FrameworkElementFactory(typeof(Border), "Ring");
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        ring.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        ring.SetValue(Border.CornerRadiusProperty, new CornerRadius(15));
        ring.SetValue(Border.PaddingProperty, new Thickness(3));
        ring.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var dot = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));
        dot.SetValue(System.Windows.Shapes.Shape.FillProperty, Palette.Parse(color));
        dot.SetValue(FrameworkElement.WidthProperty, 20.0);
        dot.SetValue(FrameworkElement.HeightProperty, 20.0);
        ring.AppendChild(dot);
        var template = new ControlTemplate(typeof(RadioButton)) { VisualTree = ring };
        template.Triggers.Add(new Trigger
        {
            Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true,
            Setters = { new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Ink"), "Ring") },
        });
        return template;
    }
}
