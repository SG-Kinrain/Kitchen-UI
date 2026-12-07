using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kitchen.Core;
using Microsoft.Win32;

namespace Kitchen.Platform;

/// <summary>
/// Portable, Native AOT-safe COM host for Microsoft Edge WebView2 Runtime (<c>EmbeddedBrowserWebView.dll</c>).
/// Requires zero external NuGet packages and degrades gracefully when WebView2 Runtime is absent on a machine.
/// Uses true atomic COM reference counting and strict <c>QueryInterface</c> IID matching so async WebView2
/// teardowns never dereference freed handler memory.
/// </summary>
internal sealed class WebView2EnvironmentHost : IDisposable
{
    private static readonly Guid IidIUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IidIAgileObject = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
    private static readonly Guid IidEnvCompleted = new("4e8a3389-c9d8-4bd2-b6b5-124fee6cc14d");

    private nint _module;
    private nint _env;
    private TaskCompletionSource<nint>? _envTcs;
    private readonly List<nint> _allocatedHandlers = [];

    public static bool IsAvailableOnSystem() => OperatingSystem.IsWindows() && FindEmbeddedBrowserDll() is not null;

    public bool IsReady => _env != 0;

    public Task<nint> EnsureEnvironmentAsync()
    {
        if (_env != 0)
            return Task.FromResult(_env);
        if (_envTcs is { } pending)
            return pending.Task;

        var tcs = new TaskCompletionSource<nint>();
        _envTcs = tcs;

        if (!OperatingSystem.IsWindows())
        {
            tcs.TrySetResult(0);
            return tcs.Task;
        }

        string? dllPath = FindEmbeddedBrowserDll();
        if (dllPath is null || !NativeLibrary.TryLoad(dllPath, out nint mod))
        {
            KitchenLog.Warn("WebView2", $"EmbeddedBrowserWebView.dll unavailable (path={dllPath ?? "<null>"})");
            tcs.TrySetResult(0);
            return tcs.Task;
        }

        _module = mod;
        if (!NativeLibrary.TryGetExport(mod, "CreateWebViewEnvironmentWithOptionsInternal", out nint fn))
        {
            KitchenLog.Warn("WebView2", "Missing export CreateWebViewEnvironmentWithOptionsInternal");
            tcs.TrySetResult(0);
            return tcs.Task;
        }

        if (!StartCreateEnvironment(fn))
            tcs.TrySetResult(0);

        return tcs.Task;
    }

