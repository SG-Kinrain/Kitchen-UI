using Fuju;

namespace Kitchen.Platform;

/// <summary>A window the machine has open, as the desktop layer sees it.</summary>
public sealed record WindowSnapshot(string Id, string App, string Title, string Target, bool IsActive);

/// <summary>
/// Everything the application needs from the operating system that a UI framework does not give it.
/// </summary>
/// <remarks>
/// This is the boundary that keeps the application portable: no view, no state and no controller may call Win32,
/// UI Automation, the clipboard or a hotkey API directly. <see cref="WindowsDesktop"/> implements it on Windows;
/// another system implements the same interface and returns <see langword="false"/> (or an empty list) where it
/// cannot do the thing, and the interface degrades.
/// </remarks>
public interface IDesktopAdapter
{
    /// <summary>Makes a window ignore the pointer, or take it again. False where the system has no such switch.</summary>
    bool TrySetClickThrough(nint handle, bool on);

    /// <summary>Keeps a window above the others even while it is inactive.</summary>
    bool TrySetAlwaysOnTop(nint handle, bool on);

    /// <summary>Registers a global hotkey; false where the system refuses or has none.</summary>
    bool TryRegisterHotkey(string accelerator, Action callback);

    /// <summary>Reads an image from the clipboard, or null when it holds none.</summary>
    Task<byte[]?> ReadClipboardImageAsync();

    /// <summary>Lists the windows other applications have open.</summary>
    IReadOnlyList<WindowSnapshot> EnumerateWindows();

    /// <summary>Captures a rectangle of the screen, or null where it is not allowed.</summary>
    Task<byte[]?> CaptureAsync(int x, int y, int width, int height);
}

/// <summary>The Windows implementation. Today only what the first version uses is real; the rest says so.</summary>
public sealed class WindowsDesktop : IDesktopAdapter
{
    /// <summary>The adapter of this run.</summary>
    public static WindowsDesktop Instance { get; } = new();

    public bool TrySetClickThrough(nint handle, bool on) => false;

    public bool TrySetAlwaysOnTop(nint handle, bool on) => false;

    public bool TryRegisterHotkey(string accelerator, Action callback) => false;

    public Task<byte[]?> ReadClipboardImageAsync() => Task.FromResult<byte[]?>(null);

    public IReadOnlyList<WindowSnapshot> EnumerateWindows() => [];

    public Task<byte[]?> CaptureAsync(int x, int y, int width, int height) => Task.FromResult<byte[]?>(null);
}
