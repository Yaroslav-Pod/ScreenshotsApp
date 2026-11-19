using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.ViewModels;
using Screenshots.App.Views;

namespace Screenshots.App
{
    /// <summary>The shell: custom title bar, the navigation rail on the left, the current page, the status bar at the bottom.</summary>
    public sealed partial class MainWindow : Window
    {
        private readonly (string Tag, UIElement Selection, UIElement Bar)[] _rail;

        public IndexingStatusViewModel Status { get; }

        public MainWindow(IndexingStatusViewModel status)
        {
            Status = status;
            InitializeComponent();

            Title = new ResourceLoader().GetString("WindowTitle");
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            _rail =
            [
                ("gallery", GallerySelection, GalleryBar),
                ("albums", AlbumsSelection, AlbumsBar),
                ("settings", SettingsSelection, SettingsBar),
            ];
        }

        /// <summary>Called once the database is migrated; until then no page is shown or loaded.</summary>
        public void NavigateToGallery()
        {
            Rail.IsEnabled = true;
            NavigateTo("gallery");
        }

        private static Type PageFor(string tag) => tag switch
        {
            "gallery" => typeof(LibraryPage),
            "albums" => typeof(AlbumsPage),
            _ => typeof(SettingsPage),
        };

        // Detail belongs to the gallery: it is reached from it and keeps its entry selected.
        private static string TagFor(Type page) =>
            page == typeof(AlbumsPage) ? "albums"
            : page == typeof(SettingsPage) ? "settings"
            : "gallery";

        private void Rail_Click(object sender, RoutedEventArgs e) => NavigateTo((string)((Button)sender).Tag);

        private void NavigateTo(string tag)
        {
            var page = PageFor(tag);
            if (ContentFrame.CurrentSourcePageType == page)
            {
                return;
            }

            // Clicking Gallery while a screenshot is open goes back to the list instead of stacking a second one.
            if (page == typeof(LibraryPage) && ContentFrame.CurrentSourcePageType == typeof(DetailPage) && ContentFrame.CanGoBack)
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
