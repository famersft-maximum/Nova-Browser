using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Nova;

// Меню с тремя полосками: загрузки, история, пароли, закладки и настройки (внутри браузера, не папка в Windows).
public sealed partial class NovaWindow
{
    private Popup? _menu;

    private void ToggleMenu()
    {
        if (_menu is { IsOpen: true })
        {
            CloseMenu();
            return;
        }
        if (_menuButton == null) return;

        var list = new StackPanel { Margin = new Thickness(7) };

        void Item(string icon, string text, string hint, Action action)
        {
            var row = new Border { Height = 40, CornerRadius = new CornerRadius(11), Padding = new Thickness(11, 0, 12, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var glyph = Ui.Icon(icon, 16, "TextSoft", 1.5);
            glyph.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(glyph);

            var label = Ui.Text(text, 13.5, "Text", FontWeights.Medium);
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);

            if (hint.Length > 0)
            {
                var shortcut = Ui.Text(hint, 11.5, "TextMuted");
                shortcut.VerticalAlignment = VerticalAlignment.Center;
                shortcut.Margin = new Thickness(18, 0, 0, 0);
                Grid.SetColumn(shortcut, 2);
                grid.Children.Add(shortcut);
            }

            row.Child = grid;
            row.MouseEnter += (_, _) => Ui.FadeBackground(row, "Bg3", 110);
            row.MouseLeave += (_, _) => Ui.FadeBackground(row, null, 160);
            row.MouseLeftButtonUp += (_, _) =>
            {
                CloseMenu();
                action();
            };
            list.Children.Add(row);
        }

        Item(Icons.Download, "Загрузки", "Ctrl+J", () => OpenPanel("downloads"));
        Item(Icons.Clock, "История", "Ctrl+H", () => OpenPanel("history"));
        Item(Icons.Key, "Пароли", "", () => OpenPanel("passwords"));
        Item(Icons.Star, "Закладки", "", () => OpenPanel("bookmarks"));

        var line = new Border { Height = 1, Margin = new Thickness(8, 5, 8, 5) };
        line.SetResourceReference(Border.BackgroundProperty, "Edge");
        list.Children.Add(line);

        Item(Icons.Gear, "Настройки", "", () => OpenPanel("settings"));

        var scale = new ScaleTransform(0.94, 0.94);
        var card = new Border
        {
            MinWidth = 240,
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            Child = list,
            Margin = new Thickness(14, 6, 14, 16),
            RenderTransform = scale,
            RenderTransformOrigin = new Point(1, 0),
            Opacity = 0,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Opacity = 0.5, Color = Colors.Black }
        };
        card.SetResourceReference(Border.BackgroundProperty, "Bg2");
        card.SetResourceReference(Border.BorderBrushProperty, "EdgeStrong");

        _menu = new Popup
        {
            Child = card,
            PlacementTarget = _menuButton,
            Placement = PlacementMode.Custom,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.None,
            // Правый край меню совпадает с правым краем кнопки
            CustomPopupPlacementCallback = (popup, target, _) => new[]
            {
                new CustomPopupPlacement(new Point(target.Width - popup.Width + 14, target.Height - 6), PopupPrimaryAxis.None)
            }
        };
        _menu.Opened += (_, _) =>
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var grow = new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease };
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
            Timeline.SetDesiredFrameRate(grow, 60);
            Timeline.SetDesiredFrameRate(fade, 60);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            card.BeginAnimation(OpacityProperty, fade);
        };
        _menu.IsOpen = true;
    }

    private void CloseMenu()
    {
        if (_menu is { IsOpen: true }) _menu.IsOpen = false;
    }
}
