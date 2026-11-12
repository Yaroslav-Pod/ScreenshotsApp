using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.Views;

namespace Screenshots.App
{
    /// <summary>The shell: custom title bar, navigation on the left, the current page on the right.</summary>
    public sealed partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            Title = new ResourceLoader().GetString("WindowTitle");
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
        }

        /// <summary>Called once the database is migrated; until then no page is shown or loaded.</summary>
        public void NavigateToLibrary()
        {
            Navigation.IsEnabled = true;
            Navigation.SelectedItem = LibraryItem;
        }

        // The back button follows what the frame can do; the frame raises Navigated after every move, forward or back.
        private void ContentFrame_Navigated(object sender, NavigationEventArgs e) =>
            Navigation.IsBackEnabled = ContentFrame.CanGoBack;

        private void Navigation_BackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args)
        {
            if (ContentFrame.CanGoBack)
            {
                ContentFrame.GoBack();
            }
        }

        // Library stays selected while a screenshot is open, and selecting it again raises no SelectionChanged,
        // so clicking it is handled here: it goes back to the list instead of stacking a second Library page.
        private void Navigation_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
        {
            if (args.InvokedItemContainer?.Tag is "library" && ContentFrame.CurrentSourcePageType != typeof(LibraryPage))
            {
                if (ContentFrame.CanGoBack)
                {
                    ContentFrame.GoBack();
                }
                else
                {
                    ContentFrame.Navigate(typeof(LibraryPage));
                }
            }
        }

        private void Navigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (args.SelectedItemContainer?.Tag is "library" && ContentFrame.CurrentSourcePageType != typeof(LibraryPage))
            {
                ContentFrame.Navigate(typeof(LibraryPage));
            }
        }
    }
}
