using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using WShapes = System.Windows.Shapes;

namespace Nova;

// Вкладки: создание, переключение, страницы WebView2, история, закладки, пароли, сохранение сессии.
public sealed partial class NovaWindow
{
    private readonly List<BrowserTab> _tabs = new();
    private BrowserTab? _active;
    private int _nextTabId = 1;
    private Task<CoreWebView2Environment>? _environmentTask;
    private bool _profileConfigured;
    private DateTime _lastShortcut = DateTime.MinValue;
    private readonly DispatcherTimer _suspendTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private (string Host, string User, string Password, SavedLogin? Existing)? _pendingSave;

    private readonly Border _savePrompt = new() { Visibility = Visibility.Collapsed, Padding = new Thickness(16, 9, 12, 9), BorderThickness = new Thickness(0, 0, 0, 1) };
    private readonly TextBlock _savePromptText = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 };

    // Скрипт на каждой странице: сохранение и подстановка паролей, горячие клавиши.
    // Страница может отправлять сообщения сама, поэтому приложение им не доверяет: сайт определяется по адресу вкладки.
    private const string PageScript = @"
(function(){
  if (window.top !== window) return;
  var post = function(m){ try { window.chrome.webview.postMessage(m); } catch(e){} };
  var visible = function(el){ var r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0; };
  var passwordFields = function(){ return Array.prototype.slice.call(document.querySelectorAll('input[type=password]')).filter(visible); };
  var userField = function(pw){
    var scope = pw.form || document;
    var list = Array.prototype.slice.call(scope.querySelectorAll('input')).filter(function(i){
      var t = (i.type || 'text').toLowerCase();
      return (t === 'text' || t === 'email' || t === 'tel') && visible(i);
    });
    var found = null;
    list.forEach(function(i){ if (i.compareDocumentPosition(pw) & Node.DOCUMENT_POSITION_FOLLOWING) found = i; });
    return found;
  };
  var capture = function(pw){
    if (!pw || !pw.value) return;
    var u = userField(pw);
    post({ t: 'save', user: u ? u.value : '', pass: pw.value });
  };
  document.addEventListener('submit', function(e){
    var f = e.target;
    var pw = f && f.querySelector ? f.querySelector('input[type=password]') : null;
    if (pw && pw.value) capture(pw);
  }, true);
  document.addEventListener('click', function(e){
    var b = e.target && e.target.closest ? e.target.closest('button,input[type=submit]') : null;
    if (!b) return;
    var pw = (b.form || document).querySelector('input[type=password]');
    if (pw && pw.value) capture(pw);
  }, true);
  document.addEventListener('keydown', function(e){
    if (e.key === 'Enter' && e.target && e.target.type === 'password' && e.target.value) capture(e.target);
    if (!e.isTrusted || !(e.ctrlKey || e.metaKey)) return;
    var k = (e.key || '').toLowerCase();
    if (['t','w','l','d','h','j','b','tab','pageup','pagedown','1','2','3','4','5','6','7','8','9'].indexOf(k) >= 0) {
      e.preventDefault(); e.stopPropagation();
      post({ t: 'key', key: k, shift: !!e.shiftKey });
    }
  }, true);
  var last = 0;
  document.addEventListener('focusin', function(e){
    var t = e.target;
    if (!t || t.tagName !== 'INPUT') return;
    if (Date.now() - last < 1500) return;
    if (t.type === 'password' || passwordFields().length) { last = Date.now(); post({ t: 'need' }); }
  }, true);
  var setValue = function(el, v){
    var setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
    setter.call(el, v);
    el.dispatchEvent(new Event('input', { bubbles: true }));
    el.dispatchEvent(new Event('change', { bubbles: true }));
  };
  window.chrome.webview.addEventListener('message', function(e){
    var d = e.data;
    if (!d || d.t !== 'fill') return;
    var pws = passwordFields();
    if (!pws.length) return;
    var pw = pws[0];
    var u = userField(pw);
    if (u && !u.value) setValue(u, d.user);
    if (!pw.value) setValue(pw, d.pass);
  });
})();";

    // ---------- Запуск и завершение ----------

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var saved = App.Settings.SavedTabs;
        if (App.Settings.RestoreTabs && saved.Count > 0)
        {
            // Вкладки возвращаются «спящими»: страница загружается только когда вкладку открывают, это экономит память
            foreach (var tab in saved) OpenTab(tab.Url, activate: false, title: tab.Title);
            Activate(_tabs[Math.Clamp(App.Settings.SavedActiveTab, 0, _tabs.Count - 1)]);
        }
        else
        {
            OpenTab(null);
        }

        // Если панель не закреплена, она живёт в своём окне поверх страницы и показывается у левого края
        if (!App.Settings.SidebarPinned)
        {
            _sidebarOpen = false;
            MoveCardToFloating();
        }

        _hoverTimer.Start();
        _suspendTimer.Tick += (_, _) => SuspendIdleTabs();
        _suspendTimer.Start();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        try
        {
            var settings = App.Settings;
            settings.SavedTabs.Clear();
            if (settings.RestoreTabs)
            {
                var persistent = _tabs.Where(t => !t.IsStart && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var tab in persistent) settings.SavedTabs.Add(new SavedTab { Url = tab.Url, Title = tab.Title });
                settings.SavedActiveTab = _active != null ? Math.Max(0, persistent.IndexOf(_active)) : 0;
            }
            settings.Save();
            App.Vault.Flush();
        }
        catch (Exception ex)
        {
            Log.Error("Nova.Closing", ex);
        }
    }

    // ---------- Движок ----------

    private Task<CoreWebView2Environment> GetEnvironmentAsync() => _environmentTask ??= CreateEnvironmentAsync();

    private static async Task<CoreWebView2Environment> CreateEnvironmentAsync()
    {
        var folder = Path.Combine(NovaSettings.DataDir, "WebData");
        Directory.CreateDirectory(folder);

        // Один процесс для всех страниц, без фоновых сетевых служб, обновлений компонентов и отчётов, ограничение памяти
        var args = string.Join(' ',
            "--renderer-process-limit=1",
            "--enable-low-end-device-mode",
            "--disable-background-networking",
            "--disable-component-update",
            "--disable-sync",
            "--disable-breakpad",
            "--disable-domain-reliability",
            "--disable-client-side-phishing-detection",
            "--no-pings",
            "--disk-cache-size=104857600",
            "--js-flags=--max-old-space-size=512",
            "--disable-features=msSmartScreenProtection,Translate,OptimizationHints,MediaRouter,msEdgeShoppingUI,msEdgeSidebar,AutofillServerCommunication,msWebAssist");

        var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = args, EnableTrackingPrevention = true };
        return await CoreWebView2Environment.CreateAsync(null, folder, options);
    }

    private async Task EnsureWebAsync(BrowserTab tab)
    {
        if (tab.Web != null || tab.Creating || tab.Closed) return;
        tab.Creating = true;
        WebView2? web = null;
        try
        {
            var environment = await GetEnvironmentAsync();
            if (tab.Closed) return;

            web = new WebView2
            {
                DefaultBackgroundColor = System.Drawing.Color.FromArgb(0xFF, 0x1D, 0x1D, 0x20),
                Visibility = tab == _active ? Visibility.Visible : Visibility.Collapsed
            };
            tab.Web = web;
            web.GotFocus += (_, _) => CloseMenu();
            _viewHost.Children.Add(web);
            await web.EnsureCoreWebView2Async(environment);

            if (tab.Closed)
            {
                _viewHost.Children.Remove(web);
                web.Dispose();
                tab.Web = null;
                return;
            }

            await SetupCoreAsync(tab, web.CoreWebView2);
            web.Visibility = tab == _active ? Visibility.Visible : Visibility.Collapsed;

            if (tab.IsStart) web.CoreWebView2.NavigateToString(StartPage.Html());
            else web.CoreWebView2.Navigate(tab.Url);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowRuntimeMissing();
        }
        catch (Exception ex)
        {
            Log.Error("Nova.EnsureWeb", ex);
        }
        finally
        {
            tab.Creating = false;
        }
    }

    private void ShowRuntimeMissing()
    {
        if (_viewHost.Children.OfType<TextBlock>().Any()) return;
        var message = Ui.Text("Для работы Nova нужен компонент Microsoft Edge WebView2 Runtime. Он есть в Windows 11 и в большинстве Windows 10. Установи его с сайта Microsoft (поиск: «WebView2 Runtime») и запусти Nova снова.", 14, "TextMuted");
        message.TextWrapping = TextWrapping.Wrap;
        message.TextAlignment = TextAlignment.Center;
        message.MaxWidth = 520;
        message.HorizontalAlignment = HorizontalAlignment.Center;
        message.VerticalAlignment = VerticalAlignment.Center;
        _viewHost.Children.Add(message);
    }

    private async Task SetupCoreAsync(BrowserTab tab, CoreWebView2 core)
    {
        if (!_profileConfigured)
        {
            _profileConfigured = true;
            core.Profile.PreferredTrackingPreventionLevel = CoreWebView2TrackingPreventionLevel.Strict;
        }

        var settings = core.Settings;
        settings.AreDevToolsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsReputationCheckingRequired = false;
        // Пароли ведёт собственный зашифрованный менеджер, встроенный движка отключён
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;

        await core.AddScriptToExecuteOnDocumentCreatedAsync(PageScript);
        await ApplyAdScriptAsync(tab);

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnWebResourceRequested;
        core.WebMessageReceived += (_, e) => OnWebMessage(tab, e);

        // Ссылки «в новом окне» открываются в новой вкладке
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (!string.IsNullOrWhiteSpace(e.Uri)) OpenTab(e.Uri);
        };
        core.WindowCloseRequested += (_, _) => Dispatcher.BeginInvoke(new Action(() => CloseTab(tab)));
        core.DownloadStarting += (_, e) =>
        {
            _downloads.Handle(e, this);
            if (!e.Cancel) OpenPanel("downloads");
        };

        core.NavigationStarting += (_, e) =>
        {
            tab.Loading = true;
            if (e.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase) || e.Uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                tab.IsStart = false;
            RefreshRow(tab);
            if (tab == _active) SyncChrome();
        };
        core.NavigationCompleted += (_, e) =>
        {
            tab.Loading = false;
            RefreshRow(tab);
            if (tab == _active) SyncChrome();
            RecordHistory(tab, e.IsSuccess);
        };
        core.SourceChanged += (_, _) =>
        {
            var source = core.Source ?? "";
            if (source.StartsWith("http", StringComparison.OrdinalIgnoreCase) || source.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                tab.Url = source;
                tab.IsStart = false;
            }
            if (tab == _active) SyncChrome();
        };
        core.DocumentTitleChanged += (_, _) =>
        {
            var title = core.DocumentTitle;
            tab.Title = string.IsNullOrWhiteSpace(title) ? (tab.IsStart ? "Новая вкладка" : tab.Url) : title;
            RefreshRow(tab);
            if (tab == _active) SyncChrome();
            if (App.Vault.History.Count > 0 && App.Vault.History[^1].Url == core.Source) App.Vault.History[^1].Title = tab.Title;
        };
        core.FaviconChanged += async (_, _) => await LoadFaviconAsync(tab, core);
        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            if (tab == _active) SetFullscreen(core.ContainsFullScreenElement);
        };
    }

    private async Task LoadFaviconAsync(BrowserTab tab, CoreWebView2 core)
    {
        try
        {
            using var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (stream == null) return;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            tab.Favicon = bitmap;
            RefreshRow(tab);
        }
        catch
        {
            // у сайта нет значка
        }
    }

    // ---------- Блокировка трекеров ----------

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            // Сигналы «не отслеживать» и «не продавать данные» на каждый запрос
            e.Request.Headers.SetHeader("DNT", "1");
            e.Request.Headers.SetHeader("Sec-GPC", "1");

            if (!App.Settings.BlockTrackers) return;
            if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)) return;
            if (!AdBlock.ShouldBlock(uri)) return;

            if (sender is CoreWebView2 core)
                e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        }
        catch
        {
            // запрос идёт как обычно
        }
    }

    /// <summary>Подключает или убирает скрипт блокировки рекламы на странице вкладки (по настройке).</summary>
    private async Task ApplyAdScriptAsync(BrowserTab tab)
    {
        var core = tab.Web?.CoreWebView2;
        if (core == null) return;
        try
        {
            if (App.Settings.BlockTrackers)
            {
                tab.AdScriptId ??= await core.AddScriptToExecuteOnDocumentCreatedAsync(AdBlock.Script);
            }
            else if (tab.AdScriptId != null)
            {
                core.RemoveScriptToExecuteOnDocumentCreated(tab.AdScriptId);
                tab.AdScriptId = null;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Nova.AdScript", ex);
        }
    }

    /// <summary>Блокировщик включили или выключили: обновляем кнопку, скрипты всех вкладок и текущую страницу.</summary>
    private void OnBlockerChanged()
    {
        UpdateToggles();
        foreach (var tab in _tabs) _ = ApplyAdScriptAsync(tab);
        _active?.Web?.Reload();
    }

    // ---------- Вкладки ----------

    private BrowserTab OpenTab(string? url, bool activate = true, string? title = null)
    {
        var tab = new BrowserTab
        {
            Id = _nextTabId++,
            Url = url ?? "",
            IsStart = string.IsNullOrEmpty(url),
            Title = title ?? (string.IsNullOrEmpty(url) ? "Новая вкладка" : url)
        };

        BuildTabRow(tab);
        _tabs.Add(tab);
        _tabList.Children.Add(tab.Row);
        RefreshRow(tab);

        if (activate) AnimateRowIn(tab.Row);
        if (activate) Activate(tab);
        return tab;
    }

    private void BuildTabRow(BrowserTab tab)
    {
        var row = new Border { Height = 38, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 0, 2), Padding = new Thickness(10, 0, 4, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Значок сайта; пока его нет, рисуется глобус
        var iconHost = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Width = 16, Height = 16 };
        tab.FallbackIcon = Ui.Icon(Icons.Globe, 15, "TextMuted", 1.3);
        tab.FaviconImage = new Image { Width = 16, Height = 16, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(tab.FaviconImage, BitmapScalingMode.HighQuality);
        iconHost.Children.Add(tab.FallbackIcon);
        iconHost.Children.Add(tab.FaviconImage);
        grid.Children.Add(iconHost);

        tab.TitleText = Ui.Text(tab.Title, 13, "TextSoft", FontWeights.Medium);
        tab.TitleText.TextTrimming = TextTrimming.CharacterEllipsis;
        tab.TitleText.VerticalAlignment = VerticalAlignment.Center;
        tab.TitleText.Margin = new Thickness(0, 0, 6, 1);
        Grid.SetColumn(tab.TitleText, 1);
        grid.Children.Add(tab.TitleText);

        tab.CloseButton = Ui.IconButton(Icons.Close, "Закрыть вкладку (Ctrl+W)", () => CloseTab(tab), 11);
        tab.CloseButton.Width = 26;
        tab.CloseButton.Height = 26;
        tab.CloseButton.Visibility = Visibility.Hidden;
        Grid.SetColumn(tab.CloseButton, 2);
        grid.Children.Add(tab.CloseButton);

        // Тонкая линия внизу строки, пока страница грузится
        tab.LoadBar = new Border { Height = 2, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 8, 1), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        tab.LoadBar.SetResourceReference(Border.BackgroundProperty, "TextMuted");
        var layers = new Grid();
        layers.Children.Add(grid);
        layers.Children.Add(tab.LoadBar);
        row.Child = layers;

        row.MouseEnter += (_, _) => { tab.Hover = true; RefreshRow(tab); };
        row.MouseLeave += (_, _) => { tab.Hover = false; RefreshRow(tab); };
        row.MouseLeftButtonDown += (_, _) => Activate(tab);
        row.MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                CloseTab(tab);
                e.Handled = true;
            }
        };

        tab.Row = row;
    }

    /// <summary>Обновляет вид строки вкладки: название, значок, подсветку и кнопку закрытия.</summary>
    private void RefreshRow(BrowserTab tab)
    {
        if (tab.Row == null) return;

        var active = tab == _active;
        var state = active ? "active" : tab.Hover ? "hover" : "none";
        if (tab.BgState != state)
        {
            tab.BgState = state;
            Ui.FadeBackground(tab.Row, state == "active" ? "Bg3" : state == "hover" ? "Bg2" : null, state == "none" ? 220 : 140);
        }

        tab.TitleText.Text = tab.Title;
        tab.TitleText.SetResourceReference(TextBlock.ForegroundProperty, active ? "Text" : "TextSoft");

        // Стартовая страница показывается значком Nova, у остальных вкладок значок сайта
        var logo = tab.IsStart ? LogoSource() : null;
        var icon = tab.Favicon ?? logo;
        tab.FaviconImage.Source = icon;
        tab.FaviconImage.Visibility = icon != null ? Visibility.Visible : Visibility.Collapsed;
        tab.FallbackIcon.Visibility = icon != null ? Visibility.Collapsed : Visibility.Visible;

        tab.CloseButton.Visibility = active || tab.Hover ? Visibility.Visible : Visibility.Hidden;
        tab.LoadBar.Visibility = tab.Loading ? Visibility.Visible : Visibility.Collapsed;
        tab.Row.ToolTip = tab.IsStart ? null : tab.Url;
    }

    private static BitmapImage? _logoSource;
    private static BitmapImage LogoSource()
    {
        if (_logoSource != null) return _logoSource;
        _logoSource = new BitmapImage(new Uri("pack://application:,,,/Assets/logo.png"));
        _logoSource.Freeze();
        return _logoSource;
    }

    /// <summary>Новая вкладка плавно «вырастает» в списке.</summary>
    private static void AnimateRowIn(FrameworkElement row)
    {
        var scale = new ScaleTransform(1, 1);
        row.LayoutTransform = scale;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var grow = new DoubleAnimation(0.001, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(grow, 60);
        Timeline.SetDesiredFrameRate(fade, 60);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        row.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Закрытая вкладка плавно сворачивается, а не пропадает рывком.</summary>
    private void AnimateRowOut(FrameworkElement row)
    {
        row.IsHitTestVisible = false;
        var scale = new ScaleTransform(1, 1);
        row.LayoutTransform = scale;
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        var shrink = new DoubleAnimation(1, 0.001, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease };
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(shrink, 60);
        Timeline.SetDesiredFrameRate(fade, 60);
        shrink.Completed += (_, _) => _tabList.Children.Remove(row);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        row.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private void Activate(BrowserTab tab)
    {
        if (_active != null) _active.LastActive = DateTime.Now;
        _active = tab;
        tab.LastActive = DateTime.Now;

        foreach (var other in _tabs)
        {
            RefreshRow(other);
            if (other.Web != null) other.Web.Visibility = other == tab ? Visibility.Visible : Visibility.Collapsed;
        }

        if (tab.Web == null)
        {
            _ = EnsureWebAsync(tab);
        }
        else if (tab.Suspended)
        {
            try { tab.Web.CoreWebView2?.Resume(); } catch { /* вкладка уже работает */ }
            tab.Suspended = false;
        }

        SyncChrome();
        tab.Row.BringIntoView();
    }

    private void CloseTab(BrowserTab tab)
    {
        var index = _tabs.IndexOf(tab);
        if (index < 0) return;

        tab.Closed = true;
        _tabs.RemoveAt(index);
        AnimateRowOut(tab.Row);

        if (tab.Web != null)
        {
            _viewHost.Children.Remove(tab.Web);
            try { tab.Web.Dispose(); } catch { /* уже освобождено */ }
            tab.Web = null;
        }

        if (_tabs.Count == 0)
        {
            OpenTab(null);
            return;
        }
        if (_active == tab) Activate(_tabs[Math.Min(index, _tabs.Count - 1)]);
    }

    /// <summary>Вкладки, которыми давно не пользовались, замирают и отдают память (страницу при возврате не перезагружает).</summary>
    private void SuspendIdleTabs()
    {
        if (!App.Settings.LowMemory) return;
        foreach (var tab in _tabs.ToList())
        {
            if (tab == _active || tab.Suspended || tab.Web?.CoreWebView2 == null) continue;
            if ((DateTime.Now - tab.LastActive).TotalMinutes < 2) continue;
            _ = SuspendAsync(tab);
        }
    }

    private static async Task SuspendAsync(BrowserTab tab)
    {
        try
        {
            if (tab.Web?.CoreWebView2 is { IsDocumentPlayingAudio: false } core && await core.TrySuspendAsync())
                tab.Suspended = true;
        }
        catch
        {
            // оставляем вкладку как есть
        }
    }

    // ---------- Адресная строка и панель инструментов ----------

    private void SyncChrome()
    {
        var tab = _active;
        if (tab == null) return;

        if (!_address.IsKeyboardFocusWithin) _address.Text = tab.IsStart ? "" : tab.Url;
        if (_backButton != null) _backButton.IsEnabled = tab.Web?.CanGoBack == true;
        if (_forwardButton != null) _forwardButton.IsEnabled = tab.Web?.CanGoForward == true;
        Title = tab.IsStart || string.IsNullOrWhiteSpace(tab.Title) ? "Nova" : tab.Title + " — Nova";

        if (tab.Loading)
        {
            _loadBar.Visibility = Visibility.Visible;
            if (!_loadBar.HasAnimatedProperties)
                _loadBar.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromMilliseconds(650)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        }
        else
        {
            _loadBar.BeginAnimation(OpacityProperty, null);
            _loadBar.Visibility = Visibility.Collapsed;
        }
        UpdateStar();
    }

    private void NavigateActive(string input)
    {
        var tab = _active;
        if (tab == null || string.IsNullOrWhiteSpace(input)) return;

        var target = ResolveInput(input.Trim());
        tab.IsStart = false;
        tab.Url = target;

        if (tab.Web?.CoreWebView2 != null) tab.Web.CoreWebView2.Navigate(target);
        else _ = EnsureWebAsync(tab);
    }

    private static string ResolveInput(string input)
    {
        if (Uri.TryCreate(input, UriKind.Absolute, out var absolute) &&
            (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps || absolute.Scheme == Uri.UriSchemeFile))
            return input;
        if (!input.Contains(' ') && input.Contains('.') && Uri.TryCreate("https://" + input, UriKind.Absolute, out _))
            return "https://" + input;
        return SearchEngines.SearchUrl(input);
    }

    // ---------- История и закладки ----------

    private static string? HostOf(BrowserTab tab)
    {
        var source = tab.Web?.CoreWebView2?.Source;
        if (source == null || !Uri.TryCreate(source, UriKind.Absolute, out var uri)) return null;
        var local = uri.Host is "localhost" or "127.0.0.1";
        return uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && local) ? uri.Host : null;
    }

    private void RecordHistory(BrowserTab tab, bool success)
    {
        if (!success || !App.Settings.SaveHistory || tab.Web?.CoreWebView2 == null) return;
        var source = tab.Web.CoreWebView2.Source;
        if (string.IsNullOrEmpty(source) || !(source.StartsWith("http://") || source.StartsWith("https://"))) return;

        App.Vault.AddHistory(source, tab.Web.CoreWebView2.DocumentTitle ?? "");
        if (_panel.Visibility == Visibility.Visible && _panelTab == "history") BuildPanelTab();
    }

    private void ToggleBookmark()
    {
        var tab = _active;
        if (tab == null || tab.IsStart || !tab.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;

        var existing = App.Vault.Bookmarks.FirstOrDefault(b => b.Url == tab.Url);
        if (existing != null) App.Vault.Bookmarks.Remove(existing);
        else App.Vault.Bookmarks.Add(new BookmarkEntry { Url = tab.Url, Title = string.IsNullOrWhiteSpace(tab.Title) ? tab.Url : tab.Title });
        App.Vault.SaveBookmarks();
        UpdateStar();
        if (_panel.Visibility == Visibility.Visible && _panelTab == "bookmarks") BuildPanelTab();
    }

    private void UpdateStar()
    {
        if (_starButton?.Content is not WShapes.Path star) return;
        var on = _active is { IsStart: false } tab && App.Vault.IsBookmarked(tab.Url);
        if (on) star.SetResourceReference(WShapes.Shape.FillProperty, "Accent");
        else star.Fill = null;
        star.SetResourceReference(WShapes.Shape.StrokeProperty, on ? "Accent" : "TextSoft");
        _starButton.ToolTip = on ? "Убрать из закладок (Ctrl+D)" : "Добавить в закладки (Ctrl+D)";
    }

    // ---------- Сообщения страницы: пароли и клавиши ----------

    private void OnWebMessage(BrowserTab tab, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var json = JsonDocument.Parse(e.WebMessageAsJson);
            var root = json.RootElement;
            var type = root.TryGetProperty("t", out var t) ? t.GetString() : null;

            if (type == "key")
            {
                HandlePageKey(tab, root);
                return;
            }

            if (!App.Settings.SavePasswords) return;

            // Сайт узнаём по адресу самой вкладки, а не по тому, что прислала страница
            var host = HostOf(tab);
            if (host == null) return;

            if (type == "need")
            {
                var login = App.Vault.FindLogin(host);
                if (login == null || tab.Web?.CoreWebView2 == null) return;
                login.LastUsed = DateTime.Now;
                tab.Web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { t = "fill", user = login.User, pass = login.Password }));
            }
            else if (type == "save")
            {
                var user = root.TryGetProperty("user", out var u) ? u.GetString() ?? "" : "";
                var pass = root.TryGetProperty("pass", out var p) ? p.GetString() ?? "" : "";
                OfferSave(host, user, pass);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Nova.Message", ex);
        }
    }

    /// <summary>Горячие клавиши, нажатые, пока фокус на странице (страница сама их до окна не пропускает).</summary>
    private void HandlePageKey(BrowserTab tab, JsonElement root)
    {
        if (tab != _active) return;
        if ((DateTime.UtcNow - _lastShortcut).TotalMilliseconds < 120) return; // защита от «спама» со стороны страницы
        _lastShortcut = DateTime.UtcNow;

        var key = root.TryGetProperty("key", out var k) ? k.GetString() : null;
        var shift = root.TryGetProperty("shift", out var s) && s.ValueKind == JsonValueKind.True;
        if (key == null) return;
        Dispatcher.BeginInvoke(new Action(() => RunShortcut(key, shift)));
    }

    private void OfferSave(string host, string user, string password)
    {
        if (string.IsNullOrEmpty(password) || App.Vault.Logins.Never.Contains(host, StringComparer.OrdinalIgnoreCase)) return;

        var existing = App.Vault.Logins.Logins.FirstOrDefault(l => l.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && l.User == user);
        if (existing != null && existing.Password == password) return;

        _pendingSave = (host, user, password, existing);
        var who = string.IsNullOrWhiteSpace(user) ? "" : $" ({user})";
        _savePromptText.Text = existing == null ? $"Сохранить пароль для {host}{who}?" : $"Обновить сохранённый пароль для {host}{who}?";
        _savePrompt.Visibility = Visibility.Visible;
    }

    private void ResolveSavePrompt(bool save, bool never = false)
    {
        if (_pendingSave is { } pending)
        {
            if (save)
            {
                if (pending.Existing != null)
                {
                    pending.Existing.Password = pending.Password;
                    pending.Existing.LastUsed = DateTime.Now;
                }
                else
                {
                    App.Vault.Logins.Logins.Add(new SavedLogin { Host = pending.Host, User = pending.User, Password = pending.Password });
                }
                App.Vault.SaveLogins();
            }
            else if (never && !App.Vault.Logins.Never.Contains(pending.Host, StringComparer.OrdinalIgnoreCase))
            {
                App.Vault.Logins.Never.Add(pending.Host);
                App.Vault.SaveLogins();
            }
        }

        _pendingSave = null;
        _savePrompt.Visibility = Visibility.Collapsed;
        if (_panel.Visibility == Visibility.Visible && (_panelTab == "passwords" || _panelTab == "settings")) BuildPanelTab();
    }
}
