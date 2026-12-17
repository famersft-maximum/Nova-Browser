using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using WShapes = System.Windows.Shapes;

namespace Nova;

/// <summary>
/// Окно Nova. Слева панель вкладок в духе Zen: её можно закрепить или оставить скрытой (она выезжает у левого края).
/// Страница сдвигается вместе с панелью, поэтому сайт всегда подстраивается под доступное место.
/// </summary>
public sealed partial class NovaWindow : Window
{
    private const double DefaultSidebarWidth = 268;
    private const double MinSidebarWidth = 200;
    private const double MaxSidebarWidth = 480;
    private const double HotZone = 6;
    /// <summary>Незакреплённая панель немного короче окна: отступ сверху и снизу (вместе с полями карточки).</summary>
    private const double FloatInset = 6;

    public static readonly DependencyProperty SidebarWidthProperty = DependencyProperty.Register(
        nameof(SidebarWidth), typeof(double), typeof(NovaWindow),
        new PropertyMetadata(DefaultSidebarWidth, (d, e) => ((NovaWindow)d).OnSidebarWidthChanged((double)e.NewValue)));

    public double SidebarWidth
    {
        get => (double)GetValue(SidebarWidthProperty);
        set => SetValue(SidebarWidthProperty, value);
    }

    private readonly ColumnDefinition _sidebarColumn = new() { Width = new GridLength(DefaultSidebarWidth) };
    private readonly Grid _sidebarInner = new();
    private readonly Border _sidebarGrip = new() { Width = 8, HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.SizeWE, Background = Brushes.Transparent, ToolTip = "Потяни, чтобы изменить ширину панели" };
    private readonly TranslateTransform _cardShift = new();
    private FloatingSidebarWindow? _floating;
    private double _sidebarWidth = DefaultSidebarWidth;
    private bool _resizingSidebar;
    private bool _floatingShown;
    private readonly Grid _sidebar = new();
    private readonly Border _sidebarCard = new();
    private readonly StackPanel _tabList = new();
    private readonly Grid _toolbar = new();
    private readonly Grid _viewHost = new();
    private readonly TextBox _address = new();
    private readonly Border _loadBar = new() { Height = 2, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DownloadsManager _downloads = new();

    private Button? _backButton, _forwardButton, _starButton, _shieldButton, _pinButton, _downloadButton, _menuButton;
    private readonly Border _downloadBadge = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0), IsHitTestVisible = false };
    private bool _sidebarOpen = true;
    private int _leaveTicks;
    private bool _fullscreen;
    private WindowState _stateBeforeFullscreen;

    public NovaWindow()
    {
        Title = "Nova";
        Width = 1240;
        Height = 780;
        MinWidth = 720;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        UseLayoutRounding = true;
        Icon = new BitmapImage(new Uri("pack://application:,,,/Assets/logo.png"));
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        SetResourceReference(BackgroundProperty, "Bg0");
        SetResourceReference(ForegroundProperty, "Text");

        // Перетаскивание за верхнюю панель, рамка для изменения размера
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 48,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(1),
            UseAeroCaptionButtons = false,
            CornerRadius = new CornerRadius(0)
        });

        _sidebarWidth = Math.Clamp(App.Settings.SidebarWidth, MinSidebarWidth, MaxSidebarWidth);
        _sidebarOpen = App.Settings.SidebarPinned;
        var initialWidth = _sidebarOpen ? _sidebarWidth : 0;
        _sidebarColumn.Width = new GridLength(initialWidth);
        SetCurrentValue(SidebarWidthProperty, initialWidth);

        BuildLayout();

        Loaded += OnLoaded;
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
        StateChanged += OnStateChanged;
        Deactivated += (_, _) => CloseMenu();
        LocationChanged += (_, _) => PositionFloatingSidebar();
        SizeChanged += (_, _) => PositionFloatingSidebar();
        _hoverTimer.Tick += OnHoverTick;
        _downloads.ListChanged += OnDownloadsChanged;
        _downloads.Progress += OnDownloadsProgress;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        Native.StyleWindow(hwnd);
        Native.InstallWorkAreaHook(this);
    }

    // ---------- Построение ----------

    private void BuildLayout()
    {
        var root = new Grid();
        root.ColumnDefinitions.Add(_sidebarColumn);
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        BuildSidebar();
        root.Children.Add(_sidebar);

        var main = BuildMain();
        Grid.SetColumn(main, 1);
        root.Children.Add(main);

        _panel.Child = BuildPanelShell();
        _panel.SetResourceReference(Border.BackgroundProperty, "Bg1");
        _panel.SetResourceReference(Border.BorderBrushProperty, "Edge");
        Grid.SetColumn(_panel, 2);
        root.Children.Add(_panel);

        Content = root;
        UpdateToggles();
    }

    private void BuildSidebar()
    {
        _sidebar.ClipToBounds = true;
        Grid.SetColumn(_sidebar, 0);

        // Содержимое имеет постоянную ширину, поэтому при сворачивании панель просто «уезжает», а текст не переносится
        // Ширина содержимого меняется вместе с панелью (справа 8 пикселей занимает «ручка» для растягивания)
        var inner = _sidebarInner;
        inner.Width = _sidebarWidth - 8;
        inner.HorizontalAlignment = HorizontalAlignment.Left;
        inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ----- Шапка: логотип, название, закрепление -----
        var head = new Grid { Margin = new Thickness(14, 0, 8, 0) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var logo = new Image { Width = 26, Height = 26, Source = new BitmapImage(new Uri("pack://application:,,,/Assets/logo.png")), VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        head.Children.Add(logo);

        var name = Ui.Text("Nova", 17, "Text", FontWeights.SemiBold, new Thickness(10, 0, 0, 1));
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 1);
        head.Children.Add(name);

        _pinButton = Ui.IconButton(Icons.Pin, "Закрепить панель вкладок", () => SetSidebarPinned(!App.Settings.SidebarPinned), 15);
        Grid.SetColumn(_pinButton, 2);
        head.Children.Add(_pinButton);
        inner.Children.Add(head);

        // ----- Новая вкладка и список вкладок -----
        var scrollContent = new StackPanel { Margin = new Thickness(10, 4, 8, 8) };

        var newTab = new Border { Height = 38, CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(10, 0, 10, 0) };
        var newTabContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        newTabContent.Children.Add(Ui.Icon(Icons.Plus, 15, "TextSoft", 1.6));
        newTabContent.Children.Add(Ui.Text("Новая вкладка", 13, "TextSoft", FontWeights.Medium, new Thickness(12, 0, 0, 1)));
        newTab.Child = newTabContent;
        newTab.MouseEnter += (_, _) => Ui.FadeBackground(newTab, "Bg2");
        newTab.MouseLeave += (_, _) => Ui.FadeBackground(newTab, null);
        newTab.MouseLeftButtonUp += (_, _) => OpenTab(null);
        scrollContent.Children.Add(newTab);

        var separator = new Border { Height = 1, Margin = new Thickness(4, 0, 4, 8) };
        separator.SetResourceReference(Border.BackgroundProperty, "Edge");
        scrollContent.Children.Add(separator);
        scrollContent.Children.Add(_tabList);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = scrollContent };
        Grid.SetRow(scroll, 1);
        inner.Children.Add(scroll);

        // ----- Низ: загрузки, история, закладки, пароли, настройки -----
        var footer = new Grid { Margin = new Thickness(10, 6, 10, 10) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        void AddFooter(int column, string icon, string tip, string panel, out Button button)
        {
            button = Ui.IconButton(icon, tip, () => TogglePanel(panel), 16);
            button.Width = double.NaN;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(2, 0, 2, 0);
            Grid.SetColumn(button, column);
            footer.Children.Add(button);
        }

        AddFooter(0, Icons.Download, "Загрузки (Ctrl+J)", "downloads", out _downloadButton);
        AddFooter(1, Icons.Clock, "История (Ctrl+H)", "history", out _);
        AddFooter(2, Icons.Star, "Закладки", "bookmarks", out _);
        AddFooter(3, Icons.Key, "Пароли", "passwords", out _);
        AddFooter(4, Icons.Gear, "Настройки", "settings", out _);

        // Точка на «Загрузках», пока что-то скачивается
        _downloadBadge.SetResourceReference(Border.BackgroundProperty, "Accent");
        Grid.SetColumn(_downloadBadge, 0);
        footer.Children.Add(_downloadBadge);

        Grid.SetRow(footer, 2);
        inner.Children.Add(footer);

        var body = new Grid();
        body.Children.Add(inner);
        body.Children.Add(_sidebarGrip);
        _sidebarCard.Child = body;
        _sidebarCard.RenderTransform = _cardShift;
        _sidebar.Children.Add(_sidebarCard);
        WireSidebarGrip();
        ApplySidebarStyle();
    }

    /// <summary>
    /// Закреплённая панель стоит вплотную к краю и прямоугольная. Незакреплённая (выезжающая) закруглённая
    /// и отодвинута от краёв окна на 4 пикселя, в том числе когда выезжает.
    /// </summary>
    private void ApplySidebarStyle()
    {
        var pinned = App.Settings.SidebarPinned;
        _sidebarCard.Margin = pinned ? new Thickness(0) : new Thickness(4);
        _sidebarCard.CornerRadius = pinned ? new CornerRadius(0) : new CornerRadius(22);
        _sidebarCard.BorderThickness = pinned ? new Thickness(0, 0, 1, 0) : new Thickness(1);
        _sidebarCard.SetResourceReference(Border.BackgroundProperty, "Bg1");
        _sidebarCard.SetResourceReference(Border.BorderBrushProperty, "Edge");
    }

    private UIElement BuildMain()
    {
        var main = new Grid();
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // ----- Верхняя панель -----
        _toolbar.Margin = new Thickness(4, 0, 6, 0);
        _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nav = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var sidebarToggle = Ui.IconButton(Icons.Sidebar, "Показать или скрыть панель вкладок (Ctrl+B)", () => SetSidebarPinned(!App.Settings.SidebarPinned), 16);
        _backButton = Ui.IconButton(Icons.Back, "Назад (Alt+←)", () => { if (_active?.Web?.CanGoBack == true) _active.Web.GoBack(); }, 16);
        _forwardButton = Ui.IconButton(Icons.Forward, "Вперёд (Alt+→)", () => { if (_active?.Web?.CanGoForward == true) _active.Web.GoForward(); }, 16);
        var reload = Ui.IconButton(Icons.Reload, "Обновить (F5)", () => _active?.Web?.Reload(), 16);
        foreach (var button in new[] { sidebarToggle, _backButton, _forwardButton, reload })
        {
            button.Margin = new Thickness(0, 0, 2, 0);
            nav.Children.Add(button);
        }
        _toolbar.Children.Add(nav);

        _address.Height = 34;
        _address.Margin = new Thickness(8, 0, 8, 0);
        _address.FontSize = 13;
        _address.ToolTip = "Адрес или поисковый запрос (Ctrl+L)";
        WindowChrome.SetIsHitTestVisibleInChrome(_address, true);
        _address.GotKeyboardFocus += (_, _) => _address.Dispatcher.BeginInvoke(new Action(() => _address.SelectAll()), DispatcherPriority.Input);
        _address.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            NavigateActive(_address.Text);
            _active?.Web?.Focus();
            e.Handled = true;
        };
        Grid.SetColumn(_address, 1);
        _toolbar.Children.Add(_address);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _starButton = Ui.IconButton(Icons.Star, "Добавить в закладки (Ctrl+D)", ToggleBookmark, 16);
        _shieldButton = Ui.IconButton(Icons.Shield, "Блокировка рекламы и трекеров", () =>
        {
            App.Settings.BlockTrackers = !App.Settings.BlockTrackers;
            App.Settings.Save();
            OnBlockerChanged();
        }, 16);
        _menuButton = Ui.IconButton(Icons.Menu, "Меню", ToggleMenu, 17);
        tools.Children.Add(_starButton);
        tools.Children.Add(_shieldButton);
        tools.Children.Add(_menuButton);
        Grid.SetColumn(tools, 2);
        _toolbar.Children.Add(tools);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        controls.Children.Add(CaptionButton("CaptionButton", "M0,0 H10", "Свернуть", () => WindowState = WindowState.Minimized, 6));
        controls.Children.Add(CaptionButton("CaptionButton", "M0,0 H10 V10 H0 Z", "Развернуть", () =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, 0));
        controls.Children.Add(CaptionButton("CaptionClose", "M0,0 L10,10 M10,0 L0,10", "Закрыть", Close, 0));
        Grid.SetColumn(controls, 3);
        _toolbar.Children.Add(controls);

        Grid.SetRow(_toolbar, 0);
        main.Children.Add(_toolbar);

        // ----- Предложение сохранить пароль -----
        _savePrompt.SetResourceReference(Border.BackgroundProperty, "Bg2");
        _savePrompt.SetResourceReference(Border.BorderBrushProperty, "Edge");
        _savePromptText.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var promptGrid = new Grid();
        promptGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        promptGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        promptGrid.Children.Add(_savePromptText);
        var promptButtons = new StackPanel { Orientation = Orientation.Horizontal };
        promptButtons.Children.Add(Ui.TextButton("Сохранить", () => ResolveSavePrompt(true), accent: true));
        promptButtons.Children.Add(Ui.TextButton("Не сейчас", () => ResolveSavePrompt(false)));
        promptButtons.Children.Add(Ui.TextButton("Никогда для сайта", () => ResolveSavePrompt(false, never: true)));
        Grid.SetColumn(promptButtons, 1);
        promptGrid.Children.Add(promptButtons);
        _savePrompt.Child = promptGrid;
        Grid.SetRow(_savePrompt, 1);
        main.Children.Add(_savePrompt);

        // ----- Страница -----
        _viewHost.SetResourceReference(BackgroundProperty, "Bg1");
        Grid.SetRow(_viewHost, 2);
        main.Children.Add(_viewHost);

        _loadBar.SetResourceReference(Border.BackgroundProperty, "Accent");
        Grid.SetRow(_loadBar, 2);
        main.Children.Add(_loadBar);

        return main;
    }

    private static Button CaptionButton(string style, string data, string tip, Action click, double topMargin)
    {
        var path = new WShapes.Path { Data = Geometry.Parse(data), StrokeThickness = 1.3, Stretch = Stretch.None, Margin = new Thickness(0, topMargin, 0, 0) };
        path.SetResourceReference(WShapes.Shape.StrokeProperty, "TextSoft");
        var button = new Button { Content = path, ToolTip = tip };
        button.SetResourceReference(StyleProperty, style);
        button.Click += (_, _) => click();
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    // ---------- Панель вкладок: закрепление и автоскрытие ----------

    private void OnSidebarWidthChanged(double width) => _sidebarColumn.Width = new GridLength(Math.Max(0, width));

    /// <summary>Плавно меняет ширину колонки закреплённой панели (страница сдвигается вместе с ней).</summary>
    private void AnimateSidebar(double target)
    {
        var from = _sidebarColumn.Width.Value;
        SidebarWidth = target; // итоговое значение; анимация идёт от прежнего

        var animation = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(230))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, 60);
        BeginAnimation(SidebarWidthProperty, animation);
    }

    private void SetSidebarColumnNow(double width)
    {
        BeginAnimation(SidebarWidthProperty, null);
        SidebarWidth = width;
    }

    private void SetSidebarPinned(bool pinned)
    {
        App.Settings.SidebarPinned = pinned;
        App.Settings.Save();
        _leaveTicks = 0;
        ApplySidebarStyle();

        if (pinned)
        {
            // Панель встаёт на место у края окна, страница подстраивается под неё
            HideFloatingNow();
            MoveCardToMain();
            _sidebarOpen = true;
            AnimateSidebar(_sidebarWidth);
        }
        else
        {
            // Панель отрывается от окна и «парит» поверх страницы: сайт остаётся как есть
            _sidebarOpen = true;
            MoveCardToFloating();
            AnimateSidebar(0);
            ShowFloating();
        }

        UpdateToggles();
        if (_panel.Visibility == Visibility.Visible && _panelTab == "settings") BuildPanelTab();
    }

    /// <summary>
    /// Закреплённая панель стоит вплотную к краю и прямоугольная. Незакреплённая закруглённая, парит
    /// на 4 пикселя от края окна и чуть короче окна по высоте.
    /// </summary>

    // ---------- Растягивание панели за край ----------

    private void WireSidebarGrip()
    {
        _sidebarGrip.MouseLeftButtonDown += (_, e) =>
        {
            _resizingSidebar = true;
            _sidebarGrip.CaptureMouse();
            e.Handled = true;
        };
        _sidebarGrip.MouseMove += (_, e) =>
        {
            if (!_resizingSidebar) return;
            ResizeSidebar(e.GetPosition(_sidebarCard).X);
        };
        _sidebarGrip.MouseLeftButtonUp += (_, e) =>
        {
            if (!_resizingSidebar) return;
            _resizingSidebar = false;
            _sidebarGrip.ReleaseMouseCapture();
            App.Settings.SidebarWidth = (int)Math.Round(_sidebarWidth);
            App.Settings.Save();
            e.Handled = true;
        };
    }

    private void ResizeSidebar(double requested)
    {
        var width = Math.Clamp(requested, MinSidebarWidth, MaxSidebarWidth);
        if (Math.Abs(width - _sidebarWidth) < 0.5) return;
        _sidebarWidth = width;
        _sidebarInner.Width = width - 8;

        if (App.Settings.SidebarPinned) SetSidebarColumnNow(width);
        else PositionFloatingSidebar();
    }

    // ---------- Незакреплённая панель: отдельное окно поверх страницы ----------

    private void MoveCardToFloating()
    {
        _floating ??= new FloatingSidebarWindow(this);
        if (ReferenceEquals(_floating.Content, _sidebarCard)) return;
        _sidebar.Children.Remove(_sidebarCard);
        _floating.Content = _sidebarCard;
    }

    private void MoveCardToMain()
    {
        if (_floating != null && ReferenceEquals(_floating.Content, _sidebarCard)) _floating.Content = null;
        if (!_sidebar.Children.Contains(_sidebarCard)) _sidebar.Children.Add(_sidebarCard);
        _sidebarCard.BeginAnimation(OpacityProperty, null);
        _sidebarCard.Opacity = 1;
        _cardShift.BeginAnimation(TranslateTransform.XProperty, null);
        _cardShift.X = 0;
    }

    private void PositionFloatingSidebar()
    {
        if (_floating == null) return;
        if (!Native.GetWindowRect(new WindowInteropHelper(this).Handle, out var rect)) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var left = rect.Left / dpi.DpiScaleX;
        var top = rect.Top / dpi.DpiScaleY;
        var height = (rect.Bottom - rect.Top) / dpi.DpiScaleY;

        // Окно = карточка + по 4 пикселя поля со всех сторон; сверху и снизу ещё немного отступа, чтобы панель была короче окна
        _floating.Left = left;
        _floating.Top = top + FloatInset;
        _floating.Width = _sidebarWidth + 8;
        _floating.Height = Math.Max(240, height - FloatInset * 2);
    }

    private void ShowFloating()
    {
        if (_floating == null || WindowState == WindowState.Minimized) return;
        _floatingShown = true;

        PositionFloatingSidebar();
        if (!_floating.IsVisible)
        {
            _sidebarCard.Opacity = 0;
            _cardShift.X = -22;
            _floating.Show();
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var slide = new DoubleAnimation(_cardShift.X, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease };
        var fade = new DoubleAnimation(_sidebarCard.Opacity, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(slide, 60);
        Timeline.SetDesiredFrameRate(fade, 60);
        _cardShift.BeginAnimation(TranslateTransform.XProperty, slide);
        _sidebarCard.BeginAnimation(OpacityProperty, fade);
    }

    private void HideFloating()
    {
        if (_floating == null || !_floating.IsVisible) return;
        _floatingShown = false;

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var slide = new DoubleAnimation(_cardShift.X, -22, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease };
        var fade = new DoubleAnimation(_sidebarCard.Opacity, 0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(slide, 60);
        Timeline.SetDesiredFrameRate(fade, 60);
        fade.Completed += (_, _) =>
        {
            if (!_floatingShown) _floating?.Hide();
        };
        _cardShift.BeginAnimation(TranslateTransform.XProperty, slide);
        _sidebarCard.BeginAnimation(OpacityProperty, fade);
    }

    private void HideFloatingNow()
    {
        _floatingShown = false;
        _floating?.Hide();
    }

    private void OpenSidebarTemporarily()
    {
        if (_sidebarOpen) return;
        _sidebarOpen = true;
        _leaveTicks = 0;
        MoveCardToFloating();
        ShowFloating();
    }

    private void CloseSidebarTemporarily()
    {
        if (!_sidebarOpen) return;
        _sidebarOpen = false;
        HideFloating();
    }

    /// <summary>Если панель не закреплена, она выезжает у левого края окна и убирается, когда курсор уходит.</summary>
    private void OnHoverTick(object? sender, EventArgs e)
    {
        if (App.Settings.SidebarPinned || _fullscreen || !IsVisible || WindowState == WindowState.Minimized) return;
        if (!Native.GetCursorPos(out var point)) return;
        if (!Native.GetWindowRect(new WindowInteropHelper(this).Handle, out var rect)) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var inside = point.X >= rect.Left && point.X <= rect.Right && point.Y >= rect.Top && point.Y <= rect.Bottom;

        if (!_sidebarOpen)
        {
            var x = (point.X - rect.Left) / dpi.DpiScaleX;
            var y = (point.Y - rect.Top) / dpi.DpiScaleY;
            if (inside && IsActive && x <= HotZone && y > 8) OpenSidebarTemporarily();
            return;
        }

        // Пока тянут край панели, она остаётся открытой
        if (_resizingSidebar)
        {
            _leaveTicks = 0;
            return;
        }

        var cursor = new Point(point.X / dpi.DpiScaleX, point.Y / dpi.DpiScaleY);
        var over = _floating != null && _floating.IsVisible &&
                   new Rect(_floating.Left - 6, _floating.Top - 6, _floating.Width + 12, _floating.Height + 12).Contains(cursor);
        if (over) _leaveTicks = 0;
        else if (++_leaveTicks >= 4) CloseSidebarTemporarily();
    }

    private void UpdateToggles()
    {
        void Mark(Button? button, bool on)
        {
            if (button == null) return;
            if (on) button.SetResourceReference(BackgroundProperty, "Bg3");
            else button.ClearValue(BackgroundProperty);
            if (button.Content is WShapes.Shape shape) shape.SetResourceReference(WShapes.Shape.StrokeProperty, on ? "Text" : "TextSoft");
        }

        Mark(_shieldButton, App.Settings.BlockTrackers);
        Mark(_pinButton, App.Settings.SidebarPinned);
        if (_pinButton != null) _pinButton.ToolTip = App.Settings.SidebarPinned ? "Открепить: панель будет выезжать у левого края" : "Закрепить панель вкладок";
        UpdateStar();
    }

    // ---------- Окно ----------

    private void OnStateChanged(object? sender, EventArgs e)
    {
        // Свёрнутое окно замирает: страницы отдают память
        if (!App.Settings.LowMemory || _active?.Web?.CoreWebView2 == null) return;
        try
        {
            if (WindowState == WindowState.Minimized)
            {
                _active.Web.CoreWebView2.MemoryUsageTargetLevel = Microsoft.Web.WebView2.Core.CoreWebView2MemoryUsageTargetLevel.Low;
            }
            else
            {
                _active.Web.CoreWebView2.MemoryUsageTargetLevel = Microsoft.Web.WebView2.Core.CoreWebView2MemoryUsageTargetLevel.Normal;
            }
        }
        catch
        {
            // не критично
        }
    }

    private void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
        _fullscreen = on;
        _toolbar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;

        if (on)
        {
            _stateBeforeFullscreen = WindowState;
            SetSidebarColumnNow(0);
            HideFloatingNow();
            Tag = "fullscreen"; // видео на весь экран закрывает и панель задач
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
        }
        else
        {
            Tag = null;
            WindowState = WindowState.Normal;
            WindowState = _stateBeforeFullscreen == WindowState.Minimized ? WindowState.Normal : _stateBeforeFullscreen;
            SetSidebarColumnNow(App.Settings.SidebarPinned ? _sidebarWidth : 0);
            if (!App.Settings.SidebarPinned) _sidebarOpen = false;
        }
    }

    // ---------- Горячие клавиши ----------

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (ctrl)
        {
            string? name = key switch
            {
                Key.T => "t",
                Key.W => "w",
                Key.L => "l",
                Key.D => "d",
                Key.H => "h",
                Key.J => "j",
                Key.B => "b",
                Key.Tab => "tab",
                Key.PageUp => "pageup",
                Key.PageDown => "pagedown",
                >= Key.D1 and <= Key.D9 => ((int)key - (int)Key.D1 + 1).ToString(),
                >= Key.NumPad1 and <= Key.NumPad9 => ((int)key - (int)Key.NumPad1 + 1).ToString(),
                _ => null
            };
            if (name != null)
            {
                RunShortcut(name, shift);
                e.Handled = true;
                return;
            }
        }

        if (key == Key.Escape && _menu is { IsOpen: true }) { CloseMenu(); e.Handled = true; }
        else if (key == Key.F5) { _active?.Web?.Reload(); e.Handled = true; }
        else if (key == Key.Escape && _panel.Visibility == Visibility.Visible) { _panel.Visibility = Visibility.Collapsed; e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && key == Key.Left) { if (_active?.Web?.CanGoBack == true) _active.Web.GoBack(); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && key == Key.Right) { if (_active?.Web?.CanGoForward == true) _active.Web.GoForward(); e.Handled = true; }
    }

    private void RunShortcut(string key, bool shift)
    {
        switch (key)
        {
            case "t": OpenTab(null); break;
            case "w": if (_active != null) CloseTab(_active); break;
            case "l":
                _address.Focus();
                _address.SelectAll();
                break;
            case "tab": CycleTabs(shift ? -1 : 1); break;
            case "pageup": CycleTabs(-1); break;
            case "pagedown": CycleTabs(1); break;
            case "1" or "2" or "3" or "4" or "5" or "6" or "7" or "8" or "9": SwitchToTab(int.Parse(key)); break;
            case "d": ToggleBookmark(); break;
            case "h": TogglePanel("history"); break;
            case "j": TogglePanel("downloads"); break;
            case "b": SetSidebarPinned(!App.Settings.SidebarPinned); break;
        }
    }

    /// <summary>Ctrl+1…8 открывает вкладку по номеру, Ctrl+9 — последнюю.</summary>
    private void SwitchToTab(int number)
    {
        if (_tabs.Count == 0) return;
        var index = number >= 9 ? _tabs.Count - 1 : number - 1;
        if (index >= 0 && index < _tabs.Count) Activate(_tabs[index]);
    }

    private void CycleTabs(int direction)
    {
        if (_tabs.Count < 2 || _active == null) return;
        var index = (_tabs.IndexOf(_active) + direction + _tabs.Count) % _tabs.Count;
        Activate(_tabs[index]);
    }
}
