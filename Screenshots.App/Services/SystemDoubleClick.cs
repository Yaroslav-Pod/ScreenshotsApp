using System.Runtime.InteropServices;

namespace Screenshots.App.Services;

/// <summary>The double-click time the user chose in Windows settings.</summary>
internal static class SystemDoubleClick
{
    /// <summary>Milliseconds. Read on every call, so a change in Windows settings applies at once.</summary>
    public static int IntervalMs => (int)GetDoubleClickTime();

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();
}
