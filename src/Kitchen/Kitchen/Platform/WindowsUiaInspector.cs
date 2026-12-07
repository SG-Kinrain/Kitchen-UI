using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Kitchen.Platform;

/// <summary>One bounded, context-safe Windows UI Automation element returned by <c>desktop_inspect_window</c>.</summary>
public sealed record UiaElementInfo(
    string ElementId,
    nint WindowHandle,
    string ControlType,
    string Name,
    string AutomationId,
    bool Enabled,
    int Depth,
    int X,
    int Y,
    int Width,
    int Height,
    bool HasChildren);

/// <summary>Paginated result of inspecting a single focused desktop window via Windows UIA.</summary>
public sealed record UiaInspectResult(
    nint WindowHandle,
    IReadOnlyList<UiaElementInfo> Elements,
    int TotalMatched,
    int TotalVisited,
    bool Truncated);

/// <summary>
/// Native AOT-safe Windows UI Automation (<c>CUIAutomation</c>) tiered inspector.
/// Enumerates a single focused window with strict depth, item, and traversal limits so large apps
/// (Chrome, IDE, Photoshop, Explorer) never overflow the model's context window.
/// </summary>
internal static unsafe class WindowsUiaInspector
{
    private const int MaxVisitedHardCap = 1200;
    private const int MaxCachedElements = 600;

    private static readonly Guid ClsidCuiAutomation = new("FF48DBA4-60EF-4201-AA87-54103EEF594E");
    private static readonly Guid IidUiAutomation = new("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE");

    private static readonly ConcurrentDictionary<string, UiaElementInfo> Cache = new(StringComparer.Ordinal);
    private static int _nextElementSeq;

    public static bool TryResolveCachedElement(string elementId, out UiaElementInfo? info) =>
        Cache.TryGetValue(elementId, out info);

