// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Reflection;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Contracts.Storage;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Runtime;
using Brightbits.BSH.Engine.Runtime.Ports;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Services.FileCollector;
using Brightbits.BSH.Engine.Storage;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Core.Contracts.Services;
using BSH.MainApp.Core.Services;
using BSH.MainApp.Models;
using BSH.MainApp.Notifications;
using BSH.MainApp.Services;
using BSH.MainApp.ViewModels;
using BSH.MainApp.ViewModels.Windows;
using BSH.MainApp.Views;
using BSH.Service.Shared;
using H.NotifyIcon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Serilog;

namespace BSH.MainApp;

public partial class App : Application
{
    // Built on first GetService call. WinUI can raise OnLaunched before App() assigns fields.
    private static readonly Lazy<IHost> host = new(CreateHost);

    public IHost Host => host.Value;

    public TaskbarIcon? TrayIcon
    {
        get; private set;
    }

    private readonly UnhandledExceptionHandler unhandledExceptionHandler;

    public static T GetService<T>()
        where T : class
    {
        if (host.Value.Services.GetService(typeof(T)) is not T service)
        {
            throw new ArgumentException($"{typeof(T)} needs to be registered in ConfigureServices within App.xaml.cs.");
        }

        return service;
    }

    private static MainWindow? mainWindow;

    public static MainWindow MainWindow => mainWindow ??= new MainWindow();

