using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Nova;

// Правая панель: загрузки, пароли, история, закладки и настройки. Стоит рядом со страницей (поверх страницы WebView2 рисовать нельзя).
public sealed partial class NovaWindow
{
    private readonly Border _panel = new() { Width = 440, Visibility = Visibility.Collapsed, BorderThickness = new Thickness(1, 0, 0, 0) };
    private readonly StackPanel _panelBody = new();
    private readonly List<Button> _panelTabButtons = new();
    private string _panelTab = "downloads";

    private sealed class DownloadRowUi
    {
        public DownloadItem Item = null!;
        public TextBlock Info = null!;
        public ProgressBar Bar = null!;
    }

    private readonly Dictionary<DownloadItem, DownloadRowUi> _downloadRows = new();

    // ---------- Оболочка ----------

    private UIElement BuildPanelShell()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var head = new Grid { Margin = new Thickness(12, 12, 10, 8) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (id, title) in new[] { ("downloads", "Загрузки"), ("passwords", "Пароли"), ("history", "История"), ("bookmarks", "Закладки"), ("settings", "Настройки") })
        {
            var tabId = id;
            var button = new Button { Content = title, Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 0, 3, 0), FontSize = 12, Tag = id };
            button.Click += (_, _) =>
            {
                _panelTab = tabId;
                BuildPanelTab();
            };
            _panelTabButtons.Add(button);
            tabs.Children.Add(button);
        }
        head.Children.Add(tabs);

        var close = Ui.IconButton(Icons.Close, "Закрыть панель (Esc)", () => _panel.Visibility = Visibility.Collapsed, 12);
        close.Width = 30;
        close.Height = 30;
        Grid.SetColumn(close, 1);
        head.Children.Add(close);
        root.Children.Add(head);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _panelBody };
        _panelBody.Margin = new Thickness(12, 4, 12, 14);
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        return root;
    }

    private void OpenPanel(string tab)
    {
        _panelTab = tab;
        _panel.Visibility = Visibility.Visible;
        BuildPanelTab();
    }

    private void TogglePanel(string tab)
    {
        if (_panel.Visibility == Visibility.Visible && _panelTab == tab)
        {
            _panel.Visibility = Visibility.Collapsed;
            return;
        }
        OpenPanel(tab);
    }

    private void BuildPanelTab()
    {
        foreach (var button in _panelTabButtons)
        {
            var active = (string?)button.Tag == _panelTab;
            button.SetResourceReference(BackgroundProperty, active ? "Bg4" : "Bg2");
            button.SetResourceReference(ForegroundProperty, active ? "Text" : "TextSoft");
        }

        _panelBody.Children.Clear();
        _downloadRows.Clear();
        switch (_panelTab)
        {
            case "downloads": BuildDownloads(); break;
            case "passwords": BuildPasswords(); break;
            case "history": BuildHistory(); break;
            case "bookmarks": BuildBookmarks(); break;
            default: BuildSettings(); break;
        }
    }

    // ---------- Общие элементы ----------

    private static TextBlock Note(string text, double size = 12, string brush = "TextMuted", FontWeight? weight = null, Thickness? margin = null)
    {
        var block = Ui.Text(text, size, brush, weight, margin ?? new Thickness(0, 0, 0, 10));
        block.TextWrapping = TextWrapping.Wrap;
        return block;
    }

    private static TextBlock Line(string text, double size = 12, string brush = "TextMuted", FontWeight? weight = null)
    {
        var block = Ui.Text(text, size, brush, weight);
        block.TextTrimming = TextTrimming.CharacterEllipsis;
        return block;
    }

    private TextBox SearchBox(Action<string> changed)
    {
        var box = new TextBox { Height = 34, Margin = new Thickness(0, 0, 0, 10), ToolTip = "Поиск" };
        box.TextChanged += (_, _) => changed(box.Text);
        return box;
    }

    // ---------- Загрузки ----------

    private void OnDownloadsChanged()
    {
        UpdateDownloadBadge();
        if (_panel.Visibility == Visibility.Visible && _panelTab == "downloads") BuildPanelTab();
    }

    private void OnDownloadsProgress()
    {
        UpdateDownloadBadge();
        if (_panel.Visibility != Visibility.Visible || _panelTab != "downloads") return;
        foreach (var row in _downloadRows.Values) UpdateDownloadRow(row);
    }

    private void UpdateDownloadBadge() =>
        _downloadBadge.Visibility = _downloads.ActiveCount > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void BuildDownloads()
    {
        var settings = App.Settings;
        var folder = Note("Папка загрузок: " + settings.EffectiveDownloadFolder, 12, "TextMuted", null, new Thickness(0, 0, 0, 8));
        _panelBody.Children.Add(folder);

        var buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        buttons.Children.Add(Ui.TextButton("Изменить папку", ChooseDownloadFolder));
        buttons.Children.Add(Ui.TextButton("Открыть папку", () =>
        {
            try
            {
                var path = settings.EffectiveDownloadFolder;
                System.IO.Directory.CreateDirectory(path);
                Process.Start("explorer.exe", $"\"{path}\"");
            }
            catch (Exception ex) { Log.Error("Panel.OpenFolder", ex); }
        }));
        buttons.Children.Add(Ui.TextButton("Очистить список", () => _downloads.ClearFinished()));
        _panelBody.Children.Add(buttons);

        if (_downloads.Items.Count == 0)
        {
            _panelBody.Children.Add(Note("Загрузок пока нет. Когда ты скачаешь файл, он появится здесь со скоростью, размером и оставшимся временем."));
            return;
        }

        foreach (var item in _downloads.Items) _panelBody.Children.Add(BuildDownloadRow(item));
    }

    private void ChooseDownloadFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Папка для загрузок" };
        var current = App.Settings.EffectiveDownloadFolder;
        if (System.IO.Directory.Exists(current)) dialog.InitialDirectory = current;

        if (dialog.ShowDialog(this) != true) return;
        App.Settings.DownloadFolder = dialog.FolderName;
        App.Settings.Save();
        if (_panel.Visibility == Visibility.Visible) BuildPanelTab();
    }

    private UIElement BuildDownloadRow(DownloadItem item)
    {
        var ui = new DownloadRowUi { Item = item };
        var stack = new StackPanel();

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = Ui.Icon(Icons.Doc, 20, "TextSoft", 1.3);
        icon.Margin = new Thickness(0, 0, 10, 0);
        top.Children.Add(icon);

        var name = Line(item.FileName, 13, "Text", FontWeights.SemiBold);
        name.ToolTip = item.FilePath;
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 1);
        top.Children.Add(name);

        var remove = Ui.IconButton(Icons.Close, "Убрать из списка (активная загрузка будет отменена)", () => _downloads.Remove(item), 11);
        remove.Width = 26;
        remove.Height = 26;
        Grid.SetColumn(remove, 2);
        top.Children.Add(remove);
        stack.Children.Add(top);

        ui.Bar = new ProgressBar { Minimum = 0, Maximum = 100, Margin = new Thickness(0, 10, 0, 0) };
        ui.Bar.SetResourceReference(StyleProperty, "SlimProgress");
        stack.Children.Add(ui.Bar);

        ui.Info = Note("", 12, "TextMuted", null, new Thickness(0, 8, 0, 0));
        stack.Children.Add(ui.Info);

        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        switch (item.State)
        {
            case DownloadState.Active:
                actions.Children.Add(Ui.TextButton("Пауза", () => _downloads.Pause(item)));
                actions.Children.Add(Ui.TextButton("Отменить", () => _downloads.Cancel(item)));
                break;
            case DownloadState.Paused:
                actions.Children.Add(Ui.TextButton("Продолжить", () => _downloads.Resume(item), accent: true));
                actions.Children.Add(Ui.TextButton("Отменить", () => _downloads.Cancel(item)));
                break;
            case DownloadState.Completed:
                actions.Children.Add(Ui.TextButton("Открыть", () => DownloadsManager.Open(item), accent: true));
                actions.Children.Add(Ui.TextButton("Показать в папке", () => DownloadsManager.ShowInFolder(item)));
                break;
        }
        if (actions.Children.Count > 0) stack.Children.Add(actions);

        _downloadRows[item] = ui;
        UpdateDownloadRow(ui);
        return Ui.Card(stack);
    }

    private static void UpdateDownloadRow(DownloadRowUi ui)
    {
        var item = ui.Item;
        var live = item.State is DownloadState.Active or DownloadState.Paused;
        ui.Bar.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
        ui.Bar.Value = item.Fraction * 100;

        var size = item.Total > 0 ? $"{Ui.FormatBytes(item.Received)} из {Ui.FormatBytes(item.Total)}" : Ui.FormatBytes(item.Received);
        ui.Info.Text = item.State switch
        {
            DownloadState.Active => size
                + (item.Speed > 1 ? " • " + Ui.FormatSpeed(item.Speed) : "")
                + (item.Eta is { } eta ? " • осталось " + Ui.FormatEta(eta) : item.Total <= 0 ? " • размер неизвестен" : ""),
            DownloadState.Paused => "Пауза • " + size,
            DownloadState.Completed => "Готово • " + Ui.FormatBytes(item.Total > 0 ? item.Total : item.Received),
            DownloadState.Failed => "Не удалось скачать файл",
            _ => "Отменено"
        };
    }

    // ---------- Пароли ----------

    private void BuildPasswords()
    {
        _panelBody.Children.Add(Note("Пароли хранятся только на этом ПК в зашифрованном виде (шифрование Windows). В интернет они не отправляются."));

        var list = new StackPanel();
        void Render(string filter)
        {
            list.Children.Clear();
            var items = App.Vault.Logins.Logins
                .Where(l => string.IsNullOrWhiteSpace(filter) || l.Host.Contains(filter, StringComparison.OrdinalIgnoreCase) || l.User.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .OrderBy(l => l.Host).ThenBy(l => l.User).ToList();

            if (items.Count == 0)
                list.Children.Add(Note(App.Vault.Logins.Logins.Count == 0 ? "Пока нет сохранённых паролей. Войди на сайт, и Nova предложит сохранить пароль." : "Ничего не найдено."));

            foreach (var login in items)
            {
                var password = login.Password;
                var shown = false;
                var value = Line("••••••••", 12, "TextSoft");

                var texts = new StackPanel();
                texts.Children.Add(Line(login.Host, 13, "Text", FontWeights.SemiBold));
                texts.Children.Add(Line(string.IsNullOrWhiteSpace(login.User) ? "(без логина)" : login.User, 12, "TextMuted"));
                texts.Children.Add(value);

                var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                var show = Ui.TextButton("Показать", () => { });
                show.Click += (_, _) =>
                {
                    shown = !shown;
                    value.Text = shown ? password : "••••••••";
                    show.Content = shown ? "Скрыть" : "Показать";
                };
                actions.Children.Add(show);
                actions.Children.Add(Ui.TextButton("Копировать", () => CopySecret(password)));
                actions.Children.Add(Ui.TextButton("Удалить", () =>
                {
                    if (!ConfirmWindow.Ask(this, "Удалить пароль?", $"Сохранённый пароль для {login.Host} будет удалён.", "Удалить")) return;
                    App.Vault.Logins.Logins.Remove(login);
                    App.Vault.SaveLogins();
                    Render(filter);
                }));
                texts.Children.Add(actions);
                list.Children.Add(Ui.Card(texts));
            }
        }

        _panelBody.Children.Add(SearchBox(Render));
        _panelBody.Children.Add(list);
        Render("");

        if (App.Vault.Logins.Never.Count > 0)
        {
            var never = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            never.Children.Add(Ui.Text($"Сайтов-исключений: {App.Vault.Logins.Never.Count}   ", 12, "TextMuted"));
            never.Children.Add(Ui.TextButton("Сбросить", () =>
            {
                App.Vault.Logins.Never.Clear();
                App.Vault.SaveLogins();
                BuildPanelTab();
            }));
            _panelBody.Children.Add(never);
        }
    }

    private static void CopySecret(string secret)
    {
        try
        {
            Clipboard.SetText(secret);
            // Через полминуты буфер очищается, чтобы пароль не лежал в нём дольше нужного
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try { if (Clipboard.GetText() == secret) Clipboard.Clear(); } catch { /* буфер занят */ }
            };
            timer.Start();
        }
        catch
        {
            // буфер обмена занят другой программой
        }
    }

    // ---------- История ----------

    private void BuildHistory()
    {
        var head = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(Ui.Text(App.Settings.SaveHistory ? "Хранится в зашифрованном виде.   " : "Сохранение истории выключено в настройках.   ", 12, "TextMuted"));
        head.Children.Add(Ui.TextButton("Очистить всё", () =>
        {
            if (!ConfirmWindow.Ask(this, "Очистить историю?", "Все записи истории будут удалены.", "Очистить")) return;
            App.Vault.ClearHistory();
            BuildPanelTab();
        }));
        _panelBody.Children.Add(head);

        var list = new StackPanel();
        void Render(string filter)
        {
            list.Children.Clear();
            var items = App.Vault.History.AsEnumerable().Reverse()
                .Where(h => string.IsNullOrWhiteSpace(filter) || h.Title.Contains(filter, StringComparison.OrdinalIgnoreCase) || h.Url.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .Take(200).ToList();

            if (items.Count == 0) list.Children.Add(Note("История пуста."));
            foreach (var entry in items)
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var texts = new StackPanel { Cursor = Cursors.Hand, Background = Brushes.Transparent };
                texts.Children.Add(Line(string.IsNullOrWhiteSpace(entry.Title) ? entry.Url : entry.Title, 13, "Text", FontWeights.SemiBold));
                texts.Children.Add(Line($"{entry.Time:dd.MM HH:mm}  •  {entry.Url}", 11));
                var url = entry.Url;
                texts.MouseLeftButtonUp += (_, _) => OpenInCurrentTab(url);
                row.Children.Add(texts);

                var delete = Ui.IconButton(Icons.Close, "Удалить запись", () =>
                {
                    App.Vault.History.Remove(entry);
                    App.Vault.SaveHistory(force: true);
                    Render(filter);
                }, 11);
                delete.Width = 26;
                delete.Height = 26;
                Grid.SetColumn(delete, 1);
                row.Children.Add(delete);
                list.Children.Add(Ui.Card(row));
            }
        }

        _panelBody.Children.Add(SearchBox(Render));
        _panelBody.Children.Add(list);
        Render("");
    }

    private void OpenInCurrentTab(string url)
    {
        if (_active == null) OpenTab(url);
        else NavigateActive(url);
    }

    // ---------- Закладки ----------

    private void BuildBookmarks()
    {
        _panelBody.Children.Add(Note("Нажми на звёздочку в адресной строке (Ctrl+D), чтобы добавить страницу."));

        if (App.Vault.Bookmarks.Count == 0) _panelBody.Children.Add(Note("Закладок пока нет."));
        foreach (var bookmark in App.Vault.Bookmarks.ToList())
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var texts = new StackPanel { Cursor = Cursors.Hand, Background = Brushes.Transparent };
            texts.Children.Add(Line(bookmark.Title, 13, "Text", FontWeights.SemiBold));
            texts.Children.Add(Line(bookmark.Url, 11));
            var url = bookmark.Url;
            texts.MouseLeftButtonUp += (_, _) => OpenInCurrentTab(url);
            row.Children.Add(texts);

            var delete = Ui.IconButton(Icons.Close, "Удалить закладку", () =>
            {
                App.Vault.Bookmarks.Remove(bookmark);
                App.Vault.SaveBookmarks();
                UpdateStar();
                BuildPanelTab();
            }, 11);
            delete.Width = 26;
            delete.Height = 26;
            Grid.SetColumn(delete, 1);
            row.Children.Add(delete);
            _panelBody.Children.Add(Ui.Card(row));
        }
    }

    // ---------- Настройки ----------

    private void AddSection(string title) =>
        _panelBody.Children.Add(Ui.Text(title, 11, "TextMuted", FontWeights.Bold, new Thickness(2, 14, 0, 8)));

    private void AddToggle(string title, string description, bool value, Action<bool> changed)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var texts = new StackPanel { Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(title, 13, "Text", FontWeights.SemiBold));
        texts.Children.Add(Note(description, 12, "TextMuted", null, new Thickness(0, 3, 0, 0)));
        grid.Children.Add(texts);

        var box = new CheckBox { IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
        box.SetResourceReference(StyleProperty, "ToggleSwitch");
        box.Click += (_, _) => changed(box.IsChecked == true);
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);

        _panelBody.Children.Add(Ui.Card(grid));
    }

    private void AddChoice(string title, string description, string[] options, string current, Action<string> changed)
    {
        var stack = new StackPanel();
        stack.Children.Add(Ui.Text(title, 13, "Text", FontWeights.SemiBold));
        stack.Children.Add(Note(description, 12, "TextMuted", null, new Thickness(0, 3, 0, 8)));

        var group = Guid.NewGuid().ToString();
        var row = new WrapPanel();
        foreach (var option in options)
        {
            var radio = new RadioButton { Content = option, GroupName = group, IsChecked = option == current };
            radio.SetResourceReference(StyleProperty, "Segment");
            var chosen = option;
            radio.Checked += (_, _) => changed(chosen);
            row.Children.Add(radio);
        }
        stack.Children.Add(row);
        _panelBody.Children.Add(Ui.Card(stack));
    }

    private void BuildSettings()
    {
        var s = App.Settings;
        _panelBody.Children.Add(Ui.Text("Настройки Nova", 18, "Text", FontWeights.SemiBold, new Thickness(0, 2, 0, 2)));

        AddSection("ВКЛАДКИ");
        AddToggle("Закреплять панель вкладок", "Выключи, и панель будет скрываться и выезжать у левого края окна. Страница подстраивается под неё.", s.SidebarPinned, on => SetSidebarPinned(on));
        AddToggle("Сохранять вкладки при следующем запуске", "При запуске вернутся вкладки, которые были открыты при закрытии Nova. Они загружаются только когда ты на них переключаешься.", s.RestoreTabs, on =>
        {
            s.RestoreTabs = on;
            s.Save();
        });

        AddSection("ПОИСК");
        AddChoice("Поисковая система", "Её открывает стартовая страница и адресная строка.", SearchEngines.All.Select(e => e.Name).ToArray(), SearchEngines.Current.Name, name =>
        {
            s.SearchEngine = name;
            s.Save();
        });

        AddSection("ЗАГРУЗКИ");
        var folderCard = new StackPanel();
        folderCard.Children.Add(Ui.Text("Папка загрузок", 13, "Text", FontWeights.SemiBold));
        folderCard.Children.Add(Note(s.EffectiveDownloadFolder, 12, "TextMuted", null, new Thickness(0, 3, 0, 8)));
        var folderButtons = new WrapPanel();
        folderButtons.Children.Add(Ui.TextButton("Выбрать папку", ChooseDownloadFolder));
        if (!string.IsNullOrWhiteSpace(s.DownloadFolder))
        {
            folderButtons.Children.Add(Ui.TextButton("Вернуть стандартную", () =>
            {
                s.DownloadFolder = "";
                s.Save();
                BuildPanelTab();
            }));
        }
        folderCard.Children.Add(folderButtons);
        _panelBody.Children.Add(Ui.Card(folderCard));
        AddToggle("Спрашивать, куда сохранять каждый файл", "Перед каждой загрузкой откроется окно выбора места и имени файла.", s.AskWhereToSave, on =>
        {
            s.AskWhereToSave = on;
            s.Save();
        });

        AddSection("ПРИВАТНОСТЬ");
        AddToggle("Блокировать трекеры и рекламу", "Реклама и трекеры не загружаются, рекламные блоки прячутся, на YouTube реклама вырезается. Сайты получают сигнал «не отслеживать».", s.BlockTrackers, on =>
        {
            s.BlockTrackers = on;
            s.Save();
            OnBlockerChanged();
        });
        AddToggle("Предлагать сохранять пароли", "Пароли хранятся только на этом ПК и шифруются средствами Windows.", s.SavePasswords, on =>
        {
            s.SavePasswords = on;
            s.Save();
        });
        AddToggle("Сохранять историю", "Тоже в зашифрованном виде. Выключи, и посещённые страницы не будут запоминаться.", s.SaveHistory, on =>
        {
            s.SaveHistory = on;
            s.Save();
        });

        AddSection("ПАМЯТЬ");
        AddToggle("Усыплять неиспользуемые вкладки", "Вкладки, которыми давно не пользовались, и свёрнутое окно отдают память системе.", s.LowMemory, on =>
        {
            s.LowMemory = on;
            s.Save();
        });

        AddSection("ДАННЫЕ");
        var data = new WrapPanel();
        data.Children.Add(Ui.TextButton("Очистить куки и кэш", async () => await ClearSiteDataAsync()));
        _panelBody.Children.Add(Ui.Card(data));
    }

    private async Task ClearSiteDataAsync()
    {
        var core = _tabs.Select(t => t.Web?.CoreWebView2).FirstOrDefault(c => c != null);
        if (core == null) return;
        if (!ConfirmWindow.Ask(this, "Очистить куки и кэш?", "Тебя разлогинит на сайтах. Пароли, история и закладки останутся.", "Очистить")) return;
        try
        {
            await core.Profile.ClearBrowsingDataAsync();
            _active?.Web?.Reload();
        }
        catch (Exception ex)
        {
            Log.Error("Panel.ClearData", ex);
        }
    }
}
