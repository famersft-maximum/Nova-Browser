using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;
using WShapes = System.Windows.Shapes;

namespace Nova;

/// <summary>Вкладка: страница (создаётся при первом открытии) и её строка в боковой панели.</summary>
internal sealed class BrowserTab
{
    public int Id;
    public WebView2? Web;
    public string Title = "Новая вкладка";
    public string Url = "";
    /// <summary>Показывается стартовая страница Nova.</summary>
    public bool IsStart;
    public bool Loading;
    public bool Creating;
    public bool Suspended;
    public bool Closed;
    public bool Hover;
    public string? AdScriptId;
    public string BgState = "";
    public ImageSource? Favicon;
    public DateTime LastActive = DateTime.Now;

    // Строка в боковой панели
    public Border Row = null!;
    public Image FaviconImage = null!;
    public WShapes.Path FallbackIcon = null!;
    public TextBlock TitleText = null!;
    public Button CloseButton = null!;
    public Border LoadBar = null!;
}
