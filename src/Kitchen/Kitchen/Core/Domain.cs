using Fuju;
using Fuju.Imaging;

namespace Kitchen.Core;

/// <summary>What a snapshot came from.</summary>
public enum SnapshotKind
{
    Text,
    Image,
    File,
    Folder,
    Link,
    Step,
}

/// <summary>The verbs on the left rail: a meaning and a permission, at once.</summary>
public enum VerbKind
{
    Do,
    Write,
    Read,
    Delete,
    Edit,
    Reference,
    Fork,
    Link,
    Custom,
}

/// <summary>The traffic light of the pet: what the run is allowed to do next.</summary>
public enum TrafficLight
{
    Green,
    Yellow,
    Red,
}

/// <summary>Where a step of a run is.</summary>
public enum StepStatus
{
    Pending,
    Running,
    Done,
    Blocked,
}

/// <summary>Where a card came from: a snapshot the user collected, a window that is open, or a past step.</summary>
/// <summary>Adaptive visualization style for an execution step node.</summary>
public enum StepKind
{
    Generic,
    FileScan,
    CodeDiff,
    Design,
}

/// <summary>One visual artifact attached to a step (file hit, module dependency node, or keyframe).</summary>
public sealed record StepArtifact(string Label, string Detail = "", string Path = "", bool Highlighted = false);

/// <summary>One file or subfolder inside the right-side workspace browser.</summary>
public sealed record WorkspaceEntry(
    string Name,
    string FullPath,
    bool IsDirectory,
    long SizeBytes,
    string Extension,
    Fuju.Imaging.ImageSource? PreviewImage = null);

/// <summary>One commit entry read from the active workspace Git repository.</summary>
public sealed record GitCommitItem(
    string Hash,
    string ShortHash,
    string Subject,
    string Author,
    string RelativeTime);

/// <summary>One uncommitted file change in the active workspace Git repository.</summary>
public sealed record GitChangedFile(
    string Status,
    string RelativePath,
    string FullPath);

/// <summary>One tab captured from an external Chromium/desktop browser session.</summary>
public sealed record ExternalBrowserTab(
    string Id,
    string BrowserApp,
    string Title,
    string Url,
    bool IsLiveWindow = false,
    Fuju.Imaging.ImageSource? PreviewImage = null,
    string StableCardKey = "");

/// <summary>One tab hosted in the embedded WebView2 multi-tab browser inside the right panel.</summary>
public sealed class EmbeddedBrowserTab
{
    public required string Id { get; init; }
    public string Title { get; set; } = "New Tab";
    public string Url { get; set; } = "https://www.bing.com";
    public bool IsLoading { get; set; }
    public bool CanGoBack { get; set; }
    public bool CanGoForward { get; set; }
    public Fuju.Imaging.ImageSource? PreviewImage { get; set; }
}

public enum CardSource
{
    Snapshot,
    Window,
    Step,
}

/// <summary>One thing the user collected: a paste, a drag, or a step of a run.</summary>
public sealed class SnapshotItem
{
    public required string Id { get; init; }

    public required SnapshotKind Kind { get; init; }

    public required string Title { get; set; }

    public string Body { get; init; } = string.Empty;

    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;

    /// <summary>Whether the model has seen it; a used snapshot sinks to the end of the tray.</summary>
    public bool Used { get; set; }

    /// <summary>Optional real raster preview (e.g. clipboard bitmap or dropped image file).</summary>
    public ImageSource? PreviewImage { get; set; }
}

/// <summary>A window the machine has open (populated by <see cref="Platform.IDesktopAdapter"/>).</summary>
public sealed class WindowItem
{
    public required string Id { get; init; }

    public required string App { get; init; }

    public required string Title { get; init; }

    public string Target { get; init; } = string.Empty;

    public bool WasActive { get; init; }

    public nint Handle { get; init; }

    /// <summary>Window aspect ratio (width / height), clamped for sane thumbnail strip layout.</summary>
    public float AspectRatio { get; init; } = 16f / 9f;

    /// <summary>Optional live thumbnail captured from the OS window.</summary>
    public ImageSource? PreviewImage { get; set; }
}

/// <summary>A card on the countertop, placed at a coordinate of the working area.</summary>
public sealed class CountertopCard
{
    public required string Id { get; init; }

    public required CardSource Source { get; init; }

    /// <summary>The snapshot, window or step it points at.</summary>
    public required string SourceId { get; init; }

    public required string Title { get; set; }

    public string Subtitle { get; set; } = string.Empty;

    /// <summary>Text excerpt rendered inside text/link/step preview thumbnails.</summary>
    public string BodyPreview { get; init; } = string.Empty;

    /// <summary>What the schematic preview draws when no live image is attached.</summary>
    public SnapshotKind Kind { get; init; } = SnapshotKind.Text;

    /// <summary>Aspect ratio of the preview image (width / height).</summary>
    public float AspectRatio { get; init; } = 16f / 10f;

    /// <summary>Optional live preview carried over from the window or snapshot.</summary>
    public ImageSource? PreviewImage { get; set; }

    public float X { get; set; }

    public float Y { get; set; }

    /// <summary>Optional user note written in the rounded field directly beneath the card.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Monotonic z-order bumped whenever a card is picked up or clicked.</summary>
    public int ZOrder { get; set; }
}

