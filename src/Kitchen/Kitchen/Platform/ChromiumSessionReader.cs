using System.Text;

namespace Kitchen.Platform;

/// <summary>One open tab parsed from a Chromium-family browser SNSS session file (Vivaldi, Chrome, Edge, Brave, Opera).</summary>
public sealed record ChromiumTabRecord(string BrowserApp, string Title, string Url);

/// <summary>
/// Portable, read-only parser for Chromium SNSS (<c>Session_*</c> / <c>Tabs_*</c>) session files.
/// Discovers all installed Chromium-based browsers on any Windows profile without requiring debugging ports or locks.
/// </summary>
public static class ChromiumSessionReader
{
    private const byte CmdSetTabWindow = 1;
    private const byte CmdUpdateTabNavigation = 6;
    private const byte CmdTabClosed = 8;
    private const byte CmdWindowClosed = 9;
    private const byte CmdSetSelectedNavigationIndex = 14;

    private static readonly (string AppName, string RelativeUserData)[] KnownBrowsers =
    [
        ("Vivaldi", @"Vivaldi\User Data"),
        ("Msedge", @"Microsoft\Edge\User Data"),
        ("Chrome", @"Google\Chrome\User Data"),
        ("Brave", @"BraveSoftware\Brave-Browser\User Data"),
        ("Opera", @"Opera Software\Opera Stable"),
    ];

    /// <summary>
    /// Reads open tabs across installed Chromium browsers, prioritizing browsers listed in <paramref name="runningApps"/>.
    /// Gracefully skips any browser or profile directory that does not exist or has exclusively locked active files.
    /// </summary>
    public static IReadOnlyList<ChromiumTabRecord> ReadOpenTabs(IReadOnlySet<string>? runningApps = null, int maxTabsPerBrowser = 24)
    {
        if (!OperatingSystem.IsWindows())
            return [];

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var results = new List<ChromiumTabRecord>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach ((string appName, string relPath) in KnownBrowsers)
        {
            if (runningApps is not null && runningApps.Count > 0 && !runningApps.Contains(appName))
                continue;

            string baseDir = Path.Combine(localAppData, relPath);
            if (!Directory.Exists(baseDir))
            {
                baseDir = Path.Combine(roamingAppData, relPath);
                if (!Directory.Exists(baseDir))
                    continue;
            }

            int addedForBrowser = 0;
            foreach (string profileDir in EnumerateProfiles(baseDir))
            {
                string sessionsDir = Path.Combine(profileDir, "Sessions");
                if (!Directory.Exists(sessionsDir))
                    continue;

                IReadOnlyList<ChromiumTabRecord> profileTabs = ReadProfileSessions(appName, sessionsDir);
                foreach (ChromiumTabRecord tab in profileTabs)
                {
                    if (!IsUsefulWebUrl(tab.Url))
                        continue;
                    if (!seenUrls.Add(tab.Url))
                        continue;

                    results.Add(tab);
                    addedForBrowser++;
                    if (addedForBrowser >= maxTabsPerBrowser)
                        break;
                }

                if (addedForBrowser >= maxTabsPerBrowser)
                    break;
            }
        }

        return results;
    }

    private static IEnumerable<string> EnumerateProfiles(string userDataDir)
    {
        string directSessions = Path.Combine(userDataDir, "Sessions");
        if (Directory.Exists(directSessions))
            yield return userDataDir;

        string defaultProfile = Path.Combine(userDataDir, "Default");
        if (Directory.Exists(defaultProfile))
            yield return defaultProfile;

        IEnumerable<string> extra;
        try
        {
            extra = Directory.EnumerateDirectories(userDataDir, "Profile *");
        }
        catch
        {
            yield break;
        }

        foreach (string dir in extra)
            yield return dir;
    }

    private static IReadOnlyList<ChromiumTabRecord> ReadProfileSessions(string appName, string sessionsDir)
    {
        List<FileInfo> candidates;
        try
        {
            candidates = Directory.GetFiles(sessionsDir, "Session_*")
                .Concat(Directory.GetFiles(sessionsDir, "Tabs_*"))
                .Select(p => new FileInfo(p))
                .Where(f => f.Exists && f.Length > 8 && f.Length <= 24 * 1024 * 1024)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(6)
                .ToList();
        }
        catch
        {
            return [];
        }

        // Prefer newest readable Session_* first (tracks open vs closed tabs), then fall back to Tabs_*.
        foreach (FileInfo fi in candidates.Where(f => f.Name.StartsWith("Session_", StringComparison.OrdinalIgnoreCase))
            .Concat(candidates.Where(f => f.Name.StartsWith("Tabs_", StringComparison.OrdinalIgnoreCase))))
        {
            if (TryReadBytesShared(fi.FullName, out byte[]? data) && data is not null)
            {
                IReadOnlyList<ChromiumTabRecord> parsed = ParseSnssBytes(appName, data);
                if (parsed.Count > 0)
                    return parsed;
            }
        }

        return [];
    }

