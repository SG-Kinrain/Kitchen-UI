using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Kitchen.Platform;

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
    private const nint WsExNoActivate = 0x08000000;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    private const int WcaAccentPolicy = 19;
    private const int AccentEnableBlurBehind = 3;
    private const int AccentEnableAcrylicBlurBehind = 4;

    private const uint DwmwaTransitionsForcedisabled = 3;
    private const uint DwmwaCloaked = 14;
    private const uint GwHwndPrev = 3;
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
    public bool TryApplyFramelessOverlay(nint handle, bool hideFromTaskbar = false, bool noActivate = false)
    {
        if (!OperatingSystem.IsWindows() || handle == 0)
            return false;

        nint style = GetWindowLongPtrW(handle, GwlStyle);
        nint stripped = style & ~(WsCaption | WsThickFrame | WsMinimizeBox | WsMaximizeBox | WsSysMenu);
        SetWindowLongPtrW(handle, GwlStyle, stripped);

        if (hideFromTaskbar || noActivate)
        {
            nint ex = GetWindowLongPtrW(handle, GwlExStyle);
            if (hideFromTaskbar)
                ex = (ex | WsExToolWindow) & ~WsExAppWindow;
            if (noActivate)
                ex |= WsExNoActivate;
            SetWindowLongPtrW(handle, GwlExStyle, ex);
        }

        int transitionsDisabled = 1;
        _ = DwmSetWindowAttribute(handle, DwmwaTransitionsForcedisabled, &transitionsDisabled, sizeof(int));

        uint pref = DwmwcpDoNotRound;
        _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, &pref, sizeof(uint));

        return SetWindowPos(handle, 0, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    /// <inheritdoc/>
    public bool TryDisableWindowTransitions(nint handle)
    {
        if (!OperatingSystem.IsWindows() || handle == 0)
            return false;
        int disabled = 1;
        return DwmSetWindowAttribute(handle, DwmwaTransitionsForcedisabled, &disabled, sizeof(int)) == 0;
    }

    /// <inheritdoc/>
    public bool TryEnsureWindowAbove(nint topHandle, nint belowHandle)
    {
        if (!OperatingSystem.IsWindows() || topHandle == 0 || belowHandle == 0 || topHandle == belowHandle)
            return false;

        nint cur = GetWindow(topHandle, GwHwndPrev);
        for (int i = 0; i < 128 && cur != 0; i++)
        {
            if (cur == belowHandle)
                return SetWindowPos(topHandle, (nint)(-1), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
            cur = GetWindow(cur, GwHwndPrev);
        }

        return true;
    }

    /// <inheritdoc/>
    public bool TrySetEllipticRegion(nint handle, float logicalLeft, float logicalTop, float logicalRight, float logicalBottom, bool clear = false)
    {
        if (!OperatingSystem.IsWindows() || handle == 0)
            return false;
        if (clear)
            return SetWindowRgn(handle, 0, true) != 0;

        float scale = GetWindowScale(handle);
        int l = (int)Math.Round(logicalLeft * scale);
        int t = (int)Math.Round(logicalTop * scale);
        int r = (int)Math.Round(logicalRight * scale);
        int b = (int)Math.Round(logicalBottom * scale);
        nint rgn = CreateEllipticRgn(l, t, r, b);
        if (rgn == 0)
            return false;
        if (SetWindowRgn(handle, rgn, true) == 0)
        {
            _ = DeleteObject(rgn);
            return false;
        }
        return true;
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
    private static int _hotkeyId = 1;
    private const uint WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNorepeat = 0x4000;

    /// <inheritdoc/>
    public bool TryRegisterHotkey(string accelerator, Action callback)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(accelerator))
            return false;
        if (!TryParseAccelerator(accelerator, out uint mods, out uint vk))
            return false;

        int id = Interlocked.Increment(ref _hotkeyId);
        using var ready = new ManualResetEventSlim(false);
        bool registered = false;

        var thread = new Thread(() =>
        {
            registered = RegisterHotKey(0, id, mods | ModNorepeat, vk);
            ready.Set();
            if (!registered)
                return;

            try
            {
                while (GetMessageW(out WinMsg msg, 0, 0, 0) > 0)
                {
                    if (msg.Message == WmHotkey && (int)msg.WParam == id)
                        callback();
                }
            }
            finally
            {
                _ = UnregisterHotKey(0, id);
            }
        })
        {
            IsBackground = true,
            Name = "KitchenHotkeyListener",
        };
        thread.Start();
        ready.Wait(300);
        return registered;
    }

    private static bool TryParseAccelerator(string accelerator, out uint mods, out uint vk)
    {
        mods = 0;
        vk = 0;
        foreach (string raw in accelerator.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            string part = raw.Trim();
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase))
                mods |= ModControl;
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                mods |= ModAlt;
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                mods |= ModShift;
            else if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0]))
                vk = char.ToUpperInvariant(part[0]);
        }
        return vk != 0;
    }

    /// <inheritdoc/>
    public ClipboardPayload? ReadClipboard() => WindowsClipboard.Read();

    /// <inheritdoc/>
    public uint GetClipboardSequenceNumber() => WindowsClipboard.GetSequenceNumber();

    /// <inheritdoc/>
    public IReadOnlyList<RecentSnapshotSeed> CollectRecentSnapshots(int maxCount = 8) =>
        WindowsCapture.CollectRecentSnapshots(maxCount);

    /// <inheritdoc/>
    public UiaInspectResult InspectWindowElements(nint handle, string? parentElementId = null, string? controlTypeFilter = null, string? query = null, int maxDepth = 4, int limit = 40, int offset = 0)
    {
        int ox = 0, oy = 0;
        if (!string.IsNullOrWhiteSpace(parentElementId) && WindowsUiaInspector.TryResolveCachedElement(parentElementId, out UiaElementInfo? parent) && parent is not null)
        {
            handle = parent.WindowHandle != 0 ? parent.WindowHandle : handle;
            ox = parent.X + (parent.Width / 2);
            oy = parent.Y + (parent.Height / 2);
        }
        return WindowsUiaInspector.InspectWindow(handle, controlTypeFilter, query, maxDepth, limit, offset, ox, oy);
    }

    /// <inheritdoc/>
    public bool TryResolveElement(string elementId, out UiaElementInfo? element) =>
        WindowsUiaInspector.TryResolveCachedElement(elementId, out element);

    /// <inheritdoc/>
    public bool TryFocusWindow(nint handle)
    {
        if (!OperatingSystem.IsWindows() || handle == 0)
            return false;
        if (GetFocus() == handle)
            return true;
        return SetFocus(handle) != 0 || GetFocus() == handle;
    }

    /// <inheritdoc/>
    public IReadOnlyList<LiveBrowserTab> EnumerateBrowserTabs(nint windowHandle, string windowTitle, string appName, int maxTabs = 24) =>
        WindowsUiaInspector.EnumerateBrowserTabs(windowHandle, windowTitle, appName, maxTabs);



    /// <inheritdoc/>



    public byte[]? CaptureWindowThumbnail(nint handle, int maxWidth = 240, int maxHeight = 135)
    {
        if (handle == 0)
            return null;
        if (IsIconic(handle))
            return WindowsCapture.CaptureDwmThumbnails([handle], maxWidth, maxHeight).GetValueOrDefault(handle);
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

            // Check that PrintWindow rendered real content in the client area (not just a black GPU surface under a title bar).
            int pixelBytes = dstW * dstH * 4;
            byte* p = (byte*)bits;
            int rowStart = Math.Max(0, (int)(dstH * 0.24));
            int rowEnd = Math.Min(dstH, Math.Max(rowStart + 1, (int)(dstH * 0.88)));
            int colStart = Math.Max(0, (int)(dstW * 0.14));
            int colEnd = Math.Min(dstW, Math.Max(colStart + 1, (int)(dstW * 0.86)));
            bool anyContent = false;
            int rowStep = Math.Max(1, (rowEnd - rowStart) / 16);
            int colStep = Math.Max(1, (colEnd - colStart) / 16);
            for (int row = rowStart; row < rowEnd && !anyContent; row += rowStep)
            {
                for (int col = colStart; col < colEnd; col += colStep)
                {
                    int idx = ((row * dstW) + col) * 4;
                    if ((p[idx] | p[idx + 1] | p[idx + 2]) != 0)
                    {
                        anyContent = true;
                        break;
                    }
                }
            }

            if (!anyContent)
            {
                // Prefer DWM compositor thumbnail for GPU-accelerated windows (e.g. Chromium/Vivaldi) whose client area prints black.
                if (WindowsCapture.CaptureDwmThumbnails([handle], maxWidth, maxHeight).TryGetValue(handle, out byte[]? dwmBmp))
                    return dwmBmp;

                bool anyFull = false;
                int step = Math.Max(4, pixelBytes / 256) & ~3;
                for (int i = 0; i < pixelBytes; i += step)
                {
                    if ((p[i] | p[i + 1] | p[i + 2]) != 0)
                    {
                        anyFull = true;
                        break;
                    }
                }
                if (!anyFull)
                    return null;
            }

            // Force opaque alpha so WIC/Fuju displays it cleanly even for GDI windows whose alpha byte is 0.
            for (int i = 3; i < pixelBytes; i += 4)
                p[i] = 255;

            return WindowsCapture.EncodeBmp32(bits, dstW, dstH);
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

    /// <inheritdoc/>
    public IReadOnlyList<WindowSnapshot> EnumerateWindows(bool includeThumbnails = true, int maxCount = 12)
    {
        if (!OperatingSystem.IsWindows())
            return [];

        nint foreground = GetForegroundWindow();
        uint foregroundPid = 0;
        if (foreground != 0)
            GetWindowThreadProcessId(foreground, &foregroundPid);
        // Clicking the mascot can already have activated our process. In that case the first
        // eligible external window in desktop Z order is the one the user was working over.
        bool useTopExternal = foregroundPid == (uint)CurrentPid;
        Dictionary<nint, List<(string Name, string Path)>> explorerPaths = includeThumbnails
            ? ResolveExplorerPaths()
            : new Dictionary<nint, List<(string Name, string Path)>>();
        var visible = new List<WindowSnapshot>();
        var minimized = new List<WindowSnapshot>();
        bool hasActive = false;

        EnumWindows((hwnd, _) =>
        {
            if (visible.Count + minimized.Count >= maxCount * 2)
                return false;

            if (!IsWindowVisible(hwnd))
                return true;

            // Skip cloaked UWP/shell windows and tool windows.
            uint cloaked = 0;
            if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, &cloaked, sizeof(uint)) == 0 && cloaked != 0)
                return true;

            nint ex = GetWindowLongPtrW(hwnd, GwlExStyle);
            if ((ex & WsExToolWindow) != 0 || (ex & WsExTransparent) != 0)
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

            bool iconic = IsIconic(hwnd);
            WinRect rect;
            if (iconic)
            {
                var wp = new WindowPlacement { Length = (uint)sizeof(WindowPlacement) };
                if (!GetWindowPlacement(hwnd, &wp))
                    return true;
                rect = wp.NormalPosition;
            }
            else if (!GetWindowRect(hwnd, out rect))
            {
                return true;
            }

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
            bool isActive = !iconic && (hwnd == foreground || (useTopExternal && !hasActive));
            if (isActive)
                hasActive = true;

            string target = ResolveWindowTarget(hwnd, appName, title, includeThumbnails && !iconic, explorerPaths);
            byte[]? thumb = includeThumbnails && !iconic ? CaptureWindowThumbnail(hwnd, 420, 220) : null;
            var snap = new WindowSnapshot(
                Id: "hwnd-" + hwnd.ToString("X"),
                App: appName,
                Title: title,
                Target: target,
                IsActive: isActive,
                Handle: hwnd,
                ThumbnailPng: thumb,
                PixelWidth: winW,
                PixelHeight: winH);

            if (iconic)
                minimized.Add(snap);
            else
                visible.Add(snap);

            return true;
        }, 0);

        visible.AddRange(minimized);
        if (visible.Count > maxCount)
            visible.RemoveRange(maxCount, visible.Count - maxCount);

        if (includeThumbnails)
        {
            var missing = new List<nint>();
            foreach (WindowSnapshot w in visible)
            {
                if (w.ThumbnailPng is null && w.Handle != 0)
                    missing.Add(w.Handle);
            }

            if (missing.Count > 0)
            {
                Dictionary<nint, byte[]> dwmThumbs = WindowsCapture.CaptureDwmThumbnails(missing, 420, 220);
                for (int i = 0; i < visible.Count; i++)
                {
                    if (visible[i].ThumbnailPng is null && dwmThumbs.TryGetValue(visible[i].Handle, out byte[]? png))
                        visible[i] = visible[i] with { ThumbnailPng = png };
                }
            }
        }

        return visible;
    }

    /// <inheritdoc/>
    /// <inheritdoc/>
    public byte[]? CaptureFileThumbnail(string path, int maxWidth = 240, int maxHeight = 160) =>
        WindowsCapture.CaptureFileThumbnail(path, maxWidth, maxHeight);

    /// <inheritdoc/>
    public bool TryOpenTerminal(string workingDirectory)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        string dir = Directory.Exists(workingDirectory) ? workingDirectory : Environment.CurrentDirectory;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "wt.exe",
                Arguments = $"-d \"{dir}\"",
                UseShellExecute = true,
            });
            return true;
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    WorkingDirectory = dir,
                    UseShellExecute = true,
                });
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <inheritdoc/>
    public bool TryOpenUrl(string url)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(url))
            return false;

        string trimmed = url.Trim();
        if (!trimmed.Contains("://", StringComparison.Ordinal))
            trimmed = "https://" + trimmed;
        try
        {
            Process.Start(new ProcessStartInfo(trimmed) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <inheritdoc/>
    public bool TryRevealPath(string path)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                return true;
            }

            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
                return true;
            }
        }
        catch
        {
            // Ignore OS shell errors.
        }

        return false;
    }

    private static string ResolveWindowTarget(
        nint hwnd,
        string appName,
        string title,
        bool canInspectUia,
        Dictionary<nint, List<(string Name, string Path)>> explorerPaths)
    {
        if (string.Equals(appName, "Explorer", StringComparison.OrdinalIgnoreCase))
        {
            if (explorerPaths.TryGetValue(hwnd, out List<(string Name, string Path)>? tabs) && tabs.Count > 0)
            {
                foreach ((string tabName, string tabPath) in tabs)
                {
                    if (!string.IsNullOrWhiteSpace(tabName) && title.StartsWith(tabName, StringComparison.OrdinalIgnoreCase))
                        return tabPath;
                }

                return tabs[0].Path;
            }

            if (canInspectUia && WindowsUiaInspector.TryReadAddressBar(hwnd, isBrowser: false) is { Length: > 0 } explorerAddr)
                return explorerAddr;
        }
        else if (canInspectUia && IsBrowserProcess(appName))
        {
            if (WindowsUiaInspector.TryReadAddressBar(hwnd, isBrowser: true) is { Length: > 0 } url)
                return url;
        }

        return appName;
    }

    private static bool IsBrowserProcess(string appName) =>
        appName.Equals("Msedge", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Chrome", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Firefox", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Brave", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Opera", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Vivaldi", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Arc", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<nint, List<(string Name, string Path)>> ResolveExplorerPaths()
    {
        var result = new Dictionary<nint, List<(string Name, string Path)>>();
        if (!OperatingSystem.IsWindows())
            return result;

        try
        {
            _ = CoInitializeEx(0, 0);
            var clsid = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"); // CLSID_ShellWindows
            var iid = new Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85");   // IID_IShellWindows
            if (CoCreateInstance(&clsid, 0, 4 /* CLSCTX_LOCAL_SERVER */, &iid, out nint sw) != 0 || sw == 0)
                return result;

            try
            {
                void** v = *(void***)sw;
                var getCount = (delegate* unmanaged[Stdcall]<nint, int*, int>)v[7];
                int count = 0;
                if (getCount(sw, &count) != 0 || count <= 0)
                    return result;

                var itemFn = (delegate* unmanaged[Stdcall]<nint, VariantInt, nint*, int>)v[8];
                var iidWb = new Guid("0002DF05-0000-0000-C000-000000000046"); // IID_IWebBrowserApp
                int cap = Math.Min(count, 48);
                for (int i = 0; i < cap; i++)
                {
                    var idx = new VariantInt { Vt = 3, IntVal = i };
                    nint disp = 0;
                    if (itemFn(sw, idx, &disp) != 0 || disp == 0)
                        continue;
                    try
                    {
                        nint wb = 0;
                        Guid g = iidWb;
                        void** dv = *(void***)disp;
                        var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)dv[0];
                        if (qi(disp, &g, &wb) == 0 && wb != 0)
                        {
                            try
                            {
                                void** wv = *(void***)wb;
                                nint hwnd = 0;
                                var getHwnd = (delegate* unmanaged[Stdcall]<nint, nint*, int>)wv[37];
                                if (getHwnd(wb, &hwnd) == 0 && hwnd != 0)
                                {
                                    string locUrl = ReadComBstr(wb, wv[30]);
                                    if (!string.IsNullOrWhiteSpace(locUrl)
                                        && Uri.TryCreate(locUrl, UriKind.Absolute, out Uri? uri)
                                        && uri.IsFile)
                                    {
                                        string localPath = uri.LocalPath;
                                        if (Directory.Exists(localPath))
                                        {
                                            string locName = ReadComBstr(wb, wv[29]);
                                            if (!result.TryGetValue(hwnd, out var list))
                                            {
                                                list = [];
                                                result[hwnd] = list;
                                            }
                                            list.Add((locName, localPath));
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                ReleaseCom(wb);
                            }
                        }
                    }
                    finally
                    {
                        ReleaseCom(disp);
                    }
                }
            }
            finally
            {
                ReleaseCom(sw);
            }
        }
        catch
        {
            // Fallback gracefully when ShellWindows COM server is unavailable.
        }

        return result;
    }

    private static string ReadComBstr(nint obj, void* slotPtr)
    {
        var getter = (delegate* unmanaged[Stdcall]<nint, nint*, int>)slotPtr;
        nint bstr = 0;
        if (getter(obj, &bstr) != 0 || bstr == 0)
            return string.Empty;
        try
        {
            return Marshal.PtrToStringBSTR(bstr) ?? string.Empty;
        }
        finally
        {
            SysFreeString(bstr);
        }
    }

    private static void ReleaseCom(nint unk)
    {
        if (unk == 0)
            return;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)(*(void***)unk)[2];
        _ = release(unk);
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
            if (!NativeLibrary.TryLoad("user32.dll", out nint user32)
                || !NativeLibrary.TryGetExport(user32, "SetWindowCompositionAttribute", out nint fn))
                return false;
            var call = (delegate* unmanaged[Stdcall]<nint, WindowCompositionAttributeData*, int>)fn;
            return call(handle, &data) != 0;
        }
        catch
        {
            return false;
        }
    }

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtrW(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint cmd);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint hwnd, nint hrgn, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern nint CreateEllipticRgn(int x1, int y1, int x2, int y2);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out WinMsg lpMsg, nint hwnd, uint wMsgFilterMin, uint wMsgFilterMax);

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
    private static extern bool GetWindowPlacement(nint hwnd, WindowPlacement* lpwndpl);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetFocus();

    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint hwnd);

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

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(nint reserved, uint coInit);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(Guid* rclsid, nint outer, uint clsCtx, Guid* riid, out nint ppv);

    [DllImport("oleaut32.dll")]
    private static extern void SysFreeString(nint bstr);

    [StructLayout(LayoutKind.Sequential)]
    private struct VariantInt
    {
        public ushort Vt, W1, W2, W3;
        public int IntVal;
        public int Pad;
        public nint Pad2;
    }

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
    private struct WinMsg
    {
        public nint Hwnd;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public WinPoint Pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public uint Length;
        public uint Flags;
        public uint ShowCmd;
        public WinPoint MinPosition;
        public WinPoint MaxPosition;
        public WinRect NormalPosition;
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
