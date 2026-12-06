using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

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
    bool TryApplyFramelessOverlay(nint handle, bool hideFromTaskbar = false);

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
}

/// <summary>The Windows implementation of <see cref="IDesktopAdapter"/>. Native AOT friendly: pure P/Invoke, no System.Drawing.</summary>
public sealed unsafe class WindowsDesktop : IDesktopAdapter
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const nint WsCaption = 0x00C00000;
    private const nint WsThickFrame = 0x00040000;
    private const nint WsMinimizeBox = 0x00020000;
    private const nint WsMaximizeBox = 0x00010000;
    private const nint WsSysMenu = 0x00080000;
    private const nint WsExTransparent = 0x00000020;
    private const nint WsExToolWindow = 0x00000080;
    private const nint WsExTopMost = 0x00000008;
    private const nint WsExAppWindow = 0x00040000;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    private const int WcaAccentPolicy = 19;
    private const int AccentEnableBlurBehind = 3;
    private const int AccentEnableAcrylicBlurBehind = 4;

    private const uint DwmwaCloaked = 14;
    private const uint DwmwaWindowCornerPreference = 33;
    private const uint DwmwcpDoNotRound = 1;

    private const uint CfUnicodeText = 13;
    private const uint CfDib = 8;
    private const uint CfHdrop = 15;
    private const uint PwRenderFullContent = 2;
    private const uint Srccopy = 0x00CC0020;
    private const uint Halftone = 4;
    private const uint BiRgb = 0;
    private const uint DibRgbColors = 0;
    private const uint SpiGetWorkArea = 0x0030;

    private static readonly int CurrentPid = Environment.ProcessId;

    /// <summary>The adapter of this run.</summary>
    public static WindowsDesktop Instance { get; } = new();

    /// <inheritdoc/>
    public bool TrySetClickThrough(nint handle, bool on)
    {
        if (!OperatingSystem.IsWindows() || handle == 0)
            return false;

        nint ex = GetWindowLongPtrW(handle, GwlExStyle);
        nint next = on ? (ex | WsExTransparent) : (ex & ~WsExTransparent);
        if (next == ex)
            return true;

        SetWindowLongPtrW(handle, GwlExStyle, next);
        return SetWindowPos(handle, 0, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    /// <inheritdoc/>
    public bool TrySetAlwaysOnTop(nint handle, bool on)
    {
        if (!OperatingSystem.IsWindows() || handle == 0)
            return false;

        nint insertAfter = on ? (nint)(-1) : (nint)(-2);
        return SetWindowPos(handle, insertAfter, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <inheritdoc/>
    public bool TryApplyFramelessOverlay(nint handle, bool hideFromTaskbar = false)
    {
        if (!OperatingSystem.IsWindows() || handle == 0)
            return false;

        nint style = GetWindowLongPtrW(handle, GwlStyle);
        nint stripped = style & ~(WsCaption | WsThickFrame | WsMinimizeBox | WsMaximizeBox | WsSysMenu);
        SetWindowLongPtrW(handle, GwlStyle, stripped);

        if (hideFromTaskbar)
        {
            nint ex = GetWindowLongPtrW(handle, GwlExStyle);
            ex = (ex | WsExToolWindow) & ~WsExAppWindow;
            SetWindowLongPtrW(handle, GwlExStyle, ex);
        }

        uint pref = DwmwcpDoNotRound;
        _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, &pref, sizeof(uint));

        return SetWindowPos(handle, 0, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    /// <inheritdoc/>
    public bool TryEnableBlur(nint handle, uint tint)
    {
        if (!OperatingSystem.IsWindows() || handle == 0)
            return false;

        if (ApplyAccent(handle, AccentEnableAcrylicBlurBehind, tint))
            return true;
        return ApplyAccent(handle, AccentEnableBlurBehind, tint);
    }

    /// <inheritdoc/>
    public bool TryGetCursorScreenPoint(out int x, out int y)
    {
        x = 0;
        y = 0;
        if (!OperatingSystem.IsWindows())
            return false;
        if (!GetCursorPos(out WinPoint pt))
            return false;
        x = pt.X;
        y = pt.Y;
        return true;
    }

    /// <inheritdoc/>
    public bool TryGetWindowRect(nint handle, out int left, out int top, out int right, out int bottom)
    {
        left = top = right = bottom = 0;
        if (!OperatingSystem.IsWindows() || handle == 0)
            return false;
        if (!GetWindowRect(handle, out WinRect r))
            return false;
        left = r.Left;
        top = r.Top;
        right = r.Right;
        bottom = r.Bottom;
        return true;
    }

    /// <inheritdoc/>
    public bool TryMoveWindow(nint handle, int screenX, int screenY)
    {
        if (!OperatingSystem.IsWindows() || handle == 0)
            return false;
        return SetWindowPos(handle, 0, screenX, screenY, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    /// <inheritdoc/>
    public float GetWindowScale(nint handle)
    {
        if (!OperatingSystem.IsWindows() || handle == 0)
            return 1f;
        uint dpi = GetDpiForWindow(handle);
        return dpi >= 96 ? dpi / 96f : 1f;
    }

    /// <inheritdoc/>
    public (float X, float Y) GetPrimaryWorkAreaCorner(float windowWidth, float windowHeight, float margin = 24f)
    {
        if (!OperatingSystem.IsWindows())
            return (1200f, 680f);

        WinRect work = default;
        if (!SystemParametersInfoW(SpiGetWorkArea, 0, &work, 0))
            return (1200f, 680f);

        uint dpi = GetDpiForSystem();
        float scale = dpi >= 96 ? dpi / 96f : 1f;
        float right = work.Right / scale;
        float bottom = work.Bottom / scale;
        return (Math.Max(16f, right - windowWidth - margin), Math.Max(16f, bottom - windowHeight - margin));
    }

    /// <inheritdoc/>
    public bool TryRegisterHotkey(string accelerator, Action callback) => false;

    /// <inheritdoc/>
    public ClipboardPayload? ReadClipboard()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        if (!TryOpenClipboard())
            return null;

        try
        {
            // 1. Files (CF_HDROP)
            if (IsClipboardFormatAvailable(CfHdrop))
            {
                nint hDrop = GetClipboardData(CfHdrop);
                if (hDrop != 0)
                {
                    uint count = DragQueryFileW(hDrop, 0xFFFFFFFF, null, 0);
                    if (count > 0)
                    {
                        var files = new List<string>((int)Math.Min(count, 32));
                        char[] buffer = new char[1024];
                        fixed (char* ptr = buffer)
                        {
                            for (uint i = 0; i < Math.Min(count, 32); i++)
                            {
                                uint len = DragQueryFileW(hDrop, i, ptr, (uint)buffer.Length);
                                if (len > 0)
                                    files.Add(new string(ptr, 0, (int)len));
                            }
                        }

                        if (files.Count > 0)
                        {
                            string title = files.Count == 1
                                ? Path.GetFileName(files[0])
                                : Path.GetFileName(files[0]) + $" (+{files.Count - 1})";
                            byte[]? imgBytes = null;
                            if (files.Count == 1 && IsImagePath(files[0]) && File.Exists(files[0]))
                            {
                                try
                                {
                                    var info = new FileInfo(files[0]);
                                    if (info.Length <= 8 * 1024 * 1024)
                                        imgBytes = File.ReadAllBytes(files[0]);
                                }
                                catch
                                {
                                    // Keep as file card if unreadable.
                                }
                            }

                            return new ClipboardPayload(
                                imgBytes is not null ? "image" : "file",
                                title,
                                string.Join("\n", files),
                                imgBytes,
                                files);
                        }
                    }
                }
            }

            // 2. Image (CF_DIB -> BMP bytes for WIC)
            if (IsClipboardFormatAvailable(CfDib))
            {
                nint hDib = GetClipboardData(CfDib);
                if (hDib != 0)
                {
                    nuint dibSize = GlobalSize(hDib);
                    void* dibPtr = GlobalLock(hDib);
                    if (dibPtr is not null && dibSize >= 40 && dibSize <= 32 * 1024 * 1024)
                    {
                        try
                        {
                            byte[]? bmp = WrapDibAsBmp(dibPtr, (int)dibSize);
                            if (bmp is not null)
                                return new ClipboardPayload("image", "clipboard.bmp", string.Empty, bmp);
                        }
                        finally
                        {
                            GlobalUnlock(hDib);
                        }
                    }
                }
            }

            // 3. Text (CF_UNICODETEXT)
            if (IsClipboardFormatAvailable(CfUnicodeText))
            {
                nint hText = GetClipboardData(CfUnicodeText);
                if (hText != 0)
                {
                    char* textPtr = (char*)GlobalLock(hText);
                    if (textPtr is not null)
                    {
                        try
                        {
                            string text = Marshal.PtrToStringUni((nint)textPtr) ?? string.Empty;
                            string trimmed = text.Trim();
                            if (trimmed.Length > 0)
                            {
                                bool isUrl = Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
                                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
                                string firstLine = trimmed.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0];
                                if (firstLine.Length > 48)
                                    firstLine = firstLine[..48] + "…";
                                return new ClipboardPayload(isUrl ? "link" : "text", firstLine, trimmed);
                            }
                        }
                        finally
                        {
                            GlobalUnlock(hText);
                        }
                    }
                }
            }
        }
        finally
        {
            CloseClipboard();
        }

        return null;
    }

    /// <inheritdoc/>
    public IReadOnlyList<WindowSnapshot> EnumerateWindows(bool includeThumbnails = true, int maxCount = 12)
    {
        if (!OperatingSystem.IsWindows())
            return [];

        nint foreground = GetForegroundWindow();
        var list = new List<WindowSnapshot>();

        EnumWindows((hwnd, _) =>
        {
            if (list.Count >= maxCount)
                return false;

            if (!IsWindowVisible(hwnd) || IsIconic(hwnd))
                return true;

            // Skip cloaked UWP/shell windows and tool windows.
            uint cloaked = 0;
            if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, &cloaked, sizeof(uint)) == 0 && cloaked != 0)
                return true;

            nint ex = GetWindowLongPtrW(hwnd, GwlExStyle);
            if ((ex & WsExToolWindow) != 0)
                return true;

            uint pid = 0;
            uint threadId = GetWindowThreadProcessId(hwnd, &pid);
            if (threadId == 0 || pid == 0 || pid == (uint)CurrentPid)
                return true;

            int len = GetWindowTextLengthW(hwnd);
            if (len <= 0)
                return true;

            char[] titleBuf = new char[Math.Min(len + 1, 256)];
            string title;
            fixed (char* ptr = titleBuf)
            {
                int copied = GetWindowTextW(hwnd, ptr, titleBuf.Length);
                title = copied > 0 ? new string(ptr, 0, copied).Trim() : string.Empty;
            }

            if (string.IsNullOrWhiteSpace(title) || title == "Program Manager")
                return true;

            if (!GetWindowRect(hwnd, out WinRect rect))
                return true;
            if (rect.Right - rect.Left < 120 || rect.Bottom - rect.Top < 80)
                return true;

            string appName = ResolveProcessName(pid);
            if (string.Equals(appName, "TextInputHost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(appName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
            {
                // Keep real UWP apps only if they have a meaningful title; skip empty shell frames.
                if (title.Length < 2)
                    return true;
            }

            int winW = rect.Right - rect.Left;
            int winH = rect.Bottom - rect.Top;
            byte[]? thumb = includeThumbnails ? CaptureWindowThumbnail(hwnd, 420, 220) : null;
            list.Add(new WindowSnapshot(
                Id: "hwnd-" + hwnd.ToString("X"),
                App: appName,
                Title: title,
                Target: appName,
                IsActive: hwnd == foreground,
                Handle: hwnd,
                ThumbnailPng: thumb,
                PixelWidth: winW,
                PixelHeight: winH));

            return true;
        }, 0);

        return list;
    }

    /// <inheritdoc/>
    public byte[]? CaptureWindowThumbnail(nint handle, int maxWidth = 240, int maxHeight = 135)
    {
        if (handle == 0)
            return null;
        if (!GetWindowRect(handle, out WinRect rect))
            return null;

        int srcW = rect.Right - rect.Left;
        int srcH = rect.Bottom - rect.Top;
        if (srcW < 32 || srcH < 32 || srcW > 8192 || srcH > 8192)
            return null;

        float scale = Math.Min((float)maxWidth / srcW, (float)maxHeight / srcH);
        int dstW = Math.Max(16, (int)Math.Round(srcW * scale));
        int dstH = Math.Max(12, (int)Math.Round(srcH * scale));

        nint screenDc = GetDC(0);
        if (screenDc == 0)
            return null;

        nint srcDc = 0;
        nint srcBmp = 0;
        nint srcOld = 0;
        nint dstDc = 0;
        nint dstBmp = 0;
        nint dstOld = 0;

        try
        {
            srcDc = CreateCompatibleDC(screenDc);
            srcBmp = CreateCompatibleBitmap(screenDc, srcW, srcH);
            if (srcDc == 0 || srcBmp == 0)
                return null;

            srcOld = SelectObject(srcDc, srcBmp);
            if (!PrintWindow(handle, srcDc, PwRenderFullContent))
                return null;

            dstDc = CreateCompatibleDC(screenDc);
            var bmi = new BitmapInfoHeader
            {
                Size = (uint)sizeof(BitmapInfoHeader),
                Width = dstW,
                Height = -dstH, // top-down DIB
                Planes = 1,
                BitCount = 32,
                Compression = BiRgb,
            };

            void* bits = null;
            dstBmp = CreateDIBSection(dstDc, &bmi, DibRgbColors, &bits, 0, 0);
            if (dstDc == 0 || dstBmp == 0 || bits is null)
                return null;

            dstOld = SelectObject(dstDc, dstBmp);
            SetStretchBltMode(dstDc, Halftone);
            SetBrushOrgEx(dstDc, 0, 0, null);
            if (!StretchBlt(dstDc, 0, 0, dstW, dstH, srcDc, 0, 0, srcW, srcH, Srccopy))
                return null;

            // Check that PrintWindow didn't return an all-zero buffer.
            int pixelBytes = dstW * dstH * 4;
            byte* p = (byte*)bits;
            bool anyNonZero = false;
            int step = Math.Max(4, pixelBytes / 256) & ~3;
            for (int i = 0; i < pixelBytes; i += step)
            {
                if ((p[i] | p[i + 1] | p[i + 2]) != 0)
                {
                    anyNonZero = true;
                    break;
                }
            }

            if (!anyNonZero)
                return null;

            // Force opaque alpha so WIC/Fuju displays it cleanly even for GDI windows whose alpha byte is 0.
            for (int i = 3; i < pixelBytes; i += 4)
                p[i] = 255;

            return EncodeBmp32(bits, dstW, dstH);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (dstOld != 0) SelectObject(dstDc, dstOld);
            if (dstBmp != 0) DeleteObject(dstBmp);
            if (dstDc != 0) DeleteDC(dstDc);
            if (srcOld != 0) SelectObject(srcDc, srcOld);
            if (srcBmp != 0) DeleteObject(srcBmp);
            if (srcDc != 0) DeleteDC(srcDc);
            ReleaseDC(0, screenDc);
        }
    }

    private static byte[] EncodeBmp32(void* topDownBgra, int width, int height)
    {
        int pixelBytes = width * height * 4;
        const int HeaderSize = 14 + 40;
        byte[] result = new byte[HeaderSize + pixelBytes];

        // BITMAPFILEHEADER (14 bytes)
        result[0] = (byte)'B';
        result[1] = (byte)'M';
        WriteInt32(result, 2, result.Length);
        WriteInt32(result, 10, HeaderSize);

        // BITMAPINFOHEADER (40 bytes)
        WriteInt32(result, 14, 40);
        WriteInt32(result, 18, width);
        WriteInt32(result, 22, -height);
        WriteInt16(result, 26, 1);
        WriteInt16(result, 28, 32);
        WriteInt32(result, 30, 0);
        WriteInt32(result, 34, pixelBytes);

        Marshal.Copy((nint)topDownBgra, result, HeaderSize, pixelBytes);
        return result;
    }

    private static byte[]? WrapDibAsBmp(void* dibPtr, int dibSize)
    {
        var header = *(BitmapInfoHeader*)dibPtr;
        if (header.Size < 40 || header.Width <= 0 || header.Height == 0)
            return null;

        int paletteEntries = header.ClrUsed != 0
            ? (int)header.ClrUsed
            : (header.BitCount <= 8 ? (1 << header.BitCount) : 0);
        int extraMasks = header.Compression == 3 && header.Size == 40 ? 12 : 0;
        int pixelOffset = 14 + (int)header.Size + (paletteEntries * 4) + extraMasks;
        if (pixelOffset >= 14 + dibSize)
            return null;

        byte[] bmp = new byte[14 + dibSize];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        WriteInt32(bmp, 2, bmp.Length);
        WriteInt32(bmp, 10, pixelOffset);
        Marshal.Copy((nint)dibPtr, bmp, 14, dibSize);
        return bmp;
    }

    private static void WriteInt16(byte[] buf, int offset, short value)
    {
        buf[offset] = (byte)(value & 0xFF);
        buf[offset + 1] = (byte)((value >> 8) & 0xFF);
    }

    private static void WriteInt32(byte[] buf, int offset, int value)
    {
        buf[offset] = (byte)(value & 0xFF);
        buf[offset + 1] = (byte)((value >> 8) & 0xFF);
        buf[offset + 2] = (byte)((value >> 16) & 0xFF);
        buf[offset + 3] = (byte)((value >> 24) & 0xFF);
    }

    private static bool TryOpenClipboard()
    {
        for (int i = 0; i < 6; i++)
        {
            if (OpenClipboard(0))
                return true;
            Thread.Sleep(5);
        }

        return false;
    }

    private static bool IsImagePath(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".gif", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveProcessName(uint pid)
    {
        try
        {
            using Process proc = Process.GetProcessById((int)pid);
            string name = proc.ProcessName;
            return name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : "Window";
        }
        catch
        {
            return "Window";
        }
    }

    private static bool ApplyAccent(nint handle, int state, uint tint)
    {
        var policy = new AccentPolicy
        {
            AccentState = state,
            AccentFlags = 2,
            GradientColor = tint,
            AnimationId = 0,
        };

        var data = new WindowCompositionAttributeData
        {
            Attribute = WcaAccentPolicy,
            Data = (nint)(&policy),
            SizeOfData = sizeof(AccentPolicy),
        };
        try
        {
            return SetWindowCompositionAttribute(handle, ref data) != 0;
        }
        catch
        {
            return false;
        }
    }

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(nint hwnd, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtrW(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out WinPoint point);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out WinRect rect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfoW(uint action, uint param, void* outParam, uint winIni);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, uint* pid);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLengthW(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextW(nint hwnd, char* buffer, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(nint hwnd, nint hdc, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint hdc);

    [DllImport("user32.dll")]
    private static extern bool OpenClipboard(nint owner);

    [DllImport("user32.dll")]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll")]
    private static extern nint GetClipboardData(uint format);

    [DllImport("kernel32.dll")]
    private static extern void* GlobalLock(nint mem);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(nint mem);

    [DllImport("kernel32.dll")]
    private static extern nuint GlobalSize(nint mem);

    [DllImport("shell32.dll")]
    private static extern uint DragQueryFileW(nint hDrop, uint fileIndex, char* buffer, uint cch);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, uint attr, void* value, uint size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, uint attr, void* value, uint size);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint hdc, int w, int h);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint obj);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(nint hdc, uint mode);

    [DllImport("gdi32.dll")]
    private static extern bool SetBrushOrgEx(nint hdc, int x, int y, void* prev);

    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(nint dst, int dx, int dy, int dw, int dh, nint src, int sx, int sy, int sw, int sh, uint rop);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint hdc, BitmapInfoHeader* bmi, uint usage, void** bits, nint section, uint offset);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public nint Data;
        public int SizeOfData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }
}
