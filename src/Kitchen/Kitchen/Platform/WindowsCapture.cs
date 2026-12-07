using System.Runtime.InteropServices;

namespace Kitchen.Platform;

/// <summary>
/// Native AOT-safe Win32 capture helpers for DWM compositor thumbnails (covering minimized &amp; GPU-accelerated
/// background windows) and Windows Shell file thumbnails (<c>IShellItemImageFactory</c>).
/// </summary>
internal static unsafe class WindowsCapture
{
    private const uint WsPopup = 0x80000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExNoActivate = 0x08000000;
    private const uint LwaAlpha = 0x00000002;
    private const uint PwRenderFullContent = 2;
    private const uint BiRgb = 0;
    private const uint DibRgbColors = 0;
    private const uint DwmTnpRectDestination = 0x00000001;
    private const uint DwmTnpOpacity = 0x00000004;
    private const uint DwmTnpVisible = 0x00000008;
    private const uint DwmTnpSourceClientAreaOnly = 0x00000010;
    private const uint DwmwaTransitionsForcedisabled = 3;
    private const int SiigbfBiggerSizeOk = 0x00000001;
    private const int SiigbfThumbnailOnly = 0x00000008;

    private static readonly Guid IidShellItemImageFactory = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

    /// <summary>
    /// Captures live DWM compositor thumbnails for a batch of windows (including minimized/background and
    /// hardware-accelerated windows) using a single offscreen, click-through, invisible layered host window.
    /// </summary>
    public static Dictionary<nint, byte[]> CaptureDwmThumbnails(IReadOnlyList<nint> handles, int maxWidth = 360, int maxHeight = 200)
    {
        var results = new Dictionary<nint, byte[]>();
        if (!OperatingSystem.IsWindows() || handles.Count == 0)
            return results;

        int count = Math.Min(handles.Count, 12);
        const int cols = 4;
        int rows = (count + cols - 1) / cols;
        int hostW = cols * maxWidth;
        int hostH = rows * maxHeight;

        nint host = CreateWindowExW(
            WsExNoActivate | WsExLayered | WsExToolWindow | WsExTransparent,
            "STATIC",
            string.Empty,
            WsPopup | WsVisible,
            -32000, -32000, hostW, hostH,
            0, 0, 0, 0);

        if (host == 0)
            return results;

        var slots = new List<(nint Handle, nint Thumb, int X, int Y, int W, int H)>(count);
        nint screenDc = 0;
        nint memDc = 0;
        nint bmp = 0;
        nint oldBmp = 0;

        try
        {
            int disabled = 1;
            _ = DwmSetWindowAttribute(host, DwmwaTransitionsForcedisabled, &disabled, sizeof(int));
            _ = SetLayeredWindowAttributes(host, 0, 1, LwaAlpha);

            for (int i = 0; i < count; i++)
            {
                nint src = handles[i];
                if (DwmRegisterThumbnail(host, src, out nint thumb) != 0 || thumb == 0)
                    continue;

                if (DwmQueryThumbnailSourceSize(thumb, out WinSize sz) != 0 || sz.Cx < 16 || sz.Cy < 16)
                {
                    _ = DwmUnregisterThumbnail(thumb);
                    continue;
                }

                float scale = Math.Min((float)maxWidth / sz.Cx, (float)maxHeight / sz.Cy);
                int dstW = Math.Max(16, (int)Math.Round(sz.Cx * scale));
                int dstH = Math.Max(12, (int)Math.Round(sz.Cy * scale));
                int x = (i % cols) * maxWidth;
                int y = (i / cols) * maxHeight;

                var props = new DwmThumbnailProperties
                {
                    Flags = DwmTnpRectDestination | DwmTnpOpacity | DwmTnpVisible | DwmTnpSourceClientAreaOnly,
                    Destination = new WinRect { Left = x, Top = y, Right = x + dstW, Bottom = y + dstH },
                    Opacity = 255,
                    Visible = 1,
                    SourceClientAreaOnly = 0,
                };

                if (DwmUpdateThumbnailProperties(thumb, &props) == 0)
                    slots.Add((src, thumb, x, y, dstW, dstH));
                else
                    _ = DwmUnregisterThumbnail(thumb);
            }

            if (slots.Count == 0)
                return results;

            _ = DwmFlush();
            _ = DwmFlush();

            screenDc = GetDC(0);
            if (screenDc == 0)
                return results;

            memDc = CreateCompatibleDC(screenDc);
            bmp = CreateCompatibleBitmap(screenDc, hostW, hostH);
            if (memDc == 0 || bmp == 0)
                return results;

            oldBmp = SelectObject(memDc, bmp);
            if (!PrintWindow(host, memDc, PwRenderFullContent))
                return results;

            byte[] hostPixels = new byte[hostW * hostH * 4];
            var bmi = new BitmapInfoHeader
            {
                Size = (uint)sizeof(BitmapInfoHeader),
                Width = hostW,
                Height = -hostH,
                Planes = 1,
                BitCount = 32,
                Compression = BiRgb,
            };

            fixed (byte* pxPtr = hostPixels)
            {
                if (GetDIBits(memDc, bmp, 0, (uint)hostH, pxPtr, &bmi, DibRgbColors) == 0)
                    return results;
            }

            foreach (var slot in slots)
            {
                byte[]? cellBmp = ExtractCellBmp(hostPixels, hostW, slot.X, slot.Y, slot.W, slot.H);
                if (cellBmp is not null)
                    results[slot.Handle] = cellBmp;
            }

            return results;
        }
        catch
        {
            return results;
        }
        finally
        {
            foreach (var slot in slots)
                _ = DwmUnregisterThumbnail(slot.Thumb);
            if (oldBmp != 0) SelectObject(memDc, oldBmp);
            if (bmp != 0) DeleteObject(bmp);
            if (memDc != 0) DeleteDC(memDc);
            if (screenDc != 0) ReleaseDC(0, screenDc);
            DestroyWindow(host);
        }
    }

