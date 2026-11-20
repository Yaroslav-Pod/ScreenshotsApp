using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.App.ViewModels;

namespace Screenshots.App.Views;

/// <summary>
/// The gallery: the screenshot grid with the gallery's own parts around it (the album menu, the bars, the first-run and
/// empty states), and the navigation to Detail.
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
        TileGrid.ItemOpened += (_, id) => Frame.Navigate(typeof(DetailPage), id, new DrillInNavigationTransitionInfo());

        SyncAlbumMenu();
        ViewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(GalleryViewModel.AlbumOptions):
                case nameof(GalleryViewModel.SelectedAlbum):
                    SyncAlbumMenu();
                    break;
            }
        };
    }

    // The album entries are not known in XAML, so the menu is rebuilt from the view model's list. Rebuilding only
    // draws the menu: the view model is told about a choice by a click alone.
    private void SyncAlbumMenu()
    {
        TileGrid.AlbumMenu.Items.Clear();
        foreach (var option in ViewModel.AlbumOptions)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = option.Name,
                GroupName = "Album",
                IsChecked = option.Id == ViewModel.SelectedAlbum.Id,
                Tag = option,
            };
            if (option.Path is not null)
            {
                ToolTipService.SetToolTip(item, option.Path);
            }

            item.Click += Album_Click;
            TileGrid.AlbumMenu.Items.Add(item);
        }

        TileGrid.AlbumLabel = ViewModel.SelectedAlbum.Name;
    }

    private void Album_Click(object sender, RoutedEventArgs e) =>
        ViewModel.SelectedAlbum = (AlbumOption)((RadioMenuFlyoutItem)sender).Tag;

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
        // left. It goes back to the selected tile (or the first visible one) once the layout is in place.
        if (e.NavigationMode == NavigationMode.Back)
        {
            TileGrid.FocusTile();
        }
    }
}
