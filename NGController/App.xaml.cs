using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NGController.Services;
using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using System.Text;
using Discord.WebSocket;
using NGController.PluginAPI;
using NLog.Config;
using NGController.SyncComponents;
using System.Threading;
using System.Threading.Tasks;
using Wpf.Ui;
using NGController.ViewModels.NexusSetup;
using NGController.Views.Pages.NexusSetup;
using NGController.Views.Pages.DiscordPages;
using System.Net.Http;
using NGController.ViewModels;
using NGController.ViewModels.Discord;
using NLog;
using System.Linq;
using System.Runtime.InteropServices;
using NGController.Logging;
using Spectre.Console;

namespace NGController
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FreeConsole();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AllocConsole();

        public static string ApplicationLocation 
        { 
            get 
            {
                string currentDir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string root = Path.GetDirectoryName(currentDir);
                if (!string.IsNullOrEmpty(root))
                    return root;
                return currentDir;
            }
        }
        public static bool RunGUI { get; set; } = true;

        private static SplashScreen splashScreen;

        // The.NET Generic Host provides dependency injection, configuration, logging, and other services.
        // https://docs.microsoft.com/dotnet/core/extensions/generic-host
        // https://docs.microsoft.com/dotnet/core/extensions/dependency-injection
        // https://docs.microsoft.com/dotnet/core/extensions/configuration
        // https://docs.microsoft.com/dotnet/core/extensions/logging
        private static IHost _host;

        // Single instance per Windows user. Held for the life of the process.
        private const string ProgramGUID = "6674BB00-C8D5-48A6-98C5-6B77563FC15A";
        private static Mutex _instanceMutex;

        // Kept for external controller plugins that may still call these. Inside the controller, take services
        // through the constructor instead.
        [Obsolete("Use constructor injection.")]
        public static T GetService<T>() where T : class => _host.Services.GetService(typeof(T)) as T;

        [Obsolete("Use constructor injection.")]
        public static object GetService(Type T) => _host.Services.GetService(T);

        [Obsolete("Use constructor injection.")]
        public static IServiceProvider GetServices() => _host.Services;



        /// <summary>
        /// Occurs when the application is loading.
        /// </summary>
        private async void OnStartup(object sender, StartupEventArgs e)
        {
            if (IsAlreadyRunning())
            {
                Environment.Exit(0);
                return;
            }

            if (e.Args.Any(x => x.Equals("--nogui", StringComparison.InvariantCultureIgnoreCase)))
                RunGUI = false;

            string version = Assembly.GetExecutingAssembly().GetName().Version.ToString();
            if (!RunGUI)
            {
                AllocConsole();
                Console.Title = $"Nexus Controller V3 [{version}]";
                AnsiConsole.MarkupLine($"[underline red]Starting Nexus {version} in NoGUI mode![/]");

                // With no window, closing the console or pressing Ctrl+C is how the controller is stopped.
                _consoleCtrlHandler = OnConsoleCtrl;
                SetConsoleCtrlHandler(_consoleCtrlHandler, true);
            }

            PrepareNLogTargets();

            if (RunGUI)
            {
                splashScreen = new SplashScreen(@"Assets/UranusSplash.png");
                splashScreen.Show(true, false);
            }

            _host = Host
            .CreateDefaultBuilder()
            .ConfigureAppConfiguration(c => { c.SetBasePath(Path.GetDirectoryName(Assembly.GetEntryAssembly()!.Location)); })
            .ConfigureServices(LoadServices).Build();


            await _host.StartAsync();

            if (RunGUI)
            {
                FreeConsole();
                Dispatcher.CurrentDispatcher.Invoke(() => splashScreen.Close(TimeSpan.Zero));
            }
                
        }

        /// <summary>
        /// Occurs when the application is closing.
        /// </summary>
        private void OnExit(object sender, ExitEventArgs e)
        {
            if (_host == null)
            {
                _stopped.Set();
                return;
            }

            // Stops the controller services (ApplicationHostService.StopAsync) before the process ends. WPF does not wait
            // for async event handlers, so wait here, with a limit. The dispatcher keeps pumping while waiting, because
            // some stop code resumes on the UI thread; blocking it outright would deadlock.
            using (CancellationTokenSource timeout = new CancellationTokenSource(ShutdownTimeout))
            {
                Task stop = _host.StopAsync(timeout.Token);
                try
                {
                    DispatcherFrame frame = new DispatcherFrame();
                    stop.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
                    Dispatcher.PushFrame(frame);
                }
                catch (InvalidOperationException)
                {
                    // The dispatcher no longer accepts frames; wait without pumping (bounded by the timeout).
                    stop.Wait(ShutdownTimeout);
                }
            }

            _host.Dispose();
            _stopped.Set();
        }

        private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(10);

        // Set when OnExit has finished stopping the services.
        private static readonly ManualResetEventSlim _stopped = new ManualResetEventSlim(false);

        private delegate bool ConsoleCtrlHandler(int ctrlType);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetConsoleCtrlHandler(ConsoleCtrlHandler handler, bool add);

        // Held in a field so the delegate is not garbage collected while Windows still holds it.
        private static ConsoleCtrlHandler _consoleCtrlHandler;

        /// <summary>
        /// NoGUI mode: Ctrl+C, Ctrl+Break, closing the console window, logoff or shutdown. Runs on a thread Windows
        /// creates. Shuts the app down through the normal path (OnExit) and waits for it, because Windows ends the
        /// process as soon as this returns (and after about 5 seconds anyway for a console close).
        /// </summary>
        private bool OnConsoleCtrl(int ctrlType)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() => Shutdown()));
                _stopped.Wait(ShutdownTimeout);
            }
            catch (Exception)
            {
                // Shutting down anyway; nothing useful to do with an error here.
            }

            return true;
        }

        private static bool IsAlreadyRunning()
        {
            // Hashed Windows user name, so each user on the machine can run their own controller.
            string user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            string userHash = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(user)));

            _instanceMutex = new Mutex(true, $"{ProgramGUID}_{userHash}", out bool owned);
            if (owned)
                return false;

            try
            {
                return !_instanceMutex.WaitOne(1000);
            }
            catch (AbandonedMutexException)
            {
                return false; // the previous instance was killed or crashed; this one now owns the mutex
            }
        }

       


        /// <summary>
        /// Occurs when an exception is thrown by an application but not handled.
        /// </summary>
        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(e.Exception.ToString(), "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private static void PrepareNLogTargets()
        {
            if (RunGUI)
            {
                // Create and configure the custom target manually
                FlowDocumentTarget flowDocTarget = new FlowDocumentTarget();
                LogManager.Configuration.AddTarget(flowDocTarget);

                // Create a rule to write to the target
                LoggingRule flowDocRule = new LoggingRule("*", LogLevel.Info, flowDocTarget);
                LogManager.Configuration.LoggingRules.Add(flowDocRule);
                LogManager.ReconfigExistingLoggers();
            }
            else
            {
                // Create and configure the custom target manually
                ColoredConsole consoleTarget = new ColoredConsole();
                consoleTarget.Layout = "${longdate} ${level:uppercase=true} ${logger} ${message}";
                LogManager.Configuration.AddTarget("console", consoleTarget);
                // Create a rule to write to the target
                LoggingRule consoleRule = new LoggingRule("*", LogLevel.Info, consoleTarget);
                LogManager.Configuration.LoggingRules.Add(consoleRule);
                LogManager.ReconfigExistingLoggers();
            }

#if DEBUG
            foreach (LoggingRule rule in LogManager.Configuration.LoggingRules)
                rule.EnableLoggingForLevel(LogLevel.Debug);
#endif
        }


        // The WPF app never creates a DI scope, so every service, window and page is a singleton.
        private static void LoadServices(HostBuilderContext context, IServiceCollection services)
        {
            // App Host
            services.AddHostedService<ApplicationHostService>();
            services.AddSingleton<HttpClient>();

            services.AddSingleton(DiscordService.getDiscordConfigs());
            services.AddSingleton<DiscordSocketClient>(); //Not mine
            services.AddSingleton<ISnackbarService, SnackbarService>();

            services.AddSingleton<AutoUpdateService>();
            services.AddSingleton<ISteamService, SteamService>();

            /* CONTROLLER SERVICES: started in this order, stopped in reverse */

            services.AddControllerService<ControllerConfigService>();
            services.AddControllerService<ControllerSQLService>();
            services.AddControllerService<DiscordService>();
            services.AddControllerService<NexusService>();
            services.AddControllerService<ScriptService>();

            //Nexus Setup
            services.AddSingleton<ClusterSetupViewModel>();
            services.AddSingleton<ClusterSetupPage>();
            services.AddSingleton<GatesViewModel>();
            services.AddSingleton<GatesPage>();
            services.AddSingleton<ServerSetupViewModel>();
            services.AddSingleton<ServerSetupPage>();
            services.AddSingleton<SectorSetupViewModel>();
            services.AddSingleton<SectorSetupPage>();
            services.AddSingleton<LobbySetupPage>();
            services.AddSingleton<LobbySetupViewModel>();
            services.AddSingleton<WarpsViewModel>();
            services.AddSingleton<WarpsPage>();

            //Discord Setup
            services.AddSingleton<DiscordViewModel>();
            services.AddSingleton<DiscordSetupPage>();
            services.AddSingleton<DiscordLinkViewModel>();
            services.AddSingleton<DiscordLinkPage>();
            services.AddSingleton<FactionDiscordViewModel>();
            services.AddSingleton<FactionDiscordPage>();


            /* NEXUS SYNC SERVICES */

            services.AddSingleton<SyncGroupService>();
            services.AddControllerService<ChatSync>();
            services.AddControllerService<CommandSync>();
            services.AddControllerService<ConfigSync>();
            services.AddControllerService<OnlineServerSync>();
            services.AddControllerService<PlayerEvents>();
            services.AddControllerService<PlayerMetaData>();
            services.AddControllerService<PlayerTransportSync>();
            services.AddControllerService<SaveSync>();
            services.AddControllerService<SunRotationSync>();


            // Page resolver service
            services.AddSingleton<IPageService, PageService>();

            // Theme manipulation
            services.AddSingleton<IThemeService, ThemeService>();

            // TaskBar manipulation
            services.AddSingleton<ITaskBarService, TaskBarService>();

            // Service containing navigation, same as INavigationWindow... but without window
            services.AddSingleton<INavigationService, NavigationService>();

            // Main window with navigation
            services.AddSingleton<INavigationWindow, Views.Windows.MainWindow>();
            services.AddSingleton<ViewModels.MainWindowViewModel>();

            // Views and ViewModels
            services.AddSingleton<Views.Pages.DashboardPage>();
            services.AddSingleton<ViewModels.DashboardViewModel>();
            services.AddSingleton<Views.Pages.SettingsPage>();
            services.AddSingleton<ViewModels.SettingsViewModel>();

            services.AddSingleton<ScriptsViewModel>();
            services.AddSingleton<Views.Pages.ScriptsPage>();

            services.AddSingleton<ViewModels.ServerConfigViewModel>();
            services.AddSingleton<Views.Pages.ServerConfigPage>();

            services.AddSingleton<ViewModels.ControllerPluginsViewModel>();
            services.AddSingleton<Views.Pages.ControllerPluginsPage>();

            services.AddSingleton<ViewModels.ControllerDataViewModel>();
            services.AddSingleton<Views.Pages.ControllerDataPage>();

            /* Controller plugins: registered last, so they start after the controller services and stop before them */
            PluginLoader plugins = new PluginLoader(Path.Combine(ApplicationLocation, "Plugins"));
            services.AddSingleton(plugins);
            plugins.LoadAllPlugins(services);
        }
    }
}