    private unsafe bool StartCreateEnvironment(nint fn)
    {
        try
        {
            _ = CoInitializeEx(0, 2); // COINIT_APARTMENTTHREADED
            string userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Kitchen",
                "WebView2Data");
            Directory.CreateDirectory(userDataDir);

            nint handler = AllocateComHandler(
                (nint)(delegate* unmanaged[Stdcall]<nint, int, nint, int>)&OnEnvironmentCreated,
                IidEnvCompleted,
                this,
                _allocatedHandlers);

            var create = (delegate* unmanaged[Stdcall]<byte, int, char*, nint, nint, int>)fn;
            int hr;
            fixed (char* pUdf = userDataDir)
                hr = create(1, 0, pUdf, 0, handler);

            if (hr != 0)
                KitchenLog.Warn("WebView2", $"CreateWebViewEnvironmentWithOptionsInternal returned hr=0x{hr:X8}");

            return hr == 0;
        }
        catch (Exception ex)
        {
            KitchenLog.Error("WebView2", "StartCreateEnvironment failed", ex);
            return false;
        }
    }

    public async Task<WebView2TabController?> CreateTabAsync(
        nint parentHwnd,
        string initialUrl,
        Action<WebView2TabController> onStateChanged,
        Action<string> onNewWindowRequested)
    {
        if (!OperatingSystem.IsWindows() || parentHwnd == 0)
            return null;

        nint env = await EnsureEnvironmentAsync();
        if (env == 0)
            return null;

        var tab = new WebView2TabController(env, parentHwnd, initialUrl, onStateChanged, onNewWindowRequested);
        if (!await tab.InitializeAsync())
        {
            KitchenLog.Warn("WebView2", $"CreateTabAsync failed to initialize controller for url={initialUrl}");
            tab.Dispose();
            return null;
        }

        return tab;
    }

    private static string? FindEmbeddedBrowserDll()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        const string ClientSubKey = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using RegistryKey? key = baseKey.OpenSubKey(ClientSubKey);
                    string? pv = key?.GetValue("pv") as string;
                    string? loc = key?.GetValue("location") as string;
                    if (!string.IsNullOrWhiteSpace(pv) && !string.IsNullOrWhiteSpace(loc))
                    {
                        string candidate = Path.Combine(loc, pv, "EBWebView", "x64", "EmbeddedBrowserWebView.dll");
                        if (File.Exists(candidate))
                            return candidate;
                    }
                }
                catch
                {
                    // Try next registry location.
                }
            }
        }

        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrWhiteSpace(pf86))
        {
            string appDir = Path.Combine(pf86, "Microsoft", "EdgeWebView", "Application");
            if (Directory.Exists(appDir))
            {
                try
                {
                    foreach (string verDir in Directory.EnumerateDirectories(appDir).OrderByDescending(x => x))
                    {
                        string candidate = Path.Combine(verDir, "EBWebView", "x64", "EmbeddedBrowserWebView.dll");
                        if (File.Exists(candidate))
                            return candidate;
                    }
                }
                catch
                {
                    // Ignore inaccessible dirs.
                }
            }
        }

        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComHandlerBlock
    {
        public nint Vtbl;
        public nint GcHandle;
        public nint VtblAlloc;
        public int RefCount;
        public Guid ExpectedIid;
    }

    internal static unsafe nint AllocateComHandler(nint fnPtr, Guid expectedIid, object state, List<nint>? tracker = null)
    {
        nint* vtbl = (nint*)NativeMemory.Alloc(4, (nuint)sizeof(nint));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&ComQueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ComAddRef;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&ComRelease;
        vtbl[3] = fnPtr;

        GCHandle handle = GCHandle.Alloc(state);
        ComHandlerBlock* block = (ComHandlerBlock*)NativeMemory.Alloc((nuint)sizeof(ComHandlerBlock));
        block->Vtbl = (nint)vtbl;
        block->GcHandle = GCHandle.ToIntPtr(handle);
        block->VtblAlloc = (nint)vtbl;
        block->RefCount = 1;
        block->ExpectedIid = expectedIid;

        tracker?.Add((nint)block);
        return (nint)block;
    }

    internal static unsafe void ReleaseTrackedHandlers(List<nint> handlers)
    {
        foreach (nint p in handlers)
        {
            if (p != 0)
                _ = ReleaseBlock(p);
        }
        handlers.Clear();
    }

    internal static unsafe object? UnwrapState(nint self)
    {
        if (self == 0)
            return null;
        ComHandlerBlock* block = (ComHandlerBlock*)self;
        if (block->GcHandle == 0)
            return null;
        GCHandle h = GCHandle.FromIntPtr(block->GcHandle);
        return h.IsAllocated ? h.Target : null;
    }

    internal static unsafe void ComAddRefObj(nint comObj)
    {
        if (comObj != 0)
            _ = ((delegate* unmanaged[Stdcall]<nint, uint>)(*(void***)comObj)[1])(comObj);
    }

    internal static unsafe void ComReleaseObj(nint comObj)
    {
        if (comObj != 0)
            _ = ((delegate* unmanaged[Stdcall]<nint, uint>)(*(void***)comObj)[2])(comObj);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe int ComQueryInterface(nint self, Guid* riid, nint* ppv)
    {
        if (ppv == null)
            return unchecked((int)0x80004003); // E_POINTER
        if (self == 0 || riid == null)
        {
            *ppv = 0;
            return unchecked((int)0x80004002); // E_NOINTERFACE
        }

        ComHandlerBlock* block = (ComHandlerBlock*)self;
        Guid requested = *riid;
        if (requested == IidIUnknown || requested == IidIAgileObject || requested == block->ExpectedIid)
        {
            *ppv = self;
            _ = AddRefBlock(self);
            return 0; // S_OK
        }

        *ppv = 0;
        return unchecked((int)0x80004002); // E_NOINTERFACE
    }

    private static unsafe uint AddRefBlock(nint self)
    {
        if (self == 0)
            return 0;
        ComHandlerBlock* block = (ComHandlerBlock*)self;
        return (uint)Interlocked.Increment(ref block->RefCount);
    }

    private static unsafe uint ReleaseBlock(nint self)
    {
        if (self == 0)
            return 0;
        ComHandlerBlock* block = (ComHandlerBlock*)self;
        int next = Interlocked.Decrement(ref block->RefCount);
        if (next == 0)
        {
            if (block->GcHandle != 0)
            {
                try { GCHandle.FromIntPtr(block->GcHandle).Free(); } catch { }
                block->GcHandle = 0;
            }
            if (block->VtblAlloc != 0)
            {
                NativeMemory.Free((void*)block->VtblAlloc);
                block->VtblAlloc = 0;
            }
            NativeMemory.Free(block);
        }
        return (uint)Math.Max(0, next);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ComAddRef(nint self) => AddRefBlock(self);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint ComRelease(nint self) => ReleaseBlock(self);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnEnvironmentCreated(nint self, int hr, nint env)
    {
        if (UnwrapState(self) is WebView2EnvironmentHost host)
        {
            if (hr == 0 && env != 0)
            {
                ComAddRefObj(env);
                host._env = env;
                KitchenLog.Info("WebView2", "Environment created");
            }
            else
            {
                KitchenLog.Warn("WebView2", $"OnEnvironmentCreated failed hr=0x{hr:X8}");
            }
            host._envTcs?.TrySetResult(host._env);
        }
        return 0;
    }

    internal static unsafe bool SelfTestComRefCount()
    {
        var tracker = new List<nint>();
        var iidHandler = new Guid("4e8a3389-c9d8-4bd2-b6b5-124fee6cc14d");
        nint handler = AllocateComHandler(0, iidHandler, new object(), tracker);
        if (handler == 0)
            return false;

        void** vtbl = *(void***)handler;
        var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)vtbl[0];
        var addRef = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[1];
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];

        // QueryInterface for IMarshal must return E_NOINTERFACE (0x80004002).
        Guid iidMarshal = new("00000003-0000-0000-C000-000000000046");
        nint ppv = 123;
        int hrMarshal = qi(handler, &iidMarshal, &ppv);
        if (hrMarshal != unchecked((int)0x80004002) || ppv != 0)
            return false;

        // QueryInterface for handler IID must succeed and bump refcount from 1 -> 2.
        Guid iid = iidHandler;
        nint ppvOk = 0;
        if (qi(handler, &iid, &ppvOk) != 0 || ppvOk != handler)
            return false;

        if (addRef(handler) != 3)
            return false;

        // Dropping C#'s tracked ref must keep block alive (refcount 3 -> 2), NOT free early!
        ReleaseTrackedHandlers(tracker);
        if (((ComHandlerBlock*)handler)->RefCount != 2 || ((ComHandlerBlock*)handler)->GcHandle == 0)
            return false;

        if (release(handler) != 1)
            return false;
        if (release(handler) != 0)
            return false;

        return true;
    }

    public void Dispose()
    {
        if (_env != 0)
        {
            ComReleaseObj(_env);
            _env = 0;
        }
        ReleaseTrackedHandlers(_allocatedHandlers);
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(nint reserved, uint coInit);
}

