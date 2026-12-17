using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using WShapes = System.Windows.Shapes;

namespace Nova;

/// <summary>Значки в виде контуров (рисуются кодом, картинок не нужно). Область 18×18.</summary>
internal static class Icons
{
    public const string Back = "M11,3 L5,9 L11,15";
    public const string Forward = "M7,3 L13,9 L7,15";
    public const string Reload = "M13.5,8 A5.5,5.5 0 1 1 11.6,3.9 M13.6,1.8 V5 H10.4";
    public const string Star = "M9,2 L11.1,6.9 L16.4,7.4 L12.4,10.9 L13.6,16 L9,13.3 L4.4,16 L5.6,10.9 L1.6,7.4 L6.9,6.9 Z";
    public const string Shield = "M9,2 L15,4.5 V9 C15,12.5 12.5,14.8 9,16 C5.5,14.8 3,12.5 3,9 V4.5 Z";
    public const string Key = "M6,11 A3.5,3.5 0 1 1 9.5,7.5 L16,14 M13,11 L15,13";
    public const string Clock = "M9,2.5 A6.5,6.5 0 1 0 9,15.5 A6.5,6.5 0 1 0 9,2.5 M9,5.5 V9 L11.5,10.5";
    public const string Download = "M9,2.5 V11 M5.5,8 L9,11.5 L12.5,8 M3,14.5 H15";
    public const string Gear = "M9,6 A3,3 0 1 0 9,12 A3,3 0 1 0 9,6 M9,1.5 V3.5 M9,14.5 V16.5 M1.5,9 H3.5 M14.5,9 H16.5 M3.7,3.7 L5.1,5.1 M12.9,12.9 L14.3,14.3 M3.7,14.3 L5.1,12.9 M12.9,5.1 L14.3,3.7";
    public const string Plus = "M9,3 V15 M3,9 H15";
    public const string Close = "M4.5,4.5 L13.5,13.5 M13.5,4.5 L4.5,13.5";
    public const string Pin = "M6,2.5 H12 L11,8 L14,11 H4 L7,8 Z M9,11 V16";
    public const string Sidebar = "M2.5,3.5 H15.5 V14.5 H2.5 Z M7,3.5 V14.5";
    public const string Globe = "M9,2 A7,7 0 1 0 9,16 A7,7 0 1 0 9,2 M2,9 H16 M9,2 C6,5 6,13 9,16 M9,2 C12,5 12,13 9,16";
    public const string Doc = "M5,2 H11 L14,5 V16 H5 Z M11,2 V5 H14";
    public const string Pause = "M6.5,3.5 V14.5 M11.5,3.5 V14.5";
    public const string Play = "M5.5,3 L14,9 L5.5,15 Z";
    public const string Menu = "M3,5 H15 M3,9 H15 M3,13 H15";
}

internal static class Ui
{
    public static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public static Brush B(string key) => (Brush)Application.Current.Resources[key];

    public static TextBlock Text(string text, double size = 13, string brush = "Text", FontWeight? weight = null, Thickness? margin = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        if (margin.HasValue) block.Margin = margin.Value;
        return block;
    }

    public static WShapes.Path Icon(string data, double size = 15, string brush = "TextSoft", double thickness = 1.5)
    {
        var path = new WShapes.Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = thickness,
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        path.SetResourceReference(WShapes.Shape.StrokeProperty, brush);
        return path;
    }

    /// <summary>Кнопка со значком. Остаётся нажимаемой и на верхней панели окна (там окно можно перетаскивать).</summary>
    public static Button IconButton(string data, string tip, Action click, double size = 15)
    {
        var button = new Button { Content = Icon(data, size), ToolTip = tip };
        button.SetResourceReference(FrameworkElement.StyleProperty, "IconButton");
        button.Click += (_, _) => click();
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    public static Button TextButton(string text, Action click, bool accent = false, double size = 12)
    {
        var button = new Button { Content = text, FontSize = size, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 6, 0) };
        if (accent) button.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>
    /// Плавно меняет фон элемента: key — цвет из темы, null — прозрачный. Кисть всегда своя, общие кисти темы не трогаются.
    /// </summary>
    public static void FadeBackground(Border border, string? key, int milliseconds = 150)
    {
        var current = (border.Background as SolidColorBrush)?.Color ?? Colors.Transparent;
        var target = key == null
            ? Color.FromArgb(0, current.R, current.G, current.B)
            : ((SolidColorBrush)B(key)).Color;

        // Из прозрачного разгоняемся от цвета цели, иначе по пути фон «светлеет»
        if (current.A == 0 && key != null) current = Color.FromArgb(0, target.R, target.G, target.B);

        var own = new SolidColorBrush(current);
        border.Background = own;
        var animation = new ColorAnimation(target, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        Timeline.SetDesiredFrameRate(animation, 60);
        own.BeginAnimation(SolidColorBrush.ColorProperty, animation);
    }

    public static Border Card(UIElement child, Thickness? margin = null)
    {
        var card = new Border
        {
            Padding = new Thickness(13, 11, 13, 11),
            Margin = margin ?? new Thickness(0, 0, 0, 7),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Child = child
        };
        card.SetResourceReference(Border.BackgroundProperty, "Bg2");
        card.SetResourceReference(Border.BorderBrushProperty, "Edge");
        return card;
    }

    // ---------- Форматирование ----------

    public static string FormatBytes(long bytes)
    {
        string[] units = { "Б", "КБ", "МБ", "ГБ", "ТБ" };
        double value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return (unit == 0 ? value.ToString("0", Ru) : value.ToString(value >= 100 ? "0" : "0.0", Ru)) + " " + units[unit];
    }

    public static string FormatSpeed(double bytesPerSecond) => FormatBytes((long)bytesPerSecond) + "/с";

    public static string FormatEta(TimeSpan time)
    {
        if (time.TotalHours >= 1) return $"{(int)time.TotalHours} ч {time.Minutes} мин";
        if (time.TotalMinutes >= 1) return $"{(int)time.TotalMinutes} мин {time.Seconds} с";
        return $"{Math.Max(1, (int)Math.Ceiling(time.TotalSeconds))} с";
    }
}
