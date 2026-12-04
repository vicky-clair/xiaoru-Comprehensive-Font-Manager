using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;
using ZhiTi.App.ViewModels;
using ZhiTi.Application;
using ZhiTi.Core.Interfaces;

namespace ZhiTi.App;

/// <summary>
/// Xiaoru Comprehensive Font Manager 应用程序入口：初始化依赖注入宿主、本地 SQLite 数据库与全局异常日志记录。
/// </summary>
public partial class App : Microsoft.UI.Xaml.Application
{
    private Window? _mainWindow;

    public static IHost Host { get; } = Microsoft.Extensions.Hosting.Host
        .CreateDefaultBuilder()
        .ConfigureServices((_, services) =>
        {
            services.AddZhiTiCoreServices();
            services.AddSingleton<MainViewModel>();
        })
        .Build();

    public static T GetService<T>() where T : notnull => Host.Services.GetRequiredService<T>();

    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("AppDomain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => LogCrash("TaskScheduler", e.Exception);
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            await Host.StartAsync();
            var repo = GetService<IFontRepository>();
            await repo.InitializeAsync();

            _mainWindow = new MainWindow();
            _mainWindow.Activate();
        }
        catch (Exception ex)
        {
            LogCrash("OnLaunched", ex);
            throw;
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        LogCrash("XamlUnhandled", e.Exception);
    }

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZhiTiFontManager");
            Directory.CreateDirectory(dir);
            string logPath = Path.Combine(dir, "crash.log");
            File.AppendAllText(logPath, $"[{DateTimeOffset.Now:O}] ({source}) {ex}\r\n\r\n");
        }
        catch { }
    }
}