internal sealed class WebView2TabController : IDisposable
{
    private static readonly Guid IidCtrlCompleted = new("6c4819f3-c9b7-4260-8127-c9f5bde7f68c");
    private static readonly Guid IidNavStarting = new("9adbe429-f36d-432b-9ddc-f8881fbd76e3");
    private static readonly Guid IidSourceChanged = new("3c067f9f-5388-4772-8b48-79f7ef1ab37c");
    private static readonly Guid IidNavCompleted = new("d33a35bf-1c49-4f98-93ab-006e0533fe1c");
    private static readonly Guid IidNewWindow = new("d4c185fe-c81c-4989-97af-2d3fa7ab5651");
    private static readonly Guid IidTitleChanged = new("f5f2b923-953e-4042-9f95-f3a118e1afd4");
    private static readonly Guid IidCaptureCompleted = new("697e05e9-3d8f-45fa-96f4-8ffe1ededaf5");

    private readonly nint _env;
    private readonly nint _parentHwnd;
    private readonly string _initialUrl;
    private readonly Action<WebView2TabController> _onChanged;
    private readonly Action<string> _onNewWindow;
    private readonly List<nint> _handlers = [];
    private TaskCompletionSource<bool>? _initTcs;
    private nint _controller;
    private nint _webview;
    private bool _disposed;
    private bool _lastVisible;
    private WinRect _lastBounds;

