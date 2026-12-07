namespace Kitchen.Platform;

/// <summary>A window the machine has open, as the desktop layer sees it.</summary>
public sealed record WindowSnapshot(
    string Id,
    string App,
    string Title,
    string Target,
    bool IsActive,
    nint Handle = 0,
    byte[]? ThumbnailPng = null,
    int PixelWidth = 1600,
    int PixelHeight = 900);

/// <summary>A real recent file or system screenshot discovered from the OS.</summary>
public sealed record RecentSnapshotSeed(
    string Kind,
    string Title,
    string Path,
    DateTimeOffset At,
    byte[]? ThumbnailBytes = null);

/// <summary>One live open tab discovered inside a running desktop browser window.</summary>
public sealed record LiveBrowserTab(
    string Title,
    string AutomationId,
    string Url,
    bool IsActive);

/// <summary>Something read from the system clipboard.</summary>
public sealed record ClipboardPayload(
    string Kind,
    string Title,
    string TextBody,
    byte[]? ImagePng = null,
    IReadOnlyList<string>? FilePaths = null);

/// <summary>
/// Everything the application needs from the operating system that a UI framework does not give it.
/// </summary>
/// <remarks>
/// This is the boundary that keeps the application portable: no view, no state and no controller may call Win32,
/// UI Automation, the clipboard or a hotkey API directly. <see cref="WindowsDesktop"/> implements it on Windows;
/// another system implements the same interface and returns <see langword="false"/> (or an empty list) where it
/// cannot do the thing, and the interface degrades gracefully.
/// </remarks>
public interface IDesktopAdapter
{
    /// <summary>Makes a window ignore the pointer, or take it again. False where the system has no such switch.</summary>
    bool TrySetClickThrough(nint handle, bool on);

    /// <summary>Keeps a window above the others even while it is inactive.</summary>
    bool TrySetAlwaysOnTop(nint handle, bool on);

    /// <summary>Gives a window the system's blur behind its translucent content. False where the system has none.</summary>
    bool TryEnableBlur(nint handle, uint tint);

    /// <summary>Removes the window's thick border/caption so a transparent overlay or pet has no stray chrome.</summary>
    bool TryApplyFramelessOverlay(nint handle, bool hideFromTaskbar = false, bool noActivate = false);

    /// <summary>Disables OS window open/close/maximize transition animations on the handle.</summary>
    bool TryDisableWindowTransitions(nint handle);

    /// <summary>Ensures <paramref name="topHandle"/> stays above <paramref name="belowHandle"/> in Z-order without activating.</summary>
    bool TryEnsureWindowAbove(nint topHandle, nint belowHandle);

    /// <summary>Clips a window's OS hit-test &amp; paint region to an ellipse in logical pixels, or clears it when <paramref name="clear"/> is true.</summary>
    bool TrySetEllipticRegion(nint handle, float logicalLeft, float logicalTop, float logicalRight, float logicalBottom, bool clear = false);

    /// <summary>Gets the current pointer position in screen physical pixels.</summary>
    bool TryGetCursorScreenPoint(out int x, out int y);

    /// <summary>Gets a window's bounding rectangle in screen physical pixels.</summary>
    bool TryGetWindowRect(nint handle, out int left, out int top, out int right, out int bottom);

    /// <summary>Moves a window to screen physical pixel coordinates without resizing or activating it.</summary>
    bool TryMoveWindow(nint handle, int screenX, int screenY);

    /// <summary>Gets the DPI scale factor of the monitor that holds a window (1.0 = 96 DPI).</summary>
    float GetWindowScale(nint handle);

    /// <summary>Gets the primary work-area bottom-right anchor for initial pet placement in logical pixels.</summary>
    (float X, float Y) GetPrimaryWorkAreaCorner(float windowWidth, float windowHeight, float margin = 24f);

    /// <summary>Registers a global hotkey; false where the system refuses or has none.</summary>
    bool TryRegisterHotkey(string accelerator, Action callback);

    /// <summary>Reads rich content (image, files, or text) from the clipboard.</summary>
    ClipboardPayload? ReadClipboard();

    /// <summary>Lists the visible top-level windows other applications have open, with optional thumbnails.</summary>
    IReadOnlyList<WindowSnapshot> EnumerateWindows(bool includeThumbnails = true, int maxCount = 12);

    /// <summary>Captures a single window as a small BMP byte array suitable for Fuju's WIC image decoder.</summary>
    byte[]? CaptureWindowThumbnail(nint handle, int maxWidth = 240, int maxHeight = 135);

    /// <summary>Extracts a real OS thumbnail for a file or folder when available; null if only a generic icon exists.</summary>
    byte[]? CaptureFileThumbnail(string path, int maxWidth = 240, int maxHeight = 160);

    /// <summary>Returns the OS clipboard change sequence counter (0 when unavailable).</summary>
    uint GetClipboardSequenceNumber();

    /// <summary>Collects real recent files and system screenshots from the OS for the snapshot tray.</summary>
    IReadOnlyList<RecentSnapshotSeed> CollectRecentSnapshots(int maxCount = 8);

    /// <summary>Inspects a single window's UI Automation tree with strict depth and pagination limits.</summary>
    UiaInspectResult InspectWindowElements(nint handle, string? parentElementId = null, string? controlTypeFilter = null, string? query = null, int maxDepth = 4, int limit = 40, int offset = 0);

    /// <summary>Resolves a previously inspected UIA element id back to its bounding rectangle.</summary>
    bool TryResolveElement(string elementId, out UiaElementInfo? element);

    /// <summary>Opens a new terminal window in <paramref name="workingDirectory"/> when supported.</summary>
    bool TryOpenTerminal(string workingDirectory);

    /// <summary>Opens a URL in the default desktop browser.</summary>
    bool TryOpenUrl(string url);

    /// <summary>Opens the OS file manager at <paramref name="path"/>.</summary>
    bool TryRevealPath(string path);

    /// <summary>Reclaims OS keyboard focus for <paramref name="handle"/> (e.g. from an embedded child WebView).</summary>
    bool TryFocusWindow(nint handle) => false;

    /// <summary>Enumerates live open tabs inside a running desktop browser window when UIA exposes them.</summary>
    IReadOnlyList<LiveBrowserTab> EnumerateBrowserTabs(nint windowHandle, string windowTitle, string appName, int maxTabs = 24) => [];




}
