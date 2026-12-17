using System.IO;
using System.Text.Json;

namespace Nova;

public sealed class SavedTab
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
}

/// <summary>Поисковые системы: адрес страницы поиска и имя параметра запроса.</summary>
public static class SearchEngines
{
    public static readonly (string Name, string Action, string Param)[] All =
    {
        ("Google", "https://www.google.com/search", "q"),
        ("DuckDuckGo", "https://duckduckgo.com/", "q"),
        ("Bing", "https://www.bing.com/search", "q"),
        ("Яндекс", "https://yandex.ru/search/", "text")
    };

    public static (string Name, string Action, string Param) Current
    {
        get
        {
            foreach (var engine in All)
                if (engine.Name == App.Settings.SearchEngine) return engine;
            return All[0];
        }
    }

    public static string SearchUrl(string query) =>
        $"{Current.Action}?{Current.Param}={Uri.EscapeDataString(query)}";
}

public sealed class NovaSettings
{
    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nova");
    private static string FilePath => Path.Combine(DataDir, "settings.json");

    // Вкладки
    public bool SidebarPinned { get; set; } = true;
    public int SidebarWidth { get; set; } = 268;
    public bool RestoreTabs { get; set; } = true;
    public List<SavedTab> SavedTabs { get; set; } = new();
    public int SavedActiveTab { get; set; }

    // Поиск
    public string SearchEngine { get; set; } = "Google";

    // Приватность
    public bool BlockTrackers { get; set; } = true;
    public bool SavePasswords { get; set; } = true;
    public bool SaveHistory { get; set; } = true;
    public bool LowMemory { get; set; } = true;

    // Загрузки
    public string DownloadFolder { get; set; } = "";
    public bool AskWhereToSave { get; set; }

    /// <summary>Папка загрузок: выбранная в настройках или стандартная «Загрузки».</summary>
    public string EffectiveDownloadFolder =>
        !string.IsNullOrWhiteSpace(DownloadFolder)
            ? DownloadFolder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public static NovaSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<NovaSettings>(File.ReadAllText(FilePath)) ?? new NovaSettings();
        }
        catch (Exception ex)
        {
            Log.Error("Settings.Load", ex);
        }
        return new NovaSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Log.Error("Settings.Save", ex);
        }
    }
}
