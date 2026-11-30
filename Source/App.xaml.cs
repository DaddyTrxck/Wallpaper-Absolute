using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using WallpaperStudio.Services;

namespace WallpaperStudio
{
    public partial class App : Application
    {
        public AppSettingsState Settings { get; private set; }

        public App()
        {
            DispatcherUnhandledException += App_DispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
        }

        private async void Application_Startup(object sender, StartupEventArgs e)
        {
            Mouse.OverrideCursor = Cursors.Arrow;
            AppLogger.StartSession();
            AppLogger.Info("Application startup requested. Arguments=" + string.Join(" ", e.Args ?? new string[0]) + ".");
            try
            {
                AppPaths.EnsureCreated();
                Settings = AppSettingsService.Load();
                ThemeService.Apply(Settings.Theme, null, Settings.AmbientInterface);
                AppLogger.Info("Local application preferences loaded. Theme=" + Settings.Theme + "; DynamicAccent=" + Settings.DynamicAccent + "; AmbientInterface=" + Settings.AmbientInterface +
                    "; GalleryLayout=" + Settings.GalleryLayout + "; DefenderScan=" + Settings.ScanImportsWithDefender + ".");
                string reason;
                if (!OperatingSystemGuard.IsSupported(out reason))
                {
                    AppLogger.Warning("Startup blocked by supported-OS guard: " + reason);
                    if (!IsBackgroundInvocation(e.Args))
                        MessageBox.Show(reason, "Wallpaper Absolute", MessageBoxButton.OK, MessageBoxImage.Warning);
                    Shutdown(1);
                    return;
                }

                if (IsRotationInvocation(e.Args))
                {
                    AppLogger.Info("Headless daily-rotation task invocation received; no main window will be created.");
                    try
                    {
                        RotationService.RunIfDue();
                        AppLogger.Info("Headless daily-rotation task completed.");
                        Shutdown(0);
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Error("Headless daily-rotation task failed. No personal library file was modified.", ex);
                        Shutdown(2);
                    }
                    return;
                }

                string scheduledId = GetArgumentValue(e.Args, "--scheduled");
                if (!string.IsNullOrWhiteSpace(scheduledId))
                {
                    AppLogger.Info("Headless one-time scheduled-wallpaper invocation received. ScheduleId=" + scheduledId + ".");
                    try
                    {
                        ScheduledWallpaperService.RunScheduled(scheduledId);
                        AppLogger.Info("Headless one-time scheduled-wallpaper invocation completed.");
                        Shutdown(0);
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Error("Headless one-time scheduled-wallpaper invocation failed.", ex);
                        Shutdown(3);
                    }
                    return;
                }

                AppLogger.Info("Operating system check passed.");
                System.Windows.SplashScreen startupSplash = null;
                DateTime splashStartedUtc = DateTime.UtcNow;
                try
                {
                    startupSplash = new System.Windows.SplashScreen("Assets/Splash.png");
                    startupSplash.Show(false);
                    splashStartedUtc = DateTime.UtcNow;
                    AppLogger.Info("Branded startup loading screen displayed. The main application window is intentionally held for at least 3 seconds.");
                }
                catch (Exception splashError)
                {
                    AppLogger.Warning("The optional native startup splash could not be displayed; the startup delay will still be observed. " + splashError.Message);
                }

                // Keep the main application window hidden until the branded loading
                // screen has been visible for the full requested duration. This is an
                // intentional, responsive delay; the UI thread remains free to paint.
                TimeSpan minimumSplashDuration = TimeSpan.FromSeconds(3.0);
                TimeSpan elapsed = DateTime.UtcNow - splashStartedUtc;
                TimeSpan remaining = minimumSplashDuration - elapsed;
                if (remaining > TimeSpan.Zero) await Task.Delay(remaining);

                if (startupSplash != null)
                {
                    try
                    {
                        startupSplash.Close(TimeSpan.FromMilliseconds(180));
                        AppLogger.Info("Branded loading screen closed after at least 3 seconds. Creating the main application window.");
                    }
                    catch (Exception closeError)
                    {
                        AppLogger.Warning("The startup loading screen could not be closed cleanly. " + closeError.Message);
                    }
                }

                MainWindow window = new MainWindow();
                MainWindow = window;
                window.Show();
                AppLogger.Info("Main application window shown after the intentional 3-second startup screen.");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Application startup failed.", ex);
                MessageBox.Show("Wallpaper Studio could not start safely. Your existing desktop wallpaper and personal library have not been changed.\n\n" + ex.Message,
                    "Wallpaper Absolute", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        private static bool IsRotationInvocation(string[] args)
        {
            return args != null && args.Any(x => string.Equals(x, "--rotate", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsBackgroundInvocation(string[] args)
        {
            return IsRotationInvocation(args) || !string.IsNullOrWhiteSpace(GetArgumentValue(args, "--scheduled"));
        }

        private static string GetArgumentValue(string[] args, string key)
        {
            if (args == null) return null;
            for (int i = 0; i + 1 < args.Length; i++)
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private void Application_Exit(object sender, ExitEventArgs e)
        {
            AppLogger.Info("Application exiting. ExitCode=" + e.ApplicationExitCode);
        }

        private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            AppLogger.Error("Unhandled UI dispatcher exception. The application will close safely rather than continue with an unknown UI state.", e.Exception);
            e.Handled = true;
            Shutdown(1);
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Exception exception = e.ExceptionObject as Exception;
            AppLogger.Error("Unhandled application-domain exception. IsTerminating=" + e.IsTerminating, exception);
        }

        private void TaskScheduler_UnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            AppLogger.Error("Unobserved background task exception.", e.Exception);
            e.SetObserved();
        }
    }
}