    private long _srcToken;
    private long _navStartToken;
    private long _navDoneToken;
    private long _titleToken;
    private long _newWinToken;

    public string CurrentUrl { get; private set; }
    public string DocumentTitle { get; private set; } = string.Empty;
    public bool CanGoBack { get; private set; }
    public bool CanGoForward { get; private set; }
    public bool IsLoading { get; private set; } = true;
    public bool IsVisible => _lastVisible;
    public bool IsReady => _webview != 0 && !_disposed;

    public WebView2TabController(
        nint env,
        nint parentHwnd,
        string initialUrl,
        Action<WebView2TabController> onChanged,
        Action<string> onNewWindow)
    {
        _env = env;
        _parentHwnd = parentHwnd;
        _initialUrl = NormalizeUrl(initialUrl);
        CurrentUrl = _initialUrl;
        _onChanged = onChanged;
        _onNewWindow = onNewWindow;
    }

    public unsafe Task<bool> InitializeAsync()
    {
        if (_initTcs is not null)
            return _initTcs.Task;

        _initTcs = new TaskCompletionSource<bool>();
        if (_env == 0 || _parentHwnd == 0)
        {
            _initTcs.TrySetResult(false);
            return _initTcs.Task;
        }

        try
        {
            void** ev = *(void***)_env;
            nint handler = WebView2EnvironmentHost.AllocateComHandler(
                (nint)(delegate* unmanaged[Stdcall]<nint, int, nint, int>)&OnControllerCreated,
                IidCtrlCompleted,
                this,
                _handlers);

            var createCtrl = (delegate* unmanaged[Stdcall]<nint, nint, nint, int>)ev[3];
            int hr = createCtrl(_env, _parentHwnd, handler);
            if (hr != 0)
            {
                KitchenLog.Warn("WebView2", $"CreateCoreWebView2Controller returned hr=0x{hr:X8}");
                _initTcs.TrySetResult(false);
            }
        }
        catch (Exception ex)
        {
            KitchenLog.Error("WebView2", "InitializeAsync failed", ex);
            _initTcs.TrySetResult(false);
        }

        return _initTcs.Task;
    }

    public unsafe void Navigate(string url)
    {
        if (_webview == 0 || _disposed)
            return;
        string normalized = NormalizeUrl(url);
        CurrentUrl = normalized;
        IsLoading = true;
        void** wv = *(void***)_webview;
        var nav = (delegate* unmanaged[Stdcall]<nint, char*, int>)wv[5];
        fixed (char* pUrl = normalized)
            _ = nav(_webview, pUrl);
        _onChanged(this);
    }

    public unsafe void GoBack()
    {
        if (_webview == 0 || _disposed)
            return;
        _ = ((delegate* unmanaged[Stdcall]<nint, int>)(*(void***)_webview)[40])(_webview);
    }

