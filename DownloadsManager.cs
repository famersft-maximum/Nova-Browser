using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Nova;

public enum DownloadState { Active, Paused, Completed, Failed, Canceled }

public sealed class DownloadItem
{
    public string FileName { get; set; } = "";
    public string FilePath { get; set; } = "";
    public long Total { get; set; }
    public long Received { get; set; }
    public double Speed { get; set; }
    public DownloadState State { get; set; } = DownloadState.Active;
    public DateTime Started { get; set; } = DateTime.Now;
    public CoreWebView2DownloadOperation? Operation { get; set; }

    internal bool CancelRequested;
    internal long LastBytes;
    internal DateTime LastTick = DateTime.Now;

    public double Fraction => Total > 0 ? Math.Clamp((double)Received / Total, 0, 1) : 0;

    /// <summary>Примерное оставшееся время: по текущей скорости. Неизвестно, пока не знаем размер файла или скорость.</summary>
    public TimeSpan? Eta => State == DownloadState.Active && Speed > 1 && Total > Received && Total > 0
        ? TimeSpan.FromSeconds((Total - Received) / Speed)
        : null;
}

/// <summary>Собственный список загрузок: скорость, оставшееся время, размер, пауза, отмена. Папку выбирают в настройках.</summary>
public sealed class DownloadsManager
{
    private sealed class StoredDownload
    {
        public string FileName { get; set; } = "";
        public string FilePath { get; set; } = "";
        public long Size { get; set; }
        public DateTime Time { get; set; }
    }

    private static string StorePath => Path.Combine(NovaSettings.DataDir, "downloads.json");

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    public List<DownloadItem> Items { get; } = new();

    /// <summary>Список изменился: добавлена, завершена или удалена загрузка.</summary>
    public event Action? ListChanged;

    /// <summary>Каждые полсекунды, пока что-то качается: обновились скорость и прогресс.</summary>
    public event Action? Progress;

    public int ActiveCount => Items.Count(i => i.State is DownloadState.Active or DownloadState.Paused);

    public DownloadsManager()
    {
        _timer.Tick += (_, _) => Tick();
        LoadHistory();
    }

    // ---------- Начало загрузки ----------

    public void Handle(CoreWebView2DownloadStartingEventArgs e, Window owner)
    {
        // Показываем свой список вместо встроенного окна загрузок
        e.Handled = true;

        try
        {
            var suggested = Path.GetFileName(e.ResultFilePath);
            if (string.IsNullOrWhiteSpace(suggested)) suggested = "download";

            var folder = App.Settings.EffectiveDownloadFolder;
            string target;

            if (App.Settings.AskWhereToSave)
            {
                var dialog = new SaveFileDialog { FileName = suggested, Title = "Куда сохранить файл", InitialDirectory = Directory.Exists(folder) ? folder : null };
                if (dialog.ShowDialog(owner) != true)
                {
                    e.Cancel = true;
                    return;
                }
                target = dialog.FileName;
            }
            else
            {
                Directory.CreateDirectory(folder);
                target = Unique(Path.Combine(folder, suggested));
            }

            e.ResultFilePath = target;

            var operation = e.DownloadOperation;
            var item = new DownloadItem
            {
                FileName = Path.GetFileName(target),
                FilePath = target,
                Operation = operation,
                Total = TotalOf(operation),
                Started = DateTime.Now
            };

            operation.BytesReceivedChanged += (_, _) =>
            {
                item.Received = operation.BytesReceived;
                var total = TotalOf(operation);
                if (total > 0) item.Total = total;
            };
            operation.StateChanged += (_, _) => OnStateChanged(item, operation);

            Items.Insert(0, item);
            if (!_timer.IsEnabled) _timer.Start();
            ListChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("Downloads.Handle", ex);
            e.Cancel = true;
        }
    }

    private static long TotalOf(CoreWebView2DownloadOperation operation)
    {
        // Размер может быть неизвестен (тогда 0 или -1)
        object total = operation.TotalBytesToReceive;
        return total is long value && value > 0 ? value : 0;
    }

