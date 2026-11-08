using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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

        private void Navigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (args.SelectedItemContainer?.Tag is "library" && ContentFrame.CurrentSourcePageType != typeof(LibraryPage))
            {
                ContentFrame.Navigate(typeof(LibraryPage));
            }
        }
    }
}
