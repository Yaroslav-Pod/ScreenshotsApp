using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Screenshots.App.ViewModels;

namespace Screenshots.App.Views;

/// <summary>The settings: the text recognition model, the background processing and the theme.</summary>
public sealed partial class SettingsPage : Page
{
    public SettingsViewModel Settings { get; }

    public ModelViewModel Model { get; }

    /// <summary>The pause state is the status bar's: the button here is bound to the same view model.</summary>
    public IndexingStatusViewModel Status { get; }

    /// <summary>Owns the rescan command and its result message.</summary>
    public AlbumsViewModel Albums { get; }

    public SettingsPage()
    {
        // Frame.Navigate creates pages with this parameterless constructor, so the shared
        // ViewModels are fetched here instead of being passed in.
        var services = ((App)Application.Current).Services;
        Settings = services.GetRequiredService<SettingsViewModel>();
        Model = services.GetRequiredService<ModelViewModel>();
        Status = services.GetRequiredService<IndexingStatusViewModel>();
        Albums = services.GetRequiredService<AlbumsViewModel>();
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // The file may have been added or removed since the page was last shown.
        Model.RefreshCommand.Execute(null);

        // Rescan needs to know whether there is an album; the read changes nothing when nothing changed.
        Albums.LoadAlbumsCommand.Execute(null);
        Settings.Attach();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Settings.Detach();
    }
}