    /// <summary>Parses a raw Chromium SNSS byte buffer into open tab records (pure managed, cross-platform testable).</summary>
    public static IReadOnlyList<ChromiumTabRecord> ParseSnssBytes(string appName, byte[] data)
    {
        if (data.Length < 12 || data[0] != (byte)'S' || data[1] != (byte)'N' || data[2] != (byte)'S' || data[3] != (byte)'S')
            return [];

        var tabNavs = new Dictionary<int, Dictionary<int, (string Url, string Title)>>();
        var selectedNav = new Dictionary<int, int>();
        var tabWindow = new Dictionary<int, int>();
        var closedTabs = new HashSet<int>();
        var closedWindows = new HashSet<int>();

        int pos = 8;
        while (pos + 3 <= data.Length)
        {
            ushort size = BitConverter.ToUInt16(data, pos);
            pos += 2;
            if (size == 0 || pos + size > data.Length)
                break;

            byte cmd = data[pos];
            int payloadOff = pos + 1;
            int payloadLen = size - 1;
            pos += size;

            switch (cmd)
            {
                case CmdSetTabWindow when payloadLen >= 8:
                {
                    int winId = BitConverter.ToInt32(data, payloadOff);
                    int tabId = BitConverter.ToInt32(data, payloadOff + 4);
                    tabWindow[tabId] = winId;
                    closedWindows.Remove(winId);
                    closedTabs.Remove(tabId);
                    break;
                }
                case CmdUpdateTabNavigation when payloadLen >= 16:
                {
                    // Pickle: [int32 picklePayloadSize][int32 tabId][int32 navIndex][int32 urlLen][urlBytes padded][int32 titleChars][titleUtf16 padded]
                    int tabId = BitConverter.ToInt32(data, payloadOff + 4);
                    int navIndex = BitConverter.ToInt32(data, payloadOff + 8);
                    int urlLen = BitConverter.ToInt32(data, payloadOff + 12);
                    int cursor = payloadOff + 16;
                    if (urlLen > 0 && urlLen < 4096 && cursor + urlLen <= payloadOff + payloadLen)
                    {
                        string url = Encoding.UTF8.GetString(data, cursor, urlLen);
                        cursor += (urlLen + 3) & ~3;
                        string title = string.Empty;
                        if (cursor + 4 <= payloadOff + payloadLen)
                        {
                            int titleChars = BitConverter.ToInt32(data, cursor);
                            cursor += 4;
                            if (titleChars > 0 && titleChars < 2048 && cursor + (titleChars * 2) <= payloadOff + payloadLen)
                                title = Encoding.Unicode.GetString(data, cursor, titleChars * 2);
                        }

                        if (!tabNavs.TryGetValue(tabId, out var navMap))
                        {
                            navMap = new Dictionary<int, (string Url, string Title)>();
                            tabNavs[tabId] = navMap;
                        }
                        navMap[navIndex] = (url, title.Trim());
                        closedTabs.Remove(tabId);
                    }
                    break;
                }
                case CmdTabClosed when payloadLen >= 4:
                {
                    int tabId = BitConverter.ToInt32(data, payloadOff);
                    closedTabs.Add(tabId);
                    break;
                }
                case CmdWindowClosed when payloadLen >= 4:
                {
                    int winId = BitConverter.ToInt32(data, payloadOff);
                    closedWindows.Add(winId);
                    break;
                }
                case CmdSetSelectedNavigationIndex when payloadLen >= 8:
                {
                    int tabId = BitConverter.ToInt32(data, payloadOff);
                    int index = BitConverter.ToInt32(data, payloadOff + 4);
                    selectedNav[tabId] = index;
                    break;
                }
            }
        }

        var openTabs = new List<ChromiumTabRecord>();
        foreach ((int tabId, var navMap) in tabNavs)
        {
            if (closedTabs.Contains(tabId))
                continue;
            if (tabWindow.TryGetValue(tabId, out int winId) && closedWindows.Contains(winId))
                continue;
            if (navMap.Count == 0)
                continue;

            (string Url, string Title) chosen;
            if (selectedNav.TryGetValue(tabId, out int sel) && navMap.TryGetValue(sel, out chosen))
            {
                // Selected navigation entry matched.
            }
            else
            {
                int latestKey = navMap.Keys.Max();
                chosen = navMap[latestKey];
            }

            if (string.IsNullOrWhiteSpace(chosen.Url))
                continue;

            string displayTitle = string.IsNullOrWhiteSpace(chosen.Title) ? chosen.Url : chosen.Title;
            openTabs.Add(new ChromiumTabRecord(appName, displayTitle, chosen.Url));
        }

        return openTabs;
    }

    private static bool IsUsefulWebUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    private static bool TryReadBytesShared(string path, out byte[]? data)
    {
        data = null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length <= 8 || fs.Length > 24 * 1024 * 1024)
                return false;
            byte[] buf = new byte[fs.Length];
            fs.ReadExactly(buf);
            data = buf;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
