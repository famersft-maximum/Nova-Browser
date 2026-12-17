using System.IO;
using System.Windows;
using System.Windows.Media.Animation;

namespace Nova;

public partial class App : Application
{
    public static NovaSettings Settings { get; private set; } = new();
    public static NovaVault Vault { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Все анимации идут ровно на 60 кадров/с: стабильный темп без рывков
        try
        {
            Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata(60));
        }
        catch
        {
            // метаданные уже заданы
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unhandled", args.Exception);
            args.Handled = true;
        };

        Settings = NovaSettings.Load();
        Vault = new NovaVault();

        var window = new NovaWindow();
        MainWindow = window;
        window.Show();
    }
}

/// <summary>Простой журнал ошибок в папке данных Nova.</summary>
internal static class Log
{
    public static void Error(string where, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(NovaSettings.DataDir);
            File.AppendAllText(Path.Combine(NovaSettings.DataDir, "nova.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}: {ex}{Environment.NewLine}");
        }
        catch
        {
            // журнал недоступен — не мешаем работе
        }
    }
}