    public unsafe void GoForward()
    {
        if (_webview == 0 || _disposed)
            return;
        _ = ((delegate* unmanaged[Stdcall]<nint, int>)(*(void***)_webview)[41])(_webview);
    }

    public unsafe void Reload()
    {
        if (_webview == 0 || _disposed)
            return;
        IsLoading = true;
        _ = ((delegate* unmanaged[Stdcall]<nint, int>)(*(void***)_webview)[31])(_webview);
        _onChanged(this);
    }

    public unsafe void SetBounds(int left, int top, int right, int bottom)
    {
        if (_controller == 0 || _disposed)
            return;
        int r = Math.Max(left + 1, right);
        int b = Math.Max(top + 1, bottom);
        if (_lastBounds.Left == left && _lastBounds.Top == top && _lastBounds.Right == r && _lastBounds.Bottom == b)
            return;
        _lastBounds = new WinRect { Left = left, Top = top, Right = r, Bottom = b };
        var putBounds = (delegate* unmanaged[Stdcall]<nint, WinRect, int>)(*(void***)_controller)[6];
        _ = putBounds(_controller, _lastBounds);
    }

    public unsafe void SetVisible(bool visible)
    {
        if (_controller == 0 || _disposed || _lastVisible == visible)
            return;
        _lastVisible = visible;
        var putVisible = (delegate* unmanaged[Stdcall]<nint, int, int>)(*(void***)_controller)[4];
        _ = putVisible(_controller, visible ? 1 : 0);
    }

    public async Task<byte[]?> CapturePreviewPngAsync()
    {
        if (_webview == 0 || _disposed || !_lastVisible)
            return null;

        if (CreateStreamOnHGlobal(0, 1, out nint stream) != 0 || stream == 0)
            return null;

        var capList = new List<nint>(1);
        try
        {
            var tcs = new TaskCompletionSource<bool>();
            if (!StartCapturePreview(stream, tcs, capList))
                return null;

            Task done = await Task.WhenAny(tcs.Task, Task.Delay(1500));
            if (done != tcs.Task || !await tcs.Task || _disposed)
                return null;

            return ReadStreamBytes(stream);
        }
        finally
        {
            WebView2EnvironmentHost.ReleaseTrackedHandlers(capList);
            WebView2EnvironmentHost.ComReleaseObj(stream);
        }
    }

    private unsafe bool StartCapturePreview(nint stream, TaskCompletionSource<bool> tcs, List<nint> capList)
    {
        nint handler = WebView2EnvironmentHost.AllocateComHandler(
            (nint)(delegate* unmanaged[Stdcall]<nint, int, int>)&OnCaptureCompleted,
            IidCaptureCompleted,
            tcs,
            capList);
        var cap = (delegate* unmanaged[Stdcall]<nint, int, nint, nint, int>)(*(void***)_webview)[30];
        return cap(_webview, 0 /* PNG */, stream, handler) == 0;
    }

    private static unsafe byte[]? ReadStreamBytes(nint stream)
    {
        if (stream == 0)
            return null;

        void** sv = *(void***)stream;
        var seek = (delegate* unmanaged[Stdcall]<nint, long, uint, ulong*, int>)sv[5];
        if (seek(stream, 0, 0, null) != 0)
            return null;

        var read = (delegate* unmanaged[Stdcall]<nint, byte*, uint, uint*, int>)sv[3];
        using var ms = new MemoryStream();
        byte[] chunk = new byte[16384];
        fixed (byte* pChunk = chunk)
        {
            while (ms.Length < 12 * 1024 * 1024)
            {
                uint got = 0;
                int hr = read(stream, pChunk, (uint)chunk.Length, &got);
                if (got > 0)
                    ms.Write(chunk, 0, (int)got);
                if (hr != 0 || got < chunk.Length)
                    break;
            }
        }

        return ms.Length > 0 ? ms.ToArray() : null;
    }

