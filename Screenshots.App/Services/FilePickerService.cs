using System.Threading.Tasks;
using Microsoft.Windows.Storage.Pickers;

namespace Screenshots.App.Services;

/// <summary>Lets the user pick one file. Keeps the window out of the ViewModels.</summary>
public sealed class FilePickerService
{
    private readonly MainWindow _window;

    public FilePickerService(MainWindow window)
    {
        _window = window;
    }

    /// <summary>The chosen file's path, or null when the user cancels.</summary>
    /// <param name="extensions">File types to show, each with its dot, for example ".onnx".</param>
    public async Task<string?> PickFileAsync(params string[] extensions)
    {
        // The picker takes the window's id directly, so no window-handle interop is needed.
        var picker = new FileOpenPicker(_window.AppWindow.Id);
        foreach (var extension in extensions)
        {
            picker.FileTypeFilter.Add(extension);
        }

        var result = await picker.PickSingleFileAsync();
        return result?.Path;
    }
}
