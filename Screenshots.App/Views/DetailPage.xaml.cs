using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Screenshots.App.ViewModels;
using Screenshots.Core.Library;
using Windows.System;

namespace Screenshots.App.Views;

/// <summary>
/// One screenshot of the list the page was opened from: the picture (zoomable), the filmstrip, the recognized text and
/// the facts, with previous and next. Its parts are in <c>DetailPage.Zoom.cs</c> and <c>DetailPage.Filmstrip.cs</c>.
/// </summary>
public sealed partial class DetailPage : Page
{
    public DetailViewModel ViewModel { get; }

    public DetailPage()
    {
        // Frame.Navigate creates pages with this parameterless constructor, so the ViewModel is fetched here.
        // It is registered as transient: every visit gets its own.
        ViewModel = ((App)Application.Current).Services.GetRequiredService<DetailViewModel>();
        InitializeComponent();

        // The page shows many screenshots: when the full picture is cleared for the next one, it fades out again, so
        // the sharp picture of the last screenshot never shows over the new thumbnail.
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DetailViewModel.ImagePath) && ViewModel.ImagePath is null)
            {
                FullImage.Opacity = 0;
            }
        };

        InitializeZoom();
        InitializeBoxes();
        InitializeFilmstrip();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // A parameter that is not a request is shown as "not in the library".
        ViewModel.Attach(e.Parameter as DetailRequest);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        // Removes the ViewModel's handlers and tells the list which screenshot was shown last; see DetailViewModel.Detach.
        ViewModel.Detach();
    }

    // Opacity changes animate (ScalarTransition in the XAML), so the sharp picture fades in over the thumbnail.
    private void FullImage_ImageOpened(object sender, RoutedEventArgs e)
    {
        FullImage.Opacity = 1;
        ViewModel.ReportImageOpened();
    }

    private void FullImage_ImageFailed(object sender, ExceptionRoutedEventArgs e) => ViewModel.ReportImageFailed();

    // The one way back to the list: the Back button, Escape, Alt+Left and the mouse's back button all end here, so one
    // press is one step.
    private void GoBack()
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }

    // Every key of the page. Escape and Alt+Left go back whatever has the focus. The others step aside for a text box,
    // which keeps its own meaning of them (Left/Right move the caret, Ctrl+C copies the selection); Ctrl+C also steps aside
    // for a selection in the recognized text. Left and Right move
    // through the list only at Fit: zoomed in, they are left unhandled, so the ScrollView pans.
    private void Accelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (sender.Key == VirtualKey.Escape || (sender.Key == VirtualKey.Left && sender.Modifiers == VirtualKeyModifiers.Menu))
        {
            args.Handled = Frame.CanGoBack;
            GoBack();
            return;
        }

        if (XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is TextBox)
        {
            return;
        }

        switch (sender.Key)
        {
            case VirtualKey.Left when PictureZoom.IsFit(ZoomScroll.ZoomFactor):
                args.Handled = ExecuteIfPossible(ViewModel.PreviousCommand);
                break;
            case VirtualKey.Right when PictureZoom.IsFit(ZoomScroll.ZoomFactor):
                args.Handled = ExecuteIfPossible(ViewModel.NextCommand);
                break;
            case VirtualKey.C when LinesView.SelectedText.Length == 0:
                // With some text selected the text itself copies the selection; Ctrl+C copies all only when nothing is selected.
                args.Handled = ExecuteIfPossible(ViewModel.CopyTextCommand);
                break;
        }
    }

    private static bool ExecuteIfPossible(ICommand command)
    {
        if (!command.CanExecute(null))
        {
            return false;
        }

        command.Execute(null);
        return true;
    }

    // The mouse's "back" side button.
    private void Page_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsXButton1Pressed && Frame.CanGoBack)
        {
            GoBack();
            e.Handled = true;
        }
    }
}
