using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Screenshots.App.ViewModels;

namespace Screenshots.App.Views;

/// <summary>The albums (watched folders): add a folder and scan. The page is still a placeholder.</summary>
public sealed partial class AlbumsPage : Page
{
    public AlbumsViewModel ViewModel { get; }

    public AlbumsPage()
    {
        // Frame.Navigate creates pages with this parameterless constructor, so the shared
        // ViewModel is fetched here instead of being passed in.
        ViewModel = ((App)Application.Current).Services.GetRequiredService<AlbumsViewModel>();
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // The folders may have changed since the page was last shown (added from the gallery's first-run button).
        ViewModel.LoadFoldersCommand.Execute(null);
    }
}