    /// <summary>
    /// Fast, bounded UIA lookup of an Explorer or Browser window's address bar value (directory path or active URL).
    /// Skips web Document subtrees so page DOMs are never traversed.
    /// </summary>
    public static string? TryReadAddressBar(nint hwnd, bool isBrowser)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0)
            return null;

        _ = CoInitializeEx(0, 0);
        Guid clsid = ClsidCuiAutomation;
        Guid iid = IidUiAutomation;
        if (CoCreateInstance(&clsid, 0, 1, &iid, out nint uia) != 0 || uia == 0)
            return null;

        nint walker = 0;
        nint rootEl = 0;
        try
        {
            void** uiaVtbl = *(void***)uia;
            var getWalker = (delegate* unmanaged[Stdcall]<nint, nint*, int>)uiaVtbl[14];
            if (getWalker(uia, &walker) != 0 || walker == 0)
                return null;

            var fromHandle = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)uiaVtbl[6];
            if (fromHandle(uia, hwnd, &rootEl) != 0 || rootEl == 0)
                return null;

            void** walkerVtbl = *(void***)walker;
            var getFirstChild = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)walkerVtbl[4];
            var getNextSibling = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)walkerVtbl[6];

            var queue = new Queue<(nint Element, int Depth)>();
            queue.Enqueue((rootEl, 0));
            rootEl = 0;
            int visited = 0;

            int maxVisited = isBrowser ? 550 : 220;
            while (queue.Count > 0 && visited < maxVisited)
            {
                (nint current, int depth) = queue.Dequeue();
                try
                {
                    visited++;
                    void** ev = *(void***)current;
                    var getType = (delegate* unmanaged[Stdcall]<nint, int*, int>)ev[21];
                    int typeId = 0;
                    _ = getType(current, &typeId);

                    // Read URL from Document ValuePattern if exposed. Allow descending into an outer browser shell
                    // Document (e.g. Vivaldi React UI at depth <= 2), while skipping nested webpage DOM subtrees.
                    if (typeId == 50030)
                    {
                        if (isBrowser)
                        {
                            string docUrl = ReadValuePattern(current, ev).Trim();
                            if (docUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                                || docUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                                return docUrl;
                        }
                        if (!isBrowser || depth > 2)
                            continue;
                    }

                    if (typeId == 50004) // Edit
                    {
                        string name = ReadBstr(current, ev[23]);
                        string aid = ReadBstr(current, ev[29]);
                        string val = ReadValuePattern(current, ev);
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            string trimmed = val.Trim();
                            if (isBrowser)
                            {
                                bool looksLikeAddressBar =
                                    aid.Contains("address", StringComparison.OrdinalIgnoreCase)
                                    || aid.Contains("omnibox", StringComparison.OrdinalIgnoreCase)
                                    || aid.Contains("url", StringComparison.OrdinalIgnoreCase)
                                    || aid.Contains("view_1022", StringComparison.OrdinalIgnoreCase)
                                    || name.Contains("address", StringComparison.OrdinalIgnoreCase)
                                    || name.Contains("地址", StringComparison.OrdinalIgnoreCase)
                                    || name.Contains("搜索", StringComparison.OrdinalIgnoreCase);
                                bool looksLikeUrl =
                                    trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                                    || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                                    || trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
                                    || (!trimmed.Contains(' ') && trimmed.Contains('.'));
                                if ((looksLikeAddressBar || looksLikeUrl) && trimmed.Length >= 3)
                                    return NormalizeBrowserUrl(trimmed);
                            }
                            else
                            {
                                bool isSearchBox =
                                    name.Contains("搜索", StringComparison.OrdinalIgnoreCase)
                                    || name.Contains("Search", StringComparison.OrdinalIgnoreCase);
                                if (!isSearchBox && Directory.Exists(trimmed))
                                    return trimmed;
                            }
                        }
                    }

                    if (depth < (isBrowser ? 14 : 7))
                    {
                        nint child = 0;
                        if (getFirstChild(walker, current, &child) == 0 && child != 0)
                        {
                            int budget = 0;
                            while (child != 0 && budget < 80)
                            {
                                budget++;
                                nint next = 0;
                                _ = getNextSibling(walker, child, &next);
                                queue.Enqueue((child, depth + 1));
                                child = next;
                            }
                            if (child != 0)
                                Release(child);
                        }
                    }
                }
                finally
                {
                    Release(current);
                }
            }

            while (queue.Count > 0)
                Release(queue.Dequeue().Element);
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (rootEl != 0) Release(rootEl);
            if (walker != 0) Release(walker);
            Release(uia);
        }
    }

    /// <summary>
    /// Enumerates live open tabs (<c>UIA_TabItemControlTypeId = 50019</c>) and active URL from a running
    /// Chromium/Firefox browser window without traversing web Document DOM subtrees.
    /// </summary>
    public static IReadOnlyList<LiveBrowserTab> EnumerateBrowserTabs(
        nint hwnd,
        string windowTitle,
        string appName,
        int maxTabs = 24)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0 || maxTabs <= 0)
            return [];

        _ = CoInitializeEx(0, 0);
        Guid clsid = ClsidCuiAutomation;
        Guid iid = IidUiAutomation;
        if (CoCreateInstance(&clsid, 0, 1, &iid, out nint uia) != 0 || uia == 0)
            return [];

        nint rootEl = 0;
        nint cond = 0;
        nint arr = 0;

        try
        {
            void** uiaVtbl = *(void***)uia;
            var fromHandle = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)uiaVtbl[6];
            if (fromHandle(uia, hwnd, &rootEl) != 0 || rootEl == 0)
                return [];

            // Native C++ UIA FindAll for UIA_ControlTypePropertyId (30003) == UIA_TabItemControlTypeId (50019).
            // Works reliably even for Vivaldi whose tab strip sits inside an outer HTML Document shell.
            var createPropCond = (delegate* unmanaged[Stdcall]<nint, int, VariantInt, nint*, int>)uiaVtbl[23];
            var vTabItem = new VariantInt { Vt = 3, IntVal = 50019 };
            if (createPropCond(uia, 30003, vTabItem, &cond) != 0 || cond == 0)
                return [];

            void** rootVtbl = *(void***)rootEl;
            var findAll = (delegate* unmanaged[Stdcall]<nint, int, nint, nint*, int>)rootVtbl[6];
            if (findAll(rootEl, 4 /* TreeScope_Descendants */, cond, &arr) != 0 || arr == 0)
                return [];

            void** arrVtbl = *(void***)arr;
            var getLen = (delegate* unmanaged[Stdcall]<nint, int*, int>)arrVtbl[3];
            var getEl = (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)arrVtbl[4];
            int len = 0;
            if (getLen(arr, &len) != 0 || len <= 0)
                return [];

            var rawTabs = new List<(string Title, string AutoId, bool IsSelected)>(Math.Min(len, maxTabs));
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < len && rawTabs.Count < maxTabs; i++)
            {
                nint el = 0;
                if (getEl(arr, i, &el) != 0 || el == 0)
                    continue;
                try
                {
                    void** ev = *(void***)el;
                    string name = ReadBstr(el, ev[23]).Trim();
                    string aid = ReadBstr(el, ev[29]).Trim();
                    if (name.Length == 0 || name.Equals("+", StringComparison.Ordinal))
                        continue;

                    string dedupKey = aid.Length > 0 ? aid + "|" + name : name;
                    if (!seenKeys.Add(dedupKey))
                        continue;

                    bool selected = ReadIsSelected(el, ev);
                    rawTabs.Add((name, aid, selected));
                }
                finally
                {
                    Release(el);
                }
            }

            if (rawTabs.Count == 0)
                return [];

            int activeIndex = rawTabs.FindIndex(t => t.IsSelected);
            if (activeIndex < 0 && !string.IsNullOrWhiteSpace(windowTitle))
            {
                for (int i = 0; i < rawTabs.Count; i++)
                {
                    string t = rawTabs[i].Title;
                    if (windowTitle.StartsWith(t, StringComparison.OrdinalIgnoreCase)
                        || windowTitle.Contains(t, StringComparison.OrdinalIgnoreCase))
                    {
                        activeIndex = i;
                        break;
                    }
                }
            }

            string? activeUrl = TryReadAddressBar(hwnd, isBrowser: true);
            var results = new List<LiveBrowserTab>(rawTabs.Count);
            for (int i = 0; i < rawTabs.Count; i++)
            {
                bool isActive = i == activeIndex;
                results.Add(new LiveBrowserTab(
                    Title: rawTabs[i].Title,
                    AutomationId: rawTabs[i].AutoId,
                    Url: isActive ? (activeUrl ?? string.Empty) : string.Empty,
                    IsActive: isActive));
            }
            return results;
        }
        catch
        {
            return [];
        }
        finally
        {
            if (arr != 0) Release(arr);
            if (cond != 0) Release(cond);
            if (rootEl != 0) Release(rootEl);
            Release(uia);
        }
    }

    private static bool ReadIsSelected(nint el, void** ev)
    {
        var getPattern = (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)ev[16];
        nint pattern = 0;
        if (getPattern(el, 10010 /* UIA_SelectionItemPatternId */, &pattern) != 0 || pattern == 0)
            return false;
        try
        {
            void** pv = *(void***)pattern;
            var getSel = (delegate* unmanaged[Stdcall]<nint, int*, int>)pv[6];
            int sel = 0;
            return getSel(pattern, &sel) == 0 && sel != 0;
        }
        finally
        {
            Release(pattern);
        }
    }

    private static string NormalizeBrowserUrl(string raw)
    {
        if (raw.Contains("://", StringComparison.Ordinal))
            return raw;
        return "https://" + raw;
    }

    private static string ReadValuePattern(nint el, void** ev)
    {
        var getPattern = (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)ev[16];
        nint pattern = 0;
        if (getPattern(el, 10002 /* UIA_ValuePatternId */, &pattern) != 0 || pattern == 0)
            return string.Empty;
        try
        {
            void** pv = *(void***)pattern;
            return ReadBstr(pattern, pv[4]); // IUIAutomationValuePattern::get_CurrentValue
        }
        finally
        {
            Release(pattern);
        }
    }

    public static UiaInspectResult InspectWindow(
        nint hwnd,
        string? controlTypeFilter = null,
        string? query = null,
        int maxDepth = 4,
        int limit = 50,
        int offset = 0,
        int originOffsetX = 0,
        int originOffsetY = 0)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0)
            return new UiaInspectResult(hwnd, [], 0, 0, false);

        maxDepth = Math.Clamp(maxDepth, 1, 6);
        limit = Math.Clamp(limit, 1, 100);
        offset = Math.Max(0, offset);

        _ = CoInitializeEx(0, 0); // COINIT_MULTITHREADED; safe if already initialized (RPC_E_CHANGED_MODE)
        Guid clsid = ClsidCuiAutomation;
        Guid iid = IidUiAutomation;
        if (CoCreateInstance(&clsid, 0, 1, &iid, out nint uia) != 0 || uia == 0)
            return new UiaInspectResult(hwnd, [], 0, 0, false);

        nint walker = 0;
        nint rootEl = 0;
        var matched = new List<UiaElementInfo>();
        int visited = 0;
        bool truncated = false;

        try
        {
            void** uiaVtbl = *(void***)uia;
            // IUIAutomation::get_ControlViewWalker = slot 14
            var getWalker = (delegate* unmanaged[Stdcall]<nint, nint*, int>)uiaVtbl[14];
            if (getWalker(uia, &walker) != 0 || walker == 0)
                return new UiaInspectResult(hwnd, [], 0, 0, false);

            nint startEl = 0;
            // IUIAutomation::ElementFromHandle = slot 6
            var fromHandle = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)uiaVtbl[6];
            if (fromHandle(uia, hwnd, &startEl) != 0 || startEl == 0)
                return new UiaInspectResult(hwnd, [], 0, 0, false);

            rootEl = startEl;
            if (originOffsetX != 0 || originOffsetY != 0)
            {
                // Optional drill-down point inside the window if caller targeted a sub-container.
                var fromPoint = (delegate* unmanaged[Stdcall]<nint, WinPoint, nint*, int>)uiaVtbl[7];
                nint ptEl = 0;
                if (fromPoint(uia, new WinPoint { X = originOffsetX, Y = originOffsetY }, &ptEl) == 0 && ptEl != 0)
                {
                    Release(rootEl);
                    rootEl = ptEl;
                }
            }

            if (Cache.Count > MaxCachedElements)
                Cache.Clear();

            string? normType = string.IsNullOrWhiteSpace(controlTypeFilter) ? null : controlTypeFilter.Trim().ToLowerInvariant();
            string? normQuery = string.IsNullOrWhiteSpace(query) ? null : query.Trim();

            var queue = new Queue<(nint Element, int Depth)>();
            queue.Enqueue((rootEl, 0));
            rootEl = 0; // owned by queue now

            void** walkerVtbl = *(void***)walker;
            var getFirstChild = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)walkerVtbl[4];
            var getNextSibling = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)walkerVtbl[6];

            while (queue.Count > 0)
            {
                (nint current, int depth) = queue.Dequeue();
                try
                {
                    visited++;
                    if (visited > MaxVisitedHardCap)
                    {
                        truncated = true;
                        continue;
                    }

                    nint firstChild = 0;
                    _ = getFirstChild(walker, current, &firstChild);
                    bool hasChildren = firstChild != 0;

                    if (depth > 0)
                    {
                        if (TryReadElement(current, hwnd, depth, hasChildren, out UiaElementInfo? info)
                            && info is not null
                            && MatchesFilters(info, normType, normQuery))
                        {
                            matched.Add(info);
                        }
                    }

                    if (depth < maxDepth && firstChild != 0)
                    {
                        nint child = firstChild;
                        firstChild = 0;
                        int siblingBudget = 0;
                        while (child != 0 && siblingBudget < 200)
                        {
                            siblingBudget++;
                            nint next = 0;
                            _ = getNextSibling(walker, child, &next);
                            queue.Enqueue((child, depth + 1));
                            child = next;
                        }

                        if (child != 0)
                        {
                            truncated = true;
                            Release(child);
                        }
                    }
                    else if (firstChild != 0)
                    {
                        Release(firstChild);
                    }
                }
                finally
                {
                    Release(current);
                }
            }

            while (queue.Count > 0)
                Release(queue.Dequeue().Element);

            var page = matched.Skip(offset).Take(limit).ToList();
            foreach (UiaElementInfo el in page)
                Cache[el.ElementId] = el;

            return new UiaInspectResult(hwnd, page, matched.Count, visited, truncated || (offset + page.Count < matched.Count));
        }
        finally
        {
            if (rootEl != 0) Release(rootEl);
            if (walker != 0) Release(walker);
            Release(uia);
        }
    }

    private static bool TryReadElement(nint el, nint hwnd, int depth, bool hasChildren, out UiaElementInfo? info)
    {
        info = null;
        void** v = *(void***)el;

        var getOffscreen = (delegate* unmanaged[Stdcall]<nint, int*, int>)v[38];
        int offscreen = 0;
        if (getOffscreen(el, &offscreen) == 0 && offscreen != 0)
            return false;

        var getRect = (delegate* unmanaged[Stdcall]<nint, WinRect*, int>)v[43];
        WinRect rc = default;
        if (getRect(el, &rc) != 0)
            return false;

        int w = rc.Right - rc.Left;
        int h = rc.Bottom - rc.Top;
        if (w < 4 || h < 4 || w > 8192 || h > 8192)
            return false;

        var getType = (delegate* unmanaged[Stdcall]<nint, int*, int>)v[21];
        int typeId = 0;
        _ = getType(el, &typeId);
        string typeName = MapControlType(typeId);

        var getEnabled = (delegate* unmanaged[Stdcall]<nint, int*, int>)v[28];
        int enabledInt = 1;
        _ = getEnabled(el, &enabledInt);

        string name = ReadBstr(el, v[23]);
        string autoId = ReadBstr(el, v[29]);

        // Skip unnamed structural containers with zero semantic signal.
        if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(autoId) && typeName is "pane" or "group" or "custom")
            return false;

        if (name.Length > 80)
            name = name[..80] + "…";
        if (autoId.Length > 60)
            autoId = autoId[..60] + "…";

        string id = "el-" + Interlocked.Increment(ref _nextElementSeq).ToString(System.Globalization.CultureInfo.InvariantCulture);
        info = new UiaElementInfo(id, hwnd, typeName, name, autoId, enabledInt != 0, depth, rc.Left, rc.Top, w, h, hasChildren);
        return true;
    }

    private static bool MatchesFilters(UiaElementInfo el, string? normType, string? normQuery)
    {
        if (normType is not null)
        {
            if (normType == "interactive")
            {
                if (el.ControlType is not ("button" or "edit" or "menu_item" or "tab_item" or "tree_item"
                    or "list_item" or "checkbox" or "combobox" or "hyperlink" or "radio_button" or "slider" or "split_button"))
                    return false;
            }
            else if (!string.Equals(el.ControlType, normType, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (normQuery is not null)
        {
            bool hitName = el.Name.Contains(normQuery, StringComparison.OrdinalIgnoreCase);
            bool hitId = el.AutomationId.Contains(normQuery, StringComparison.OrdinalIgnoreCase);
            bool hitType = el.ControlType.Contains(normQuery, StringComparison.OrdinalIgnoreCase);
            if (!hitName && !hitId && !hitType)
                return false;
        }

        return true;
    }

    private static string ReadBstr(nint el, void* slotPtr)
    {
        var getter = (delegate* unmanaged[Stdcall]<nint, nint*, int>)slotPtr;
        nint bstr = 0;
        if (getter(el, &bstr) != 0 || bstr == 0)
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

    private static void Release(nint unk)
    {
        if (unk == 0)
            return;
        void** v = *(void***)unk;
        var rel = (delegate* unmanaged[Stdcall]<nint, uint>)v[2];
        _ = rel(unk);
    }

    private static string MapControlType(int id) => id switch
    {
        50000 => "button",
        50001 => "calendar",
        50002 => "checkbox",
        50003 => "combobox",
        50004 => "edit",
        50005 => "hyperlink",
        50006 => "image",
        50007 => "list_item",
        50008 => "list",
        50009 => "menu",
        50010 => "menu_bar",
        50011 => "menu_item",
        50012 => "progress_bar",
        50013 => "radio_button",
        50014 => "scroll_bar",
        50015 => "slider",
        50016 => "spinner",
        50017 => "status_bar",
        50018 => "tab",
        50019 => "tab_item",
        50020 => "text",
        50021 => "tool_bar",
        50022 => "tool_tip",
        50023 => "tree",
        50024 => "tree_item",
        50025 => "custom",
        50026 => "group",
        50027 => "thumb",
        50028 => "data_grid",
        50029 => "data_item",
        50030 => "document",
        50031 => "split_button",
        50032 => "window",
        50033 => "pane",
        _ => "element_" + id,
    };

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(nint reserved, uint coInit);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(Guid* rclsid, nint outer, uint clsCtx, Guid* riid, out nint ppv);

    [DllImport("oleaut32.dll")]
    private static extern void SysFreeString(nint bstr);

    [StructLayout(LayoutKind.Sequential)]
    private struct WinPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VariantInt
    {
        public ushort Vt, W1, W2, W3;
        public int IntVal;
        public int Pad;
        public nint Pad2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
