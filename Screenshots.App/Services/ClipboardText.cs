using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;

namespace Screenshots.App.Services;

/// <summary>Puts text on the system clipboard. Call it on the UI thread.</summary>
internal static class ClipboardText
{
    private const int Attempts = 3;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(75);

    /// <summary>
    /// Another program (clipboard history, a listener) may hold the clipboard for a moment right after it changes,
    /// and the call then fails with a COMException. Both steps are tried a few times; any other exception goes up at once.
    /// Throws when the text could not be set. A failed flush alone is not an error: the text is already on the
    /// clipboard and stays there while the app runs; only its survival after the app closes is not guaranteed.
    /// </summary>
    public static async Task CopyAsync(string text)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var package = new DataPackage();
                package.SetText(text);
                Clipboard.SetContent(package);
                break;
            }
            catch (COMException ex) when (attempt < Attempts)
            {
                LogFailure("SetContent", attempt, ex);
                await Task.Delay(RetryDelay);
            }
            catch (COMException ex)
            {
                LogFailure("SetContent", attempt, ex);
                throw;
            }
        }

        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                // Keeps the text on the clipboard after the app is closed.
                Clipboard.Flush();
                return;
            }
            catch (COMException ex)
            {
                LogFailure("Flush", attempt, ex);
                if (attempt < Attempts)
                {
                    await Task.Delay(RetryDelay);
                }
            }
        }
    }

    // Debug builds only; the line holds the call, the try number and the HRESULT, never the text.
    private static void LogFailure(string call, int attempt, COMException ex)
    {
        Debug.WriteLine($"Clipboard {call} failed, try {attempt} of {Attempts}: HRESULT 0x{ex.HResult:X8}");
    }
}