    public static string DatabaseFile { get; } = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) + @"\Alexosoft\Backup Service Home 3\backupservicehome.bshdb";

    public App()
    {
        // Like WinForms, use German date and number formats. The UI culture is not set, so texts from the
        // engine are English on an English Windows. German is their default for all other languages.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = new System.Globalization.CultureInfo("de-DE");

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
        AppEventLog.Initialize(AppEventLog.GetDirectory(DatabaseFile), "Backup Service Home 4", version);

        var shot = Environment.GetEnvironmentVariable("BSH_SHOT")?.Split('|');
        if (shot != null)
        {
            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = shot[0];
        }

        _ = host.Value;

        InitializeComponent();

        unhandledExceptionHandler = new UnhandledExceptionHandler(
            askContinueAsync: static report => GetService<IPresentationService>().ShowUnexpectedErrorAsync(report),
            exitApplication: ExitAfterUnhandledException,
            showFatalError: NativeMessage.ShowFatalError);

        if (SynchronizationContext.Current is { } uiContext)
        {
            SynchronizationContext.SetSynchronizationContext(new ErrorReportingSynchronizationContext(
                uiContext, exception => _ = unhandledExceptionHandler.HandleAsync(exception)));
        }

        App.GetService<IAppNotificationService>().Initialize();

        UnhandledException += App_UnhandledException;
        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        // Keep the process alive so we can log and surface the error instead of exiting silently.
        e.Handled = true;
        _ = unhandledExceptionHandler.HandleAsync(e.Exception, e.Message);
    }

    private void CurrentDomain_UnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        var exception = e.ExceptionObject as Exception;
        if (e.IsTerminating)
        {
            unhandledExceptionHandler.HandleTerminating(exception);
            return;
        }

        _ = unhandledExceptionHandler.HandleAsync(exception);
    }

    private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        _ = unhandledExceptionHandler.HandleAsync(e.Exception);
    }

    private static void ExitAfterUnhandledException()
    {
        try
        {
            GetService<IOrchestrationService>().StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            // Best-effort shutdown before forced exit.
            Log.Warning(ex, "App.ExitAfterUnhandledException ignored an exception.");
        }

        ExitApplication();
    }

    private static PreviewSingleInstanceGate? previewInstance;

    private static bool foregroundRequested;

    protected async override void OnLaunched(LaunchActivatedEventArgs args)
    {
        base.OnLaunched(args);

        var uiQueue = DispatcherQueue.GetForCurrentThread();
        var autoStart = PreviewLaunch.IsAutoStart(Environment.GetCommandLineArgs());
        var startup = PreviewSingleInstanceGate.Acquire(
            onActivateRequested: () => uiQueue.TryEnqueue(BringPreviewToFront),
            out var gate,
            activateExisting: !autoStart);
        if (PreviewAppStartup.ShouldExit(
            startup,
            autoStart,
            NativeMessage.Show,
            PreviewAppStartup.LocalizedOrFallback))
        {
            ExitApplication();
            return;
        }

        previewInstance = gate;

        var databaseOpened = await PreviewAppStartup.OpenDatabaseAsync(
            DatabaseFile,
            App.GetService<IDbClientFactory>(),
            App.GetService<IConfigurationManager>(),
            App.GetService<IDbMigrationService>(),
            NativeMessage.Show,
            PreviewAppStartup.LocalizedOrFallback);
        if (!databaseOpened)
        {
            ExitApplication();
            return;
        }

        // Create the hidden window on the UI thread before background services use its dispatcher.
        _ = MainWindow;

        // start application
        App.GetService<IStatusService>().Initialize();

        await App.GetService<IOrchestrationService>().InitializeAsync();

        InitializeTrayIcon();

        var updateService = App.GetService<IUpdateService>();
        await updateService.InitializeAsync(OnAutoUpdaterApplicationExit);
        await updateService.MaybeCheckOnStartupAsync();

        App.GetService<IActivationService>().ActivateForLaunch(args, showWindow: !autoStart || foregroundRequested);

        var shot = Environment.GetEnvironmentVariable("BSH_SHOT")?.Split('|');
        if (shot != null)
        {
            MainWindow.AppWindow.MoveAndResize(new global::Windows.Graphics.RectInt32(0, 0, 1024, 720));
            await Task.Delay(4000);
            var presentation = App.GetService<IPresentationService>();
            switch (shot[1])
            {
                case "delete":
                    _ = presentation.ShowDeleteBackupWindowAsync();
                    break;
                case "ftp":
                    _ = presentation.ShowMessageBoxAsync("MsgBox_Ftp_Unuccessful_Title".GetLocalizedOrKey(), "MsgBox_Ftp_Unuccessful_Text".GetLocalizedOrKey(), null, severity: MessageSeverity.Error);
                    break;
                case "about":
                    _ = presentation.ShowAboutWindowAsync();
                    break;
                case "mediatype":
                    _ = presentation.ShowMessageBoxAsync("MsgBox_MediaType_NotChanged_Title".GetLocalizedOrKey(), string.Format("MsgBox_MediaType_NotChanged_Text".GetLocalizedOrKey(), "MsgBox_MediaType_NotChanged_MediumNotReady".GetLocalizedOrKey()), null, severity: MessageSeverity.Warning);
                    break;
                case "long":
                    _ = presentation.ShowMessageBoxAsync("Long text", string.Join("\n", Enumerable.Range(1, 80).Select(line => $"Line {line} of a very long message")), null);
                    break;
                case "trayDelete":
                    MainWindow.AppWindow.Hide();
                    _ = presentation.ShowDeleteBackupWindowAsync();
                    break;
                case "trayError":
                    MainWindow.AppWindow.Hide();
                    ThrowForShot();
                    break;
                case "eventError":
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                    timer.Tick += (_, _) =>
                    {
                        timer.Stop();
                        throw new IOException("Error in a XAML event.");
                    };
                    timer.Start();
                    break;
                case "error":
                    ThrowForShot();
                    break;
                case "errorDetails":
                    var report = new UnexpectedErrorReport(new IOException("The process cannot access the file 'D:\\Backups\\backup.bshdb' because it is being used by another process.", new InvalidOperationException("inner problem")), null, "4.0.0.0", DateTime.Now);
                    var model = MessageViewModel.ForUnexpectedError(report);
                    _ = new BSH.MainApp.Windows.MessageWindow(model).ShowDialogAsync();
                    await Task.Delay(3000);
                    model.ToggleDetailsCommand.Execute(null);
                    break;
                case "fatal":
                    new Thread(() => throw new IOException("There is not enough space on the disk.")).Start();
                    break;
            }
        }
    }

    private static async void ThrowForShot()
    {
        await Task.Delay(500);
        throw new IOException("The process cannot access the file 'D:\\Backups\\backup.bshdb' because it is being used by another process.");
    }

    private static void BringPreviewToFront()
    {
        var window = mainWindow;
        if (window == null)
        {
            foregroundRequested = true;
            return;
        }

        try
        {
            window.AppWindow.Show();
            window.Activate();
            window.AppWindow.MoveInZOrderAtTop();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not bring the Preview window to the front.");
        }
    }

    private static void OnAutoUpdaterApplicationExit()
    {
        try
        {
            App.GetService<IOrchestrationService>().StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            // Best-effort shutdown before updater exit.
            Log.Warning(ex, "App.OnAutoUpdaterApplicationExit ignored an exception.");
        }

        ExitApplication();
    }

    private void InitializeTrayIcon()
    {
        var exitApplicationCommand = (XamlUICommand)Resources["ExitApplicationCommand"];
        exitApplicationCommand.ExecuteRequested += ExitApplicationCommand_ExecuteRequested;

        var showBrowserWindowCommand = (XamlUICommand)Resources["ShowBrowserWindowCommand"];
        showBrowserWindowCommand.ExecuteRequested += ShowBrowserWindowCommand_ExecuteRequested;

        var showMainWindowCommand = (XamlUICommand)Resources["ShowMainWindowCommand"];
        showMainWindowCommand.ExecuteRequested += ShowMainWindowCommand_ExecuteRequested;

        var startManualBackupCommand = (XamlUICommand)Resources["StartManualBackupCommand"];
        startManualBackupCommand.ExecuteRequested += StartManualBackupCommand_ExecuteRequested;

        var startManualBackupExtendedCommand = (XamlUICommand)Resources["StartManualBackupExtendedCommand"];
        startManualBackupExtendedCommand.ExecuteRequested += startManualBackupExtendedCommand_ExecuteRequested;

        TrayIcon = (TaskbarIcon)Resources["TrayIcon"];
        // ForceCreate defaults to enabling Windows Efficiency Mode (EcoQoS + Idle priority)
        // for the whole process, which can starve the WinUI UI thread and tray icon loop.
        TrayIcon.ForceCreate(enablesEfficiencyMode: false);
    }

    private async void StartManualBackupCommand_ExecuteRequested(XamlUICommand sender, ExecuteRequestedEventArgs args)
    {
        await App.GetService<IJobService>().CreateBackupAsync(BackupTitles.Manual, "", true);
    }

    private async void startManualBackupExtendedCommand_ExecuteRequested(XamlUICommand sender, ExecuteRequestedEventArgs args)
    {
        var (result, backup) = await App.GetService<IPresentationService>().ShowCreateBackupWindowAsync();
        if (result)
        {
            await App.GetService<IJobService>().CreateBackupAsync(backup.Title ?? BackupTitles.Manual, backup.Description ?? "", true, backup.IsFullBackup, backup.IsShutdownPc, backup.SelectedSourceFolders);
        }
    }

    private async void ShowBrowserWindowCommand_ExecuteRequested(XamlUICommand sender, ExecuteRequestedEventArgs args)
    {
        await App.GetService<IPresentationService>().ShowBackupBrowserWindowAsync();
    }

    private async void ShowMainWindowCommand_ExecuteRequested(XamlUICommand sender, ExecuteRequestedEventArgs args)
    {
        await App.GetService<IPresentationService>().ShowMainWindowAsync();
    }

    private async void ExitApplicationCommand_ExecuteRequested(object? _, ExecuteRequestedEventArgs args)
    {
        await App.GetService<IOrchestrationService>().StopAsync();
        ExitApplication();
    }

    private static void ExitApplication()
    {
        try
        {
            Log.CloseAndFlush();
        }
        catch (Exception ex)
        {
            // Best-effort flush so the dated event log is complete on exit.
            Log.Warning(ex, "App.ExitApplication ignored an exception.");
        }

        if (Current is App app)
        {
            app.TrayIcon?.Dispose();
        }

        if (host.IsValueCreated)
        {
            host.Value.Dispose();
        }

        try
        {
            previewInstance?.Dispose();
        }
        catch (Exception ex)
        {
            // Releasing the instance mutexes must not block process exit.
            Log.Warning(ex, "App.ExitApplication ignored an exception.");
        }

        previewInstance = null;

        Environment.Exit(0);
    }

    private static IHost CreateHost()
    {
        return Microsoft.Extensions.Hosting.Host.
        CreateDefaultBuilder().
        UseContentRoot(AppContext.BaseDirectory).
        ConfigureServices((context, services) =>
        {
            // Services
            services.AddSingleton<IAppNotificationService, AppNotificationService>();
            services.AddSingleton<IActivationService, ActivationService>();
            services.AddSingleton<IPageService, PageService>();
            services.AddSingleton<INavigationService, NavigationService>();
            services.AddSingleton<ILocalSettingsService, LocalSettingsService>();

            // Core Services
            services.AddSingleton<IFileService, FileService>();
            services.AddSingleton<IStatusService, StatusService>();
            services.AddSingleton<IBrowserFavoritesService, BrowserFavoritesService>();
            services.AddSingleton<IBrowserViewPreferencesService, BrowserViewPreferencesService>();
            services.AddSingleton<IBrowserContentService, BrowserContentService>();
            services.AddSingleton<IBrowserDialogService, BrowserDialogService>();
            services.AddSingleton<IBrowserPreviewService, BrowserPreviewService>();
            services.AddSingleton<ISmartPreviewHost, SmartPreviewHost>();
            services.AddSingleton<ISwitchStorageService, SwitchStorageService>();
            services.AddSingleton<IPowerStatusService, PowerStatusService>();
            services.AddTransient<IWaitForMediaService, WaitForMediaService>();
            services.AddSingleton<Func<IWaitForMediaService>>(x => () => x.GetRequiredService<IWaitForMediaService>());
            services.AddSingleton<IScheduledBackupService, ScheduledBackupService>();
            services.AddSingleton<IOrchestrationService, OrchestrationService>();
            services.AddSingleton<ICompletionActionService, CompletionActionService>();
            services.AddSingleton<IStoredPasswordAdapter, WinUIStoredPasswordAdapter>();
            services.AddSingleton<IJobService, JobService>();
            services.AddSingleton<IPresentationService, PresentationService>();
            services.AddSingleton<IStartupLaunchAdapter, RegistryStartupLaunchAdapter>();
            services.AddSingleton<IUpdateService, ApplicationUpdateService>();
            services.AddSingleton<ISetupService, SetupService>();
            services.AddSingleton<SetupRouting>();

            // Engine Services
            services.AddSingleton<IConfigurationManager, ConfigurationManager>();
            services.AddSingleton<IQueryManager, QueryManager>();

            services.AddSingleton<IDbClientFactory, DbClientFactory>();
            services.AddSingleton<IDbMigrationService, DbMigrationService>();
            services.AddSingleton<IVersionQueryRepository, VersionQueryRepository>();
            services.AddSingleton<IBackupMutationRepository, BackupMutationRepository>();
            services.AddSingleton<IScheduleRepository, ScheduleRepository>();
            services.AddSingleton<ScheduleSettingsService>();

            services.AddSingleton<IVssClient>(_ => new VolumeShadowCopyClient(
                VssPipeNames.ReadInstalledPipeName(AppContext.BaseDirectory)));
            services.AddSingleton<ISchedulerAdapterFactory, SchedulerAdapterFactory>();
            services.AddSingleton<IMediaWatcherFactory, MediaWatcherFactory>();
            services.AddSingleton<IFileCollectorServiceFactory, FileCollectorServiceFactory>();
            services.AddSingleton<IBackupService, BackupService>();

            services.AddSingleton<IStorageFactory, StorageFactory>();

            services.AddSingleton<DispatcherQueue>((x) => DispatcherQueue.GetForCurrentThread());

            // Views and ViewModels
            services.AddTransient<BrowserViewModel>();
            services.AddTransient<BrowserPage>();
            services.AddTransient<MainViewModel>();
            services.AddTransient<MainPage>();
            services.AddTransient<SettingsViewModel>();
            services.AddTransient<SettingsPage>();
            services.AddTransient<SetupViewModel>();
            services.AddTransient<SetupPage>();

            services.AddTransient<NewBackupViewModel>();
            services.AddTransient<FilterViewModel>();
            services.AddTransient<CompressionExclusionsViewModel>();
            services.AddTransient<ScheduleEditorViewModel>();
            services.AddTransient<SwitchStorageViewModel>();

            // Configuration
            services.Configure<LocalSettingsOptions>(context.Configuration.GetSection(nameof(LocalSettingsOptions)));
        }).
        Build();
    }
}
