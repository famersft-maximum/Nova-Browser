using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Nova;

public sealed class SavedLogin
{
    public string Host { get; set; } = "";
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime LastUsed { get; set; } = DateTime.Now;
}

public sealed class LoginsData
{
    public List<SavedLogin> Logins { get; set; } = new();
    /// <summary>Сайты, для которых пароли сохранять не предлагать.</summary>
    public List<string> Never { get; set; } = new();
}

public sealed class HistoryEntry
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime Time { get; set; } = DateTime.Now;
}

public sealed class BookmarkEntry
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
}

/// <summary>
/// Файл, зашифрованный средствами Windows (DPAPI): ключ привязан к твоей учётной записи Windows.
/// Данные никуда не отправляются, а скопированный на другой ПК файл не открыть.
/// </summary>
public sealed class EncryptedStore<T> where T : class, new()
{
    private readonly string _path;
    private readonly byte[] _entropy;
    private readonly object _gate = new();

    public EncryptedStore(string path, string purpose)
    {
        _path = path;
        _entropy = Encoding.UTF8.GetBytes("Nova.Browser." + purpose);
    }

    public T Load()
    {
        try
        {
            lock (_gate)
            {
                if (!File.Exists(_path)) return new T();
                var raw = ProtectedData.Unprotect(File.ReadAllBytes(_path), _entropy, DataProtectionScope.CurrentUser);
                return JsonSerializer.Deserialize<T>(raw) ?? new T();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Vault.Load", ex);
            return new T();
        }
    }

    public void Save(T data)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var raw = JsonSerializer.SerializeToUtf8Bytes(data);
                File.WriteAllBytes(_path, ProtectedData.Protect(raw, _entropy, DataProtectionScope.CurrentUser));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Vault.Save", ex);
        }
    }
}

/// <summary>Пароли, история и закладки. Всё хранится зашифрованным.</summary>
public sealed class NovaVault
{
    private readonly EncryptedStore<LoginsData> _loginsStore;
    private readonly EncryptedStore<List<HistoryEntry>> _historyStore;
    private readonly EncryptedStore<List<BookmarkEntry>> _bookmarkStore;

    public LoginsData Logins { get; }
    public List<HistoryEntry> History { get; }
    public List<BookmarkEntry> Bookmarks { get; }

    private bool _historyDirty;
    private DateTime _lastHistorySave = DateTime.MinValue;

    public NovaVault()
    {
        var folder = Path.Combine(NovaSettings.DataDir, "Vault");
        _loginsStore = new(Path.Combine(folder, "logins.bin"), "logins");
        _historyStore = new(Path.Combine(folder, "history.bin"), "history");
        _bookmarkStore = new(Path.Combine(folder, "bookmarks.bin"), "bookmarks");

        Logins = _loginsStore.Load();
        History = _historyStore.Load();
        Bookmarks = _bookmarkStore.Load();
    }

    public void SaveLogins() => _loginsStore.Save(Logins);
    public void SaveBookmarks() => _bookmarkStore.Save(Bookmarks);

    /// <summary>История пишется не чаще раза в несколько секунд, чтобы не нагружать диск на каждый переход.</summary>
    public void SaveHistory(bool force = false)
    {
        _historyDirty = true;
        if (!force && (DateTime.Now - _lastHistorySave).TotalSeconds < 8) return;
        _lastHistorySave = DateTime.Now;
        _historyDirty = false;
        _historyStore.Save(History);
    }

    public void Flush()
    {
        if (_historyDirty) SaveHistory(force: true);
    }

    public void ClearHistory()
    {
        History.Clear();
        SaveHistory(force: true);
    }

    public void AddHistory(string url, string title)
    {
        if (History.Count > 0 && History[^1].Url == url && (DateTime.Now - History[^1].Time).TotalSeconds < 10) return;
        History.Add(new HistoryEntry { Url = url, Title = title, Time = DateTime.Now });
        if (History.Count > 5000) History.RemoveRange(0, History.Count - 5000);
        SaveHistory();
    }

    public SavedLogin? FindLogin(string host) =>
        Logins.Logins.Where(l => l.Host.Equals(host, StringComparison.OrdinalIgnoreCase)).OrderByDescending(l => l.LastUsed).FirstOrDefault();

    public bool IsBookmarked(string url) => Bookmarks.Any(b => b.Url == url);
}
