using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Screenshots.App.ViewModels;

namespace Screenshots.App.Views;

/// <summary>One screenshot: the picture, its recognized text, and the actions on them.</summary>
public sealed partial class DetailPage : Page
{
    public DetailViewModel ViewModel { get; }

    public DetailPage()
    {
        // Frame.Navigate creates pages with this parameterless constructor, so the ViewModel is fetched here.
        // It is registered as transient: every visit gets its own.
        ViewModel = ((App)Application.Current).Services.GetRequiredService<DetailViewModel>();
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // An id that is missing or of the wrong type is shown as "not in the library" (no screenshot has id 0).
        ViewModel.Attach(e.Parameter is long id ? id : 0);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        // Removes the ViewModel's handler from IndexingService; see DetailViewModel.Detach.
        ViewModel.Detach();
    }

    // Opacity changes animate (ScalarTransition in the XAML), so the sharp picture fades in over the thumbnail.
    private void FullImage_ImageOpened(object sender, RoutedEventArgs e)
    {
        FullImage.Opacity = 1;
        ViewModel.ReportImageOpened();
    }

    private void FullImage_ImageFailed(object sender, ExceptionRoutedEventArgs e) => ViewModel.ReportImageFailed();

    private void GoBack_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
            args.Handled = true;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }

    // The mouse's "back" side button.
    private void Page_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsXButton1Pressed && Frame.CanGoBack)
        {
            Frame.GoBack();
            e.Handled = true;
        }
    }
}
