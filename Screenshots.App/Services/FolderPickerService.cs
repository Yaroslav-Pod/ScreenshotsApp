using System.Threading.Tasks;
using Microsoft.Windows.Storage.Pickers;

namespace Screenshots.App.Services;

/// <summary>Lets the user pick a folder. Keeps the window out of the ViewModels.</summary>
public sealed class FolderPickerService
{
    private readonly MainWindow _window;

    public FolderPickerService(MainWindow window)
    {
        _window = window;
    }

    /// <summary>The chosen folder's path, or null when the user cancels.</summary>
    public async Task<string?> PickFolderAsync()
    {
        // The picker takes the window's id directly, so no window-handle interop is needed.
        var picker = new FolderPicker(_window.AppWindow.Id);
        var result = await picker.PickSingleFolderAsync();
        return result?.Path;
    }
}