    private unsafe void AttachEventsAndNavigate()
    {
        if (_webview == 0 || _disposed)
            return;

        void** wv = *(void***)_webview;

        nint srcH = WebView2EnvironmentHost.AllocateComHandler((nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, int>)&OnSourceChanged, IidSourceChanged, this, _handlers);
        fixed (long* pTok = &_srcToken)
            _ = ((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)wv[11])(_webview, srcH, pTok);

        nint navStartH = WebView2EnvironmentHost.AllocateComHandler((nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, int>)&OnNavigationStarting, IidNavStarting, this, _handlers);
        fixed (long* pTok = &_navStartToken)
            _ = ((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)wv[7])(_webview, navStartH, pTok);

        nint navDoneH = WebView2EnvironmentHost.AllocateComHandler((nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, int>)&OnNavigationCompleted, IidNavCompleted, this, _handlers);
        fixed (long* pTok = &_navDoneToken)
            _ = ((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)wv[15])(_webview, navDoneH, pTok);

        nint titleH = WebView2EnvironmentHost.AllocateComHandler((nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, int>)&OnTitleChanged, IidTitleChanged, this, _handlers);
        fixed (long* pTok = &_titleToken)
            _ = ((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)wv[46])(_webview, titleH, pTok);

        nint newWinH = WebView2EnvironmentHost.AllocateComHandler((nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, int>)&OnNewWindowRequested, IidNewWindow, this, _handlers);
        fixed (long* pTok = &_newWinToken)
            _ = ((delegate* unmanaged[Stdcall]<nint, nint, long*, int>)wv[44])(_webview, newWinH, pTok);

        Navigate(_initialUrl);
    }