    private static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        var directory = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(directory, $"{name} ({i}){extension}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    // ---------- Состояние ----------

    private void OnStateChanged(DownloadItem item, CoreWebView2DownloadOperation operation)
    {
        switch (operation.State)
        {
            case CoreWebView2DownloadState.Completed:
                item.State = DownloadState.Completed;
                item.Received = operation.BytesReceived;
                if (item.Total <= 0) item.Total = item.Received;
                item.Speed = 0;
                SaveHistory();
                break;
            case CoreWebView2DownloadState.Interrupted:
                item.Speed = 0;
                if (item.CancelRequested) item.State = DownloadState.Canceled;
                else item.State = operation.CanResume ? DownloadState.Paused : DownloadState.Failed;
                break;
            default:
                item.State = DownloadState.Active;
                break;
        }
        ListChanged?.Invoke();
    }

    private void Tick()
    {
        var now = DateTime.Now;
        foreach (var item in Items)
        {
            if (item.State == DownloadState.Active)
            {
                var seconds = (now - item.LastTick).TotalSeconds;
                if (seconds > 0)
                {
                    var current = (item.Received - item.LastBytes) / seconds;
                    // Сглаживаем, чтобы скорость и время не прыгали
                    item.Speed = item.Speed <= 0 ? current : item.Speed * 0.6 + current * 0.4;
                }
            }
            else if (item.State == DownloadState.Paused)
            {
                item.Speed = 0;
            }
            item.LastBytes = item.Received;
            item.LastTick = now;
        }

        Progress?.Invoke();
        if (ActiveCount == 0) _timer.Stop();
    }

    // ---------- Действия ----------

    public void Pause(DownloadItem item)
    {
        try
        {
            item.Operation?.Pause();
            item.State = DownloadState.Paused;
            item.Speed = 0;
            ListChanged?.Invoke();
        }
        catch (Exception ex) { Log.Error("Downloads.Pause", ex); }
    }

    public void Resume(DownloadItem item)
    {
        try
        {
            item.Operation?.Resume();
            item.State = DownloadState.Active;
            item.LastBytes = item.Received;
            item.LastTick = DateTime.Now;
            if (!_timer.IsEnabled) _timer.Start();
            ListChanged?.Invoke();
        }
        catch (Exception ex) { Log.Error("Downloads.Resume", ex); }
    }

    public void Cancel(DownloadItem item)
    {
        try
        {
            item.CancelRequested = true;
            item.Operation?.Cancel();
            item.State = DownloadState.Canceled;
            item.Speed = 0;
            ListChanged?.Invoke();
        }
        catch (Exception ex) { Log.Error("Downloads.Cancel", ex); }
    }

    public void Remove(DownloadItem item)
    {
        if (item.State is DownloadState.Active or DownloadState.Paused) Cancel(item);
        Items.Remove(item);
        SaveHistory();
        ListChanged?.Invoke();
    }

    public void ClearFinished()
    {
        Items.RemoveAll(i => i.State is DownloadState.Completed or DownloadState.Failed or DownloadState.Canceled);
        SaveHistory();
        ListChanged?.Invoke();
    }

    public static void Open(DownloadItem item)
    {
        try
        {
            if (File.Exists(item.FilePath)) Process.Start(new ProcessStartInfo(item.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Error("Downloads.Open", ex); }
    }

    public static void ShowInFolder(DownloadItem item)
    {
        try
        {
            if (File.Exists(item.FilePath)) Process.Start("explorer.exe", $"/select,\"{item.FilePath}\"");
            else if (Directory.Exists(Path.GetDirectoryName(item.FilePath))) Process.Start("explorer.exe", $"\"{Path.GetDirectoryName(item.FilePath)}\"");
        }
        catch (Exception ex) { Log.Error("Downloads.Show", ex); }
    }

    // ---------- История загрузок ----------

    private void LoadHistory()
    {
        try
        {
            if (!File.Exists(StorePath)) return;
            var stored = JsonSerializer.Deserialize<List<StoredDownload>>(File.ReadAllText(StorePath)) ?? new();
            foreach (var entry in stored)
            {
                Items.Add(new DownloadItem
                {
                    FileName = entry.FileName,
                    FilePath = entry.FilePath,
                    Total = entry.Size,
                    Received = entry.Size,
                    Started = entry.Time,
                    State = DownloadState.Completed
                });
            }
        }
        catch (Exception ex)
        {
            Log.Error("Downloads.Load", ex);
        }
    }

    private void SaveHistory()
    {
        try
        {
            Directory.CreateDirectory(NovaSettings.DataDir);
            var stored = Items.Where(i => i.State == DownloadState.Completed).Take(100)
                .Select(i => new StoredDownload { FileName = i.FileName, FilePath = i.FilePath, Size = i.Total, Time = i.Started }).ToList();
            File.WriteAllText(StorePath, JsonSerializer.Serialize(stored));
        }
        catch (Exception ex)
        {
            Log.Error("Downloads.Save", ex);
        }
    }
}
