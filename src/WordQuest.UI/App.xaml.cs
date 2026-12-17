using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using WordQuest.Infrastructure;
using WordQuest.Infrastructure.Data;
using WordQuest.UI.Services;
using WordQuest.UI.Theme;
using WordQuest.UI.ViewModels;

namespace WordQuest.UI;

public partial class App : System.Windows.Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error(args.ExceptionObject as Exception, "Необроблена помилка");

        AppPaths.EnsureDirectories();
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(AppPaths.LogDirectory, "wordquest-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        try
        {
            var services = new ServiceCollection();
            services.AddLogging(builder =>
            {
                builder.SetMinimumLevel(LogLevel.Information);
                builder.AddSerilog(Log.Logger, dispose: false);
            });
            services.AddWordQuestInfrastructure();

            // Сервіси та моделі представлення UI.
            services.AddSingleton<SoundService>();
            services.AddSingleton<AppSession>();
            services.AddSingleton<MainViewModel>();
            services.AddSingleton<INavigator>(sp => sp.GetRequiredService<MainViewModel>());
            services.AddSingleton<DashboardViewModel>();
            services.AddSingleton<DecksViewModel>();
            services.AddSingleton<StudyViewModel>();
            services.AddSingleton<GamesViewModel>();
            services.AddSingleton<ImportViewModel>();
            services.AddSingleton<AchievementsViewModel>();
            services.AddSingleton<StatisticsViewModel>();
            services.AddSingleton<ShopViewModel>();
            services.AddSingleton<SettingsViewModel>();

            Services = services.BuildServiceProvider();
            ThemeManager.Apply(ThemeManager.DefaultTheme);

            var main = Services.GetRequiredService<MainViewModel>();
            main.Initialize();

            var window = new MainWindow { DataContext = main };
            MainWindow = window;
            window.Show();
            Log.Information("WordQuest запущено. Дані: {DataDirectory}", AppPaths.DataDirectory);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Не вдалося запустити застосунок");
            MessageBox.Show("Не вдалося запустити WordQuest:\n" + ex.Message, "WordQuest", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Необроблена помилка інтерфейсу");
        MessageBox.Show("Сталася помилка:\n" + e.Exception.Message, "WordQuest", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("WordQuest завершує роботу");
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