    private unsafe void SyncMetadata()
    {
        if (_webview == 0 || _disposed)
            return;

        void** wv = *(void***)_webview;
        char* pSrc = null;
        if (((delegate* unmanaged[Stdcall]<nint, char**, int>)wv[4])(_webview, &pSrc) == 0 && pSrc != null)
        {
            string s = Marshal.PtrToStringUni((nint)pSrc) ?? string.Empty;
            CoTaskMemFree(pSrc);
            if (!string.IsNullOrWhiteSpace(s) && !string.Equals(s, "about:blank", StringComparison.OrdinalIgnoreCase))
                CurrentUrl = s;
        }

        char* pTitle = null;
        if (((delegate* unmanaged[Stdcall]<nint, char**, int>)wv[48])(_webview, &pTitle) == 0 && pTitle != null)
        {
            string t = Marshal.PtrToStringUni((nint)pTitle) ?? string.Empty;
            CoTaskMemFree(pTitle);
            if (!string.IsNullOrWhiteSpace(t))
                DocumentTitle = t;
        }

        int back = 0;
        if (((delegate* unmanaged[Stdcall]<nint, int*, int>)wv[38])(_webview, &back) == 0)
            CanGoBack = back != 0;

        int fwd = 0;
        if (((delegate* unmanaged[Stdcall]<nint, int*, int>)wv[39])(_webview, &fwd) == 0)
            CanGoForward = fwd != 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe int OnControllerCreated(nint self, int hr, nint ctrl)
    {
        if (WebView2EnvironmentHost.UnwrapState(self) is WebView2TabController tab)
        {
            if (!tab._disposed && hr == 0 && ctrl != 0)
            {
                WebView2EnvironmentHost.ComAddRefObj(ctrl);
                tab._controller = ctrl;
                nint wv = 0;
                if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(void***)ctrl)[25])(ctrl, &wv) == 0 && wv != 0)
                {
                    tab._webview = wv;
                    tab.AttachEventsAndNavigate();
                    tab._initTcs?.TrySetResult(true);
                    return 0;
                }
            }
            else
            {
                KitchenLog.Warn("WebView2", $"OnControllerCreated failed hr=0x{hr:X8}, disposed={tab._disposed}");
            }
            tab._initTcs?.TrySetResult(false);
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnNavigationStarting(nint self, nint sender, nint args)
    {
        if (WebView2EnvironmentHost.UnwrapState(self) is WebView2TabController tab && !tab._disposed)
        {
            tab.IsLoading = true;
            tab._onChanged(tab);
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnSourceChanged(nint self, nint sender, nint args)
    {
        if (WebView2EnvironmentHost.UnwrapState(self) is WebView2TabController tab && !tab._disposed)
        {
            tab.SyncMetadata();
            tab._onChanged(tab);
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnTitleChanged(nint self, nint sender, nint args)
    {
        if (WebView2EnvironmentHost.UnwrapState(self) is WebView2TabController tab && !tab._disposed)
        {
            tab.SyncMetadata();
            tab._onChanged(tab);
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnNavigationCompleted(nint self, nint sender, nint args)
    {
        if (WebView2EnvironmentHost.UnwrapState(self) is WebView2TabController tab && !tab._disposed)
        {
            tab.IsLoading = false;
            tab.SyncMetadata();
            tab._onChanged(tab);
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe int OnNewWindowRequested(nint self, nint sender, nint args)
    {
        if (WebView2EnvironmentHost.UnwrapState(self) is WebView2TabController tab && !tab._disposed && args != 0)
        {
            void** av = *(void***)args;
            char* pUri = null;
            if (((delegate* unmanaged[Stdcall]<nint, char**, int>)av[3])(args, &pUri) == 0 && pUri != null)
            {
                string uri = Marshal.PtrToStringUni((nint)pUri) ?? string.Empty;
                CoTaskMemFree(pUri);
                if (!string.IsNullOrWhiteSpace(uri))
                {
                    _ = ((delegate* unmanaged[Stdcall]<nint, int, int>)av[6])(args, 1);
                    tab._onNewWindow(uri);
                }
            }
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnCaptureCompleted(nint self, int hr)
    {
        if (WebView2EnvironmentHost.UnwrapState(self) is TaskCompletionSource<bool> tcs)
            tcs.TrySetResult(hr == 0);
        return 0;
    }

    private static string NormalizeUrl(string url)
    {
        string trimmed = url.Trim();
        if (trimmed.Length == 0)
            return "https://www.bing.com";
        if (trimmed.Contains("://", StringComparison.Ordinal))
            return trimmed;
        return "https://" + trimmed;
    }

    public unsafe void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_webview != 0)
        {
            try
            {
                void** wv = *(void***)_webview;
                if (_srcToken != 0) _ = ((delegate* unmanaged[Stdcall]<nint, long, int>)wv[12])(_webview, _srcToken);
                if (_navStartToken != 0) _ = ((delegate* unmanaged[Stdcall]<nint, long, int>)wv[8])(_webview, _navStartToken);
                if (_navDoneToken != 0) _ = ((delegate* unmanaged[Stdcall]<nint, long, int>)wv[16])(_webview, _navDoneToken);
                if (_newWinToken != 0) _ = ((delegate* unmanaged[Stdcall]<nint, long, int>)wv[45])(_webview, _newWinToken);
                if (_titleToken != 0) _ = ((delegate* unmanaged[Stdcall]<nint, long, int>)wv[47])(_webview, _titleToken);
            }
            catch
            {
                // Ignore unregistration errors during shutdown.
            }
        }

        if (_controller != 0)
        {
            try
            {
                _ = ((delegate* unmanaged[Stdcall]<nint, int>)(*(void***)_controller)[24])(_controller);
            }
            catch { }
            WebView2EnvironmentHost.ComReleaseObj(_controller);
            _controller = 0;
        }
        if (_webview != 0)
        {
            WebView2EnvironmentHost.ComReleaseObj(_webview);
            _webview = 0;
        }

        // Release C#'s reference to handlers; WebView2 retains its own COM refcount until its async teardown finishes.
        WebView2EnvironmentHost.ReleaseTrackedHandlers(_handlers);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect { public int Left, Top, Right, Bottom; }

    [DllImport("ole32.dll")]
    private static unsafe extern void CoTaskMemFree(void* ptr);

    [DllImport("ole32.dll")]
    private static extern int CreateStreamOnHGlobal(nint hGlobal, int fDeleteOnRelease, out nint ppstm);
}
