using System.Runtime.InteropServices;
using Wynil.Core.Logging;

namespace Wynil.Wallpaper;

internal static partial class WorkerWInterop
{
    private const uint SpawnWorkerMessage = 0x052C;
    private const int GwlExStyle = -20;
    private const int GwlStyle = -16;
    private const long WsChild = 0x40000000L;
    private const long WsVisible = 0x10000000L;
    private const long WsClipSiblings = 0x04000000L;
    private const long WsClipChildren = 0x02000000L;
    private const long WsPopup = 0x80000000L;
    private const long WsExTransparent = 0x00000020L;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExNoActivate = 0x08000000L;
    private const long WsExTopMost = 0x00000008L;
    private const long WsExAppWindow = 0x00040000L;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint GaRoot = 2;

    public static bool AttachBehindDesktopIcons(nint window, System.Drawing.Rectangle bounds)
    {
        var hierarchy = FindDesktopHierarchy();
        if (hierarchy.WallpaperWorker == nint.Zero || hierarchy.IconList == nint.Zero)
        {
            WriteDiagnostics(hierarchy, window, "attachment rejected: desktop hierarchy incomplete");
            return false;
        }

        _ = SetParent(window, hierarchy.WallpaperWorker);
        var styles = GetWindowLongPtr(window, GwlStyle).ToInt64();
        styles = (styles | WsChild | WsVisible | WsClipSiblings | WsClipChildren) & ~WsPopup;
        _ = SetWindowLongPtr(window, GwlStyle, new nint(styles));
        var exStyles = GetWindowLongPtr(window, GwlExStyle).ToInt64();
        exStyles = (exStyles | WsExTransparent | WsExToolWindow | WsExNoActivate) & ~(WsExTopMost | WsExAppWindow);
        _ = SetWindowLongPtr(window, GwlExStyle, new nint(exStyles));
        // The WorkerW also contains Windows' static wallpaper composition child. Keep
        // Wynil above that child, while the entire WorkerW remains below the
        // separate SHELLDLL_DefView/SysListView32 icon host.
        var attached = GetParent(window) == hierarchy.WallpaperWorker && Place(window, bounds);
        WriteDiagnostics(hierarchy, window, attached ? "attached" : "attachment failed");
        return attached;
    }

    /// <summary>
    /// Positions a child of WorkerW from screen coordinates. WorkerW starts at the top-left of the
    /// virtual desktop, which is not (0,0) when a monitor sits left of or above the primary one.
    /// </summary>
    public static bool Place(nint window, System.Drawing.Rectangle bounds)
    {
        var origin = new NativePoint { X = bounds.X, Y = bounds.Y };
        return ScreenToClient(GetParent(window), ref origin) &&
            SetWindowPos(window, nint.Zero, origin.X, origin.Y, bounds.Width, bounds.Height, SwpNoActivate | SwpShowWindow);
    }

    /// <summary>False after Explorer restarts: it destroys WorkerW together with every child window.</summary>
    public static bool IsAttached(nint window) =>
        window != nint.Zero && IsWindow(window) && ClassName(GetParent(window)) == "WorkerW";

    public static bool IsAltPressed() => (GetAsyncKeyState(0x12) & 0x8000) != 0;

    /// <summary>The low bit reports a press since the previous call, so fast clicks between polls are not lost.</summary>
    public static bool ConsumeLeftClick() => (GetAsyncKeyState(0x01) & 1) != 0;

    public static bool TryGetCursorPosition(out System.Drawing.Point point)
    {
        var success = GetCursorPos(out var nativePoint);
        point = new(nativePoint.X, nativePoint.Y);
        return success;
    }

    public static bool IsDesktopAt(System.Drawing.Point point) =>
        ClassName(GetAncestor(WindowFromPoint(new NativePoint { X = point.X, Y = point.Y }), GaRoot)) is "Progman" or "WorkerW";

    /// <summary>Bounds of the monitor fully covered by the foreground application, or null.</summary>
    public static System.Drawing.Rectangle? GetFullscreenApplicationBounds()
    {
        var foreground = GetForegroundWindow();
        if (foreground == nint.Zero || IsIconic(foreground)) return null;
        // The wallpaper itself covers the whole monitor and must never pause because of that.
        _ = GetWindowThreadProcessId(foreground, out var process);
        if (process == Environment.ProcessId) return null;
        // Clicking the desktop makes the shell's own screen-sized windows the foreground application.
        if (ClassName(foreground) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "XamlExplorerHostIslandWindow" or "ForegroundStaging" or "Windows.UI.Core.CoreWindow") return null;
        if (!GetWindowRect(foreground, out var rectangle)) return null;
        var screen = System.Windows.Forms.Screen.FromHandle(foreground).Bounds;
        return rectangle.Left <= screen.Left && rectangle.Top <= screen.Top &&
            rectangle.Right >= screen.Right && rectangle.Bottom >= screen.Bottom ? screen : null;
    }

