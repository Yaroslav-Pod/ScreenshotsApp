using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Screenshots.App.ViewModels;

namespace Screenshots.App.Views;

/// <summary>The settings: the text recognition model card. The page is still a placeholder.</summary>
public sealed partial class SettingsPage : Page
{
    public ModelViewModel Model { get; }

    public SettingsPage()
    {
        // Frame.Navigate creates pages with this parameterless constructor, so the shared
        // ViewModel is fetched here instead of being passed in.
        Model = ((App)Application.Current).Services.GetRequiredService<ModelViewModel>();
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // The file may have been added or removed since the page was last shown.
        Model.RefreshCommand.Execute(null);
    }
}
