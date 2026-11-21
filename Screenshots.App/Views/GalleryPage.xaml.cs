using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.ViewModels;

namespace Screenshots.App.Views;

/// <summary>
/// The gallery: the screenshot grid with the gallery's own parts around it (the bars, the first-run and empty states),
/// and the navigation to Detail.
/// </summary>
public sealed partial class GalleryPage : Page
{
    public GalleryViewModel ViewModel { get; }

    public GalleryPage()
    {
        // Frame.Navigate creates pages with this parameterless constructor, so the shared
        // ViewModel is fetched here instead of being passed in.
        ViewModel = ((App)Application.Current).Services.GetRequiredService<GalleryViewModel>();

        // The frame keeps this page (and the tile grid with its scroll position) while a screenshot is open,
        // so going back shows the grid where it was left. It can only be set in the constructor.
        NavigationCacheMode = NavigationCacheMode.Required;
        InitializeComponent();

        TileGrid.ViewModel = ViewModel;
        TileGrid.Title = new ResourceLoader().GetString("GalleryTitleText");

        // A double click or Enter on a tile opens it.
        // Detail gets the list as it is on screen, so it can walk through it.
        TileGrid.ItemOpened += (_, id) =>
            Frame.Navigate(typeof(DetailPage), ViewModel.CreateDetailRequest(id), new DrillInNavigationTransitionInfo());
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e) =>
        ((App)Application.Current).Services.GetRequiredService<MainWindow>().NavigateTo("settings");

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.LoadCommand.Execute(null);

        // The info panel's open state is shared with the Albums page, which may have changed it meanwhile.
        ViewModel.SyncInfoOpen();

        // The tile size is shared by every grid: the one on screen decides how the pictures are decoded.
        TileGrid.ClaimBoxHeight();

        // Coming back from Detail the page is the cached one, but the keyboard focus was lost with the page that
        // left. The tile Detail ended on is selected, then the focus goes to it once the layout is in place.
        if (e.NavigationMode == NavigationMode.Back)
        {
            TileGrid.ShowViewed();
            TileGrid.FocusTile();
        }
    }
}