    public static nint ForegroundWindow => GetForegroundWindow();

    /// <summary>Attaching to the desktop makes the wallpaper the foreground window; give the keyboard back to whoever had it.</summary>
    public static void ReturnForeground(nint previous, nint wallpaper)
    {
        if (previous != nint.Zero && previous != wallpaper && GetForegroundWindow() == wallpaper) _ = SetForegroundWindow(previous);
    }

    private static unsafe string ClassName(nint window)
    {
        if (window == nint.Zero) return string.Empty;
        const int capacity = 256;
        var buffer = stackalloc char[capacity];
        var length = GetClassName(window, buffer, capacity);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    /// <summary>
    /// Asks the shell for its background layer. Call once before attaching a set of windows: repeating
    /// the request can recreate the layer and destroy the windows that are already in it.
    /// </summary>
    public static void RequestWallpaperLayer()
    {
        var progman = FindWindow("Progman", null);
        if (progman == nint.Zero) return;
        // Windows 10 accepts the classic message; current Windows 11 shells require the
        // undocumented 0xD handshake before exposing/reordering background WorkerWs.
        _ = SendMessageTimeout(progman, SpawnWorkerMessage, new nint(0xD), nint.Zero, 0, 1000, out _);
        _ = SendMessageTimeout(progman, SpawnWorkerMessage, new nint(0xD), new nint(1), 0, 1000, out _);
    }

    private static DesktopHierarchy FindDesktopHierarchy()
    {
        var progman = FindWindow("Progman", null);
        if (progman == nint.Zero) return default;
        nint iconWorker = nint.Zero;
        nint shellView = nint.Zero;
        nint iconList = nint.Zero;
        nint wallpaperWorker = nint.Zero;

        EnumWindows((topHandle, _) =>
        {
            var candidate = FindWindowEx(topHandle, nint.Zero, "SHELLDLL_DefView", null);
            if (candidate == nint.Zero) return true;
            iconWorker = topHandle;
            shellView = candidate;
            iconList = FindWindowEx(shellView, nint.Zero, "SysListView32", "FolderView");
            if (iconList == nint.Zero) iconList = FindWindowEx(shellView, nint.Zero, "SysListView32", null);
            wallpaperWorker = FindWindowEx(nint.Zero, topHandle, "WorkerW", null);
            return false;
        }, nint.Zero);

        // Current Windows 11 can keep SHELLDLL_DefView under Progman and create the
        // wallpaper WorkerW as another *child* of Progman instead of a top-level peer.
        // That child is the composited background surface; parenting directly to
        // Progman leaves us hidden beneath the opaque desktop view.
        if (wallpaperWorker == nint.Zero && iconWorker == progman)
            wallpaperWorker = FindWindowEx(progman, nint.Zero, "WorkerW", null);
        return new(progman, iconWorker, shellView, iconList, wallpaperWorker);
    }

    private static void WriteDiagnostics(DesktopHierarchy hierarchy, nint wallpaper, string result) =>
        AppLog.Write("wallpaper.attach", new
        {
            result,
            progman = Hex(hierarchy.Progman), iconWorker = Hex(hierarchy.IconWorker), shellView = Hex(hierarchy.ShellView),
            iconList = Hex(hierarchy.IconList), wallpaperWorker = Hex(hierarchy.WallpaperWorker), wallpaper = Hex(wallpaper)
        });

    private static string Hex(nint handle) => $"0x{handle:X}";

    private readonly record struct DesktopHierarchy(nint Progman, nint IconWorker, nint ShellView, nint IconList, nint WallpaperWorker);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindow(string className, string? windowName);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowEx(nint parent, nint after, string className, string? windowName);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(EnumWindowsProc callback, nint parameter);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SetParent(nint child, nint parent);

    [LibraryImport("user32.dll")]
    private static partial nint GetParent(nint child);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static partial nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int virtualKey);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out NativeRectangle rectangle);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ScreenToClient(nint window, ref NativePoint point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint WindowFromPoint(NativePoint point);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(nint window, char* name, int capacity);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectangle { public int Left; public int Top; public int Right; public int Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    private delegate bool EnumWindowsProc(nint window, nint parameter);
}
