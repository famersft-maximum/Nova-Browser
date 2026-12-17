using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Nova;

/// <summary>
/// Окно для незакреплённой панели вкладок. Страница браузера (WebView2) не даёт рисовать поверх себя обычными элементами,
/// поэтому «парящая» панель, как в Zen, живёт в отдельном прозрачном окне над страницей, и сайт под ней не сдвигается.
/// </summary>
internal sealed class FloatingSidebarWindow : Window
{
    public FloatingSidebarWindow(Window owner)
    {
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        UseLayoutRounding = true;
        Focusable = false;
        Topmost = false;
        Title = "Nova";
        FontFamily = owner.FontFamily;
        SetResourceReference(ForegroundProperty, "Text");
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.MakeNoActivateToolWindow(new WindowInteropHelper(this).Handle);
    }
}
