using System.Runtime.InteropServices;

namespace Kitchen.Platform;

/// <summary>Native AOT-safe Win32 clipboard reader (files with Shell thumbnails, PNG/DIB images, links, text).</summary>
internal static unsafe class WindowsClipboard
{
    private const uint CfUnicodeText = 13;
    private const uint CfDib = 8;
    private const uint CfHdrop = 15;

    public static uint GetSequenceNumber() => OperatingSystem.IsWindows() ? GetClipboardSequenceNumberNative() : 0;

    public static ClipboardPayload? Read()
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
                            if (imgBytes is null && files.Count == 1)
                                imgBytes = WindowsCapture.CaptureFileThumbnail(files[0], 240, 160);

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

            // 2a. PNG clipboard format (Snipping Tool / browsers)
            uint cfPng = RegisterClipboardFormatW("PNG");
            if (cfPng != 0 && IsClipboardFormatAvailable(cfPng))
            {
                nint hPng = GetClipboardData(cfPng);
                if (hPng != 0)
                {
                    nuint pngSize = GlobalSize(hPng);
                    void* pngPtr = GlobalLock(hPng);
                    if (pngPtr is not null && pngSize > 8 && pngSize <= 32 * 1024 * 1024)
                    {
                        try
                        {
                            byte[] png = new byte[(int)pngSize];
                            Marshal.Copy((nint)pngPtr, png, 0, png.Length);
                            return new ClipboardPayload("image", "clipboard.png", string.Empty, png);
                        }
                        finally
                        {
                            GlobalUnlock(hPng);
                        }
                    }
                }
            }

            // 2b. Image (CF_DIB -> BMP bytes for WIC)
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

    [DllImport("user32.dll")]
    private static extern bool OpenClipboard(nint owner);

    [DllImport("user32.dll")]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", EntryPoint = "GetClipboardSequenceNumber")]
    private static extern uint GetClipboardSequenceNumberNative();

    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormatW(string lpszFormat);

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

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size; public int Width; public int Height;
        public ushort Planes; public ushort BitCount; public uint Compression;
        public uint SizeImage; public int XPelsPerMeter; public int YPelsPerMeter;
        public uint ClrUsed; public uint ClrImportant;
    }
}