/// <summary>A line on the countertop: a verb from one card to another, which is what grants permission.</summary>
public sealed class VerbEdge
{
    public required string Id { get; init; }

    public required string FromId { get; init; }

    public required string ToId { get; init; }

    public required VerbKind Verb { get; set; }

    /// <summary>Optional user-typed custom verb label; empty when using a preset verb or plain -> link.</summary>
    public string CustomLabel { get; set; } = string.Empty;
}

/// <summary>One step of a run, as the flow screen shows it and as the tray can hold it.</summary>
public sealed partial class StepNode : Observable
{
    public required string Id { get; init; }

    public required int Round { get; init; }

    public required string Title { get; set; }

    public string Detail { get; set; } = string.Empty;

    public StepStatus Status { get; set; } = StepStatus.Pending;

    public TrafficLight Pacing { get; set; } = TrafficLight.Green;

    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;

    public StepKind Kind { get; set; } = StepKind.Generic;

    public int ScannedCount { get; set; }

    public int HitCount { get; set; }

    public string DiffSummary { get; set; } = string.Empty;

    /// <summary>True when this step performs a destructive, privileged, external-write, or sensitive action (even under Full Access).</summary>
    public bool IsSensitive { get; set; }

    public string SensitivityReason { get; set; } = string.Empty;

    /// <summary>True when this step represents a model assistant reply rather than an internal work/tool step.</summary>
    public bool IsReply { get; set; }

    /// <summary>True when the user has expanded a compact work step to inspect its full command/detail.</summary>
    public bool IsExpanded { get; set; }

    [State] public partial int Version { get; set; }

    public void Touch() => Version++;

    public List<StepArtifact> Artifacts { get; } = [];
}

/// <summary>One spatial annotation on screen: dims surroundings, highlights a red box, and points an arrow.</summary>
public sealed record SpotlightTarget(
    string Id,
    string Title,
    string Instruction,
    float X,
    float Y,
    float Width,
    float Height,
    bool IsScreenPixels = false);

/// <summary>One firing of the kitchen: the goal, and the steps it produced.</summary>
public sealed partial class RoundInfo : Observable
{
    public required int Index { get; init; }

    public required string Goal { get; init; }

    /// <summary>Manual expand/collapse override by the user; null uses automatic collapse for prior rounds.</summary>
    [State] public partial bool? ExpandedOverride { get; set; }

    /// <summary>Number of most-recent steps rendered when this round is expanded (lazy-loaded upward).</summary>
    [State] public partial int VisibleStepLimit { get; set; } = 18;

    public StateList<StepNode> Steps { get; } = [];
}

/// <summary>What a verb means for permission: the left rail is also the boundary of what the model may touch.</summary>
public static class Verbs
{
    /// <summary>Every preset verb on the rail, in display order.</summary>
    public static readonly VerbKind[] All =
    [
        VerbKind.Do,
        VerbKind.Write,
        VerbKind.Read,
        VerbKind.Edit,
        VerbKind.Delete,
        VerbKind.Reference,
        VerbKind.Fork,
    ];

    /// <summary>Whether a verb lets the model change the thing it points at.</summary>
    public static bool AllowsWrite(this VerbKind verb) =>
        verb is VerbKind.Do or VerbKind.Write or VerbKind.Edit or VerbKind.Delete;

    /// <summary>Whether a verb is read-only: what a line with it points at may only be read.</summary>
    public static bool IsReadOnly(this VerbKind verb) => !verb.AllowsWrite();

    /// <summary>The accent colour representing this verb's permission class.</summary>
    public static Color AccentColor(this VerbKind verb) => verb switch
    {
        VerbKind.Read or VerbKind.Reference => Tokens.Blue,
        VerbKind.Delete => Tokens.Red,
        VerbKind.Fork => Tokens.Violet,
        VerbKind.Link => Tokens.InkMuted,
        VerbKind.Custom => Tokens.Accent,
        _ => Tokens.Fire,
    };

    /// <summary>The Fluent icon for this verb.</summary>
    public static VectorPath IconPath(this VerbKind verb) => verb switch
    {
        VerbKind.Do => FluentIcons.Play20Regular,
        VerbKind.Write => FluentIcons.Pen20Regular,
        VerbKind.Read => FluentIcons.Search20Regular,
        VerbKind.Edit => FluentIcons.Edit20Regular,
        VerbKind.Delete => FluentIcons.Delete20Regular,
        VerbKind.Reference => FluentIcons.BookOpen20Regular,
        VerbKind.Fork => FluentIcons.ArrowSplit20Regular,
        VerbKind.Link => FluentIcons.ArrowRight20Regular,
        VerbKind.Custom => FluentIcons.Edit20Regular,
        _ => FluentIcons.Sparkle20Regular,
    };
}

/// <summary>One selectable option presented by an agent question prompt.</summary>
public sealed record AgentQuestionOption(string Label, string Description = "");

/// <summary>One question item inside a pending agent user-input request.</summary>
public sealed record AgentQuestionItem(
    string Id,
    string Header,
    string Question,
    IReadOnlyList<AgentQuestionOption> Options,
    bool IsOther = true,
    bool IsSecret = false);

/// <summary>Pending model question awaiting user response in either the Pet or Kitchen view.</summary>
public sealed record AgentQuestionRequest(
    string RequestId,
    IReadOnlyList<AgentQuestionItem> Items);
