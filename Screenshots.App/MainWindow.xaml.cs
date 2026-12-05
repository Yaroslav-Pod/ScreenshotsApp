using System;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.Services;
using Screenshots.App.ViewModels;
using Screenshots.App.Views;

namespace Screenshots.App
{
    /// <summary>The shell: custom title bar, the navigation rail on the left, the current page, the status bar at the bottom.</summary>
    public sealed partial class MainWindow : Window
    {
        private readonly (string Tag, UIElement Selection, UIElement Bar)[] _rail;

        public IndexingStatusViewModel Status { get; }

        public MainWindow(IndexingStatusViewModel status, AppSettings settings)
        {
            Status = status;
            InitializeComponent();

            Title = new ResourceLoader().GetString("WindowTitle");
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            // The constructor runs before Activate, so the chosen theme is on screen from the first frame.
            ApplyTheme(settings.Theme);
            settings.ThemeChanged += (_, _) => ApplyTheme(settings.Theme);

            // The presenter's minimum size is in physical pixels, so it is set once the content is in the window and
            // knows its scale, and again whenever the scale changes (the window moves to another screen).
            if (Content is FrameworkElement root)
            {
                root.Loaded += (_, _) =>
                {
                    ApplyMinimumSize();
                    root.XamlRoot.Changed += (_, _) => ApplyMinimumSize();
                };
            }

            _rail =
            [
                ("gallery", GallerySelection, GalleryBar),
                ("albums", AlbumsSelection, AlbumsBar),
                ("settings", SettingsSelection, SettingsBar),
            ];

            // Debugger only. Stopped at the first close request: this handler is added before the app's own Closing
            // handler (which starts the shutdown), so it runs first and the timer never outlives the window.
            _lagProbe = UiLagProbe.StartIfDebugging(DispatcherQueue);
            AppWindow.Closing += (_, _) => _lagProbe?.Stop();
            Closed += (_, _) => _lagProbe?.Stop();
        }

        private readonly UiLagProbe? _lagProbe;

        // The theme goes on the root element (Application.RequestedTheme cannot change while the app runs). The title
        // bar's caption buttons are drawn by the system, so they get the theme through AppWindowTitleBar.PreferredTheme.
        private void ApplyTheme(AppTheme theme)
        {
            var (element, titleBar) = theme switch
            {
                AppTheme.Light => (ElementTheme.Light, TitleBarTheme.Light),
                AppTheme.Dark => (ElementTheme.Dark, TitleBarTheme.Dark),
                _ => (ElementTheme.Default, TitleBarTheme.UseDefaultAppMode),
            };

            if (Content is FrameworkElement root)
            {
                root.RequestedTheme = element;
            }

            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                AppWindow.TitleBar.PreferredTheme = titleBar;
            }
        }

        // The smallest the window can be, in device-independent pixels: the size the gallery toolbar is fitted to,
        // 1567 x 1182 physical pixels at 200% scale.
        private const double MinWidthDip = 784;
        private const double MinHeightDip = 591;

        private void ApplyMinimumSize()
        {
            if (Content.XamlRoot is not { } root || AppWindow.Presenter is not OverlappedPresenter presenter)
            {
                return;
            }

            presenter.PreferredMinimumWidth = (int)Math.Ceiling(MinWidthDip * root.RasterizationScale);
            presenter.PreferredMinimumHeight = (int)Math.Ceiling(MinHeightDip * root.RasterizationScale);
        }

        /// <summary>Called once the database is migrated; until then no page is shown or loaded.</summary>
        public void NavigateToGallery()
        {
            Rail.IsEnabled = true;
            NavigateTo("gallery");
        }

        private static Type PageFor(string tag) => tag switch
        {
            "gallery" => typeof(GalleryPage),
            "albums" => typeof(AlbumsPage),
            _ => typeof(SettingsPage),
        };

        // The rail page that was shown last. Detail belongs to the page it was opened from (the gallery or Albums) and
        // keeps that page's entry selected.
        private Type _railPage = typeof(GalleryPage);

        private string TagFor(Type page) =>
            page == typeof(DetailPage) ? TagFor(_railPage)
            : page == typeof(AlbumsPage) ? "albums"
            : page == typeof(SettingsPage) ? "settings"
            : "gallery";

        /// <summary>
        /// Raised when the Albums button of the rail is clicked while the Albums page is already shown. The page decides
        /// what it means (it opens or closes its list column).
        /// </summary>
        public event EventHandler? AlbumsRailReselected;

        private void Rail_Click(object sender, RoutedEventArgs e)
        {
            var tag = (string)((Button)sender).Tag;
            if (tag == "albums" && ContentFrame.CurrentSourcePageType == typeof(AlbumsPage))
            {
                AlbumsRailReselected?.Invoke(this, EventArgs.Empty);
                return;
            }

            NavigateTo(tag);
        }

        /// <summary>Shows the page of a rail entry ("gallery", "albums" or "settings"), as a click on the rail does.</summary>
        public void NavigateTo(string tag)
        {
            var page = PageFor(tag);
            if (ContentFrame.CurrentSourcePageType == page)
            {
                return;
            }

            // Clicking the entry Detail was opened from goes back to its list instead of stacking a second one.
            if (page == _railPage && ContentFrame.CurrentSourcePageType == typeof(DetailPage) && ContentFrame.CanGoBack)
            {
                ContentFrame.GoBack();
                return;
            }

            ContentFrame.Navigate(page);

            // The rail's pages are siblings, not a trail: back only leaves a screenshot.
            ContentFrame.BackStack.Clear();
        }

        // The frame raises Navigated after every move, including a back from Detail, so the rail follows it.
        private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
        {
            if (e.SourcePageType != typeof(DetailPage))
            {
                _railPage = e.SourcePageType;
            }

            var selected = TagFor(e.SourcePageType);
            foreach (var (tag, selection, bar) in _rail)
            {
                var visibility = tag == selected ? Visibility.Visible : Visibility.Collapsed;
                selection.Visibility = visibility;
                bar.Visibility = visibility;
            }
        }
    }
}
