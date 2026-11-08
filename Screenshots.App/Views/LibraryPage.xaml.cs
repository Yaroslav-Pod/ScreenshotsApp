using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Screenshots.App.ViewModels;

namespace Screenshots.App.Views;

public sealed partial class LibraryPage : Page
{
    public LibraryViewModel ViewModel { get; }

    public LibraryPage()
    {
        // Frame.Navigate creates pages with this parameterless constructor, so the one shared
        // ViewModel is fetched here instead of being passed in.
        ViewModel = ((App)Application.Current).Services.GetRequiredService<LibraryViewModel>();
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (!ViewModel.HasLoaded)
        {
            ViewModel.LoadCommand.Execute(null);
        }
    }
}
