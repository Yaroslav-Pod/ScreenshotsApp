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
using Screenshots.App.Services;
using Screenshots.Core.Storage;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace Screenshots.App
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        private Window? _window;

        /// <summary>
        /// The app's database. Created here because this is where services are wired together.
        /// </summary>
        internal Database Database { get; } = new(new PackagedAppPaths());

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            _window = new MainWindow();
            _window.Activate();

            try
            {
                await Database.MigrateAsync();
            }
            catch (Exception ex)
            {
                // Last line of defence at the app boundary: tell the user instead of crashing on start.
                await ShowDatabaseErrorAsync(ex);
            }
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
