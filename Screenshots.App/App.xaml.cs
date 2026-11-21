using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Microsoft.Extensions.DependencyInjection;
using Screenshots.App.Services;
using Screenshots.App.ViewModels;
using Screenshots.Core;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Library;
using Screenshots.Core.Pipeline;
using Screenshots.Core.Storage;
using Screenshots.Ocr.Onnx;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace Screenshots.App
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        private MainWindow? _window;

        /// <summary>
        /// Everything the app needs, wired in one place. Pages that the frame creates themselves
        /// (so they cannot receive constructor arguments) fetch their ViewModel from here.
        /// </summary>
        public IServiceProvider Services { get; }

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            InitializeComponent();
            Services = ConfigureServices();
        }

        private static IServiceProvider ConfigureServices()
        {
            var services = new ServiceCollection();
            services.AddSingleton<IAppPaths, PackagedAppPaths>();
            services.AddScreenshotsCore();
            services.AddPaddleOcr();
            services.AddSingleton<AppSettings>();
            services.AddSingleton<MainWindow>();
            services.AddSingleton<FolderPickerService>();
            services.AddSingleton<FilePickerService>();
            services.AddSingleton<AlbumsViewModel>();
            services.AddSingleton<GalleryViewModel>();
            services.AddSingleton<AlbumGridViewModel>();
            services.AddSingleton<IndexingStatusViewModel>();
            services.AddSingleton<ModelViewModel>();
            services.AddSingleton<SettingsViewModel>();

            // One per visit of the Detail page: it holds that screenshot's state and an event subscription.
            services.AddTransient<DetailViewModel>();
            return services.BuildServiceProvider();
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            _window = Services.GetRequiredService<MainWindow>();

            // Before anything awaits, so a close during start-up is also seen.
            _window.AppWindow.Closing += OnWindowClosing;
            _window.Activate();

            try
            {
                // Off the UI thread: the database driver runs its "async" calls synchronously.
                await Task.Run(() => Services.GetRequiredService<Database>().MigrateAsync());
            }
            catch (Exception ex)
            {
                // Last line of defence at the app boundary: tell the user instead of crashing on start.
                // The shell stays empty: no page is shown and nothing is read from the database.
                await ShowDatabaseErrorAsync(ex);
                return;
            }

            // The window may have been closed while the database was migrated: then there is nothing to start.
            if (AppLifetime.IsShuttingDown)
            {
                return;
            }

            // The window already created the status view model on the UI thread, so it hears every status from here on.
            // Picks up screenshots the last run did not finish. With nothing to do it ends at once.
            // A pause chosen in the last run stays: the status bar then offers to resume.
            var indexing = Services.GetRequiredService<IndexingService>();
            if (Services.GetRequiredService<AppSettings>().IndexingPaused)
            {
                await indexing.PauseAsync();
            }
            else
            {
                indexing.Start();
            }

            if (AppLifetime.IsShuttingDown)
            {
                return;
            }

            _window.NavigateToGallery();

            // Scans every album in the background, then keeps watching the folders until the window is closed.
            // It never throws; a failure is kept in its LastError.
            _ = Services.GetRequiredService<FolderWatcher>().StartAsync();
        }

        // How long a close waits for the background work to stop before the window closes anyway.
        private static readonly TimeSpan ShutdownLimit = TimeSpan.FromSeconds(3);

        // True once the first close request has started the shutdown; the window then ignores further requests.
        private bool _shutdownStarted;

        // True once the shutdown is over: the second Closing, raised by Close() below, goes through.
        private bool _closeConfirmed;

        /// <summary>
        /// The first close request does not close the window: it hides it at once, quiets the UI (<see cref="AppLifetime.Begin"/>),
        /// stops the indexing loop and the folder watcher off the UI thread, waits at most <see cref="ShutdownLimit"/>, and
        /// then closes the window for real. Everything that could touch XAML is quiet before XAML is torn down.
        /// </summary>
        private async void OnWindowClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
        {
            if (_closeConfirmed)
            {
                return;
            }

            args.Cancel = true;
            if (_shutdownStarted)
            {
                return;
            }

            _shutdownStarted = true;
            sender.Hide();
            AppLifetime.Begin();

            try
            {
                var indexing = Services.GetRequiredService<IndexingService>();
                var watcher = Services.GetRequiredService<FolderWatcher>();

                // Task.Run keeps even the synchronous start of both calls off the UI thread; the await does not block it.
                await Task.Run(async () =>
                {
                    await indexing.ShutDownAsync();
                    await watcher.StopAsync();
                }).WaitAsync(ShutdownLimit);
            }
            catch (Exception)
            {
                // A timeout, or a stop that failed: either way the window closes now. Whatever is still running ends
                // with the process, and its database writes are transactions.
            }

            _closeConfirmed = true;
            _window?.Close();
        }

        private async Task ShowDatabaseErrorAsync(Exception error)
        {
            var strings = new Microsoft.Windows.ApplicationModel.Resources.ResourceLoader();
            var content = (FrameworkElement)_window!.Content;

            // A dialog needs the window's XamlRoot, which exists only once the content has loaded.
            if (content.XamlRoot is null)
            {
                var loaded = new TaskCompletionSource();
                content.Loaded += (_, _) => loaded.TrySetResult();
                await loaded.Task;
            }

            var dialog = new ContentDialog
            {
                XamlRoot = content.XamlRoot,
                Title = strings.GetString("DatabaseErrorTitle"),
                Content = $"{strings.GetString("DatabaseErrorMessage")}\n\n{error.Message}",
                CloseButtonText = strings.GetString("DatabaseErrorClose"),
            };
            await dialog.ShowAsync();
        }
    }
}
