using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Nova;

/// <summary>Небольшое окно-вопрос в стиле Nova (вместо серого системного MessageBox).</summary>
internal sealed class ConfirmWindow : Window
{
    private ConfirmWindow(string title, string message, string yes, string? no)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 450;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        SetResourceReference(ForegroundProperty, "Text");

        var card = new Border { Margin = new Thickness(18), Padding = new Thickness(26, 22, 26, 20), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16) };
        card.SetResourceReference(Border.BackgroundProperty, "Bg1");
        card.SetResourceReference(Border.BorderBrushProperty, "EdgeStrong");
        card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black };

        var stack = new StackPanel();
        stack.Children.Add(Ui.Text(title, 19, "Text", FontWeights.SemiBold));
        var text = Ui.Text(message, 13, "TextSoft", null, new Thickness(0, 8, 0, 0));
        text.TextWrapping = TextWrapping.Wrap;
        stack.Children.Add(text);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        if (no != null)
        {
            var cancel = Ui.TextButton(no, () => DialogResult = false, size: 13);
            cancel.Padding = new Thickness(20, 9, 20, 9);
            buttons.Children.Add(cancel);
        }
        var ok = Ui.TextButton(yes, () => DialogResult = true, accent: true, size: 13);
        ok.Padding = new Thickness(24, 9, 24, 9);
        ok.Margin = new Thickness(0);
        buttons.Children.Add(ok);
        stack.Children.Add(buttons);

        card.Child = stack;
        Content = card;

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button) DragMove();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) DialogResult = false;
        };
        Opacity = 0;
        Loaded += (_, _) => BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
    }

    public static bool Ask(Window? owner, string title, string message, string yes = "Да", string? no = "Отмена")
    {
        var window = new ConfirmWindow(title, message, yes, no);
        if (owner is { IsVisible: true })
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        return window.ShowDialog() == true;
    }
}