    /// <summary>
    /// Extracts a real content thumbnail (image, video frame, PDF, PSD, document preview) via Windows Shell's
    /// <c>IShellItemImageFactory</c>. Returns null if the file has no content thumbnail so the caller can fall back.
    /// </summary>
    public static byte[]? CaptureFileThumbnail(string path, int maxWidth = 240, int maxHeight = 160)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path)))
            return null;

        Guid iid = IidShellItemImageFactory;
        if (SHCreateItemFromParsingName(path, 0, &iid, out nint factory) != 0 || factory == 0)
            return null;

        nint hbmp = 0;
        nint screenDc = 0;
        nint memDc = 0;

        try
        {
            void** vtbl = *(void***)factory;
            var getImage = (delegate* unmanaged[Stdcall]<nint, WinSize, int, nint*, int>)vtbl[3];
            int hr = getImage(factory, new WinSize { Cx = maxWidth, Cy = maxHeight }, SiigbfThumbnailOnly | SiigbfBiggerSizeOk, &hbmp);
            if (hr != 0 || hbmp == 0)
                return null;

            WinBitmap bm = default;
            if (GetObjectW(hbmp, sizeof(WinBitmap), &bm) == 0 || bm.Width <= 0 || bm.Height <= 0)
                return null;

            int w = bm.Width;
            int h = bm.Height;
            screenDc = GetDC(0);
            if (screenDc == 0)
                return null;
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == 0)
                return null;

            byte[] pixels = new byte[w * h * 4];
            var bmi = new BitmapInfoHeader
            {
                Size = (uint)sizeof(BitmapInfoHeader),
                Width = w,
                Height = -h,
                Planes = 1,
                BitCount = 32,
                Compression = BiRgb,
            };

            fixed (byte* pxPtr = pixels)
            {
                if (GetDIBits(memDc, hbmp, 0, (uint)h, pxPtr, &bmi, DibRgbColors) == 0)
                    return null;
            }

            bool anyAlpha = false;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0)
                {
                    anyAlpha = true;
                    break;
                }
            }

            if (!anyAlpha)
            {
                for (int i = 3; i < pixels.Length; i += 4)
                    pixels[i] = 255;
            }

            fixed (byte* pxPtr = pixels)
            {
                return EncodeBmp32(pxPtr, w, h);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (memDc != 0) DeleteDC(memDc);
            if (screenDc != 0) ReleaseDC(0, screenDc);
            if (hbmp != 0) DeleteObject(hbmp);
            void** vtbl = *(void***)factory;
            var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
            _ = release(factory);
        }
    }

    public static byte[] EncodeBmp32(void* topDownBgra, int width, int height)
    {
        int pixelBytes = width * height * 4;
        const int HeaderSize = 14 + 40;
        byte[] result = new byte[HeaderSize + pixelBytes];

        result[0] = (byte)'B';
        result[1] = (byte)'M';
        WriteInt32(result, 2, result.Length);
        WriteInt32(result, 10, HeaderSize);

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

    private static byte[]? ExtractCellBmp(byte[] hostPixels, int hostStridePixels, int x, int y, int w, int h)
    {
        byte[] cell = new byte[w * h * 4];
        bool anyNonZero = false;
        int rowBytes = w * 4;

        for (int row = 0; row < h; row++)
        {
            int srcOffset = ((y + row) * hostStridePixels + x) * 4;
            int dstOffset = row * rowBytes;
            Buffer.BlockCopy(hostPixels, srcOffset, cell, dstOffset, rowBytes);
            for (int i = dstOffset; i < dstOffset + rowBytes; i += 4)
            {
                if ((cell[i] | cell[i + 1] | cell[i + 2]) != 0)
                    anyNonZero = true;
                cell[i + 3] = 255;
            }
        }

        if (!anyNonZero)
            return null;

        fixed (byte* ptr = cell)
        {
            return EncodeBmp32(ptr, w, h);
        }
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(nint hwnd, nint hdc, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint hdc);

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
    private static extern int GetDIBits(nint hdc, nint hbmp, uint start, uint lines, void* bits, BitmapInfoHeader* bmi, uint usage);

    [DllImport("gdi32.dll")]
    private static extern int GetObjectW(nint h, int size, void* pv);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, uint attr, void* value, uint size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmRegisterThumbnail(nint dest, nint src, out nint thumb);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUnregisterThumbnail(nint thumb);

    [DllImport("dwmapi.dll")]
    private static extern int DwmQueryThumbnailSourceSize(nint thumb, out WinSize size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUpdateThumbnailProperties(nint thumb, DwmThumbnailProperties* props);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    /// <summary>Collects real Windows screenshots and Recent local files with OS thumbnails.</summary>
    public static IReadOnlyList<RecentSnapshotSeed> CollectRecentSnapshots(int maxCount = 8)
    {
        if (!OperatingSystem.IsWindows() || maxCount <= 0)
            return [];

        var collected = new List<RecentSnapshotSeed>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        string screenshotsDir = string.IsNullOrEmpty(pictures) ? string.Empty : Path.Combine(pictures, "Screenshots");
        if (!string.IsNullOrEmpty(screenshotsDir) && Directory.Exists(screenshotsDir))
        {
            try
            {
                foreach (FileInfo fi in new DirectoryInfo(screenshotsDir).EnumerateFiles()
                    .Where(f => IsImageExtension(f.Extension))
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Take(Math.Min(4, maxCount)))
                {
                    if (!seenPaths.Add(fi.FullName))
                        continue;
                    byte[]? thumb = CaptureFileThumbnail(fi.FullName, 240, 160);
                    collected.Add(new RecentSnapshotSeed("image", fi.Name, fi.FullName, fi.LastWriteTime, thumb));
                }
            }
            catch
            {
                // Ignore unreadable folder entries.
            }
        }

        string recentDir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        if (!string.IsNullOrEmpty(recentDir) && Directory.Exists(recentDir))
        {
            try
            {
                foreach (FileInfo lnk in new DirectoryInfo(recentDir).EnumerateFiles("*.lnk")
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Take(24))
                {
                    if (collected.Count >= maxCount * 2)
                        break;
                    string? target = ResolveShortcutTarget(lnk.FullName);
                    if (string.IsNullOrWhiteSpace(target) || !seenPaths.Add(target))
                        continue;
                    if (!File.Exists(target) && !Directory.Exists(target))
                        continue;

                    string title = Path.GetFileName(target);
                    if (string.IsNullOrEmpty(title))
                        title = target;
                    bool isImg = File.Exists(target) && IsImageExtension(Path.GetExtension(target));
                    byte[]? thumb = CaptureFileThumbnail(target, 240, 160);
                    collected.Add(new RecentSnapshotSeed(isImg ? "image" : "file", title, target, lnk.LastWriteTime, thumb));
                }
            }
            catch
            {
                // Ignore recent shortcut enumeration failures.
            }
        }

        return collected.OrderByDescending(x => x.At).Take(maxCount).ToList();
    }

    private static bool IsImageExtension(string ext) =>
        ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase);

    private static string? ResolveShortcutTarget(string lnkPath)
    {
        _ = CoInitializeEx(0, 2);
        Guid clsid = new("00021401-0000-0000-C000-000000000046");
        Guid iidLink = new("000214F9-0000-0000-C000-000000000046");
        Guid iidFile = new("0000010b-0000-0000-C000-000000000046");
        if (CoCreateInstance(&clsid, 0, 1, &iidLink, out nint link) != 0 || link == 0)
            return null;

        nint pf = 0;
        try
        {
            void** vLink = *(void***)link;
            var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)vLink[0];
            if (qi(link, &iidFile, &pf) != 0 || pf == 0)
                return null;

            void** vFile = *(void***)pf;
            var load = (delegate* unmanaged[Stdcall]<nint, char*, uint, int>)vFile[5];
            fixed (char* pPath = lnkPath)
            {
                if (load(pf, pPath, 0) != 0)
                    return null;
            }

            char* buf = stackalloc char[520];
            var getPath = (delegate* unmanaged[Stdcall]<nint, char*, int, nint, uint, int>)vLink[3];
            return getPath(link, buf, 520, 0, 0) == 0 ? new string(buf) : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (pf != 0)
            {
                var relF = (delegate* unmanaged[Stdcall]<nint, uint>)((*(void***)pf)[2]);
                _ = relF(pf);
            }
            var relL = (delegate* unmanaged[Stdcall]<nint, uint>)((*(void***)link)[2]);
            _ = relL(link);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(nint reserved, uint coInit);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(Guid* rclsid, nint outer, uint clsCtx, Guid* riid, out nint ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint pbc, Guid* riid, out nint ppv);

    [StructLayout(LayoutKind.Sequential)]
    private struct WinSize
    {
        public int Cx;
        public int Cy;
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
    private struct DwmThumbnailProperties
    {
        public uint Flags;
        public WinRect Destination;
        public WinRect Source;
        public byte Opacity;
        public int Visible;
        public int SourceClientAreaOnly;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinBitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public nint Bits;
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
