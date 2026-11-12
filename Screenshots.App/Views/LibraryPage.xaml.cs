using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Screenshots.App.ViewModels;

namespace Screenshots.App.Views;

public sealed partial class LibraryPage : Page
{
    public LibraryViewModel ViewModel { get; }

    public IndexingStatusViewModel IndexingStatus { get; }

    public ModelViewModel Model { get; }

    public LibraryPage()
    {
        // Frame.Navigate creates pages with this parameterless constructor, so the shared
        // ViewModels are fetched here instead of being passed in.
        var services = ((App)Application.Current).Services;
        ViewModel = services.GetRequiredService<LibraryViewModel>();
        IndexingStatus = services.GetRequiredService<IndexingStatusViewModel>();
        Model = services.GetRequiredService<ModelViewModel>();

        // The frame keeps this page (and the tile grid with its scroll position) while a screenshot is open,
        // so going back shows the list where it was left. It can only be set in the constructor.
        NavigationCacheMode = NavigationCacheMode.Required;
        InitializeComponent();
    }

    private void Screenshots_ItemInvoked(ItemsView sender, ItemsViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is ScreenshotItem item)
        {
            Frame.Navigate(typeof(DetailPage), item.Id, new DrillInNavigationTransitionInfo());
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (!ViewModel.HasLoaded)
        {
            ViewModel.LoadCommand.Execute(null);
        }

        // The file may have been added or removed since the page was last shown.
        Model.RefreshCommand.Execute(null);
    }
}
