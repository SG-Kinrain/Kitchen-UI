using Fuju;
using Fuju.Imaging;

namespace Kitchen.Core;

/// <summary>What a snapshot came from.</summary>
public enum SnapshotKind
{
    Text,
    Image,
    File,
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

    /// <summary>Monotonic z-order bumped whenever a card is picked up or clicked.</summary>
    public int ZOrder { get; set; }
}

/// <summary>A line on the countertop: a verb from one card to another, which is what grants permission.</summary>
public sealed class VerbEdge
{
    public required string Id { get; init; }

    public required string FromId { get; init; }

    public required string ToId { get; init; }

    public required VerbKind Verb { get; init; }
}

/// <summary>One step of a run, as the flow screen shows it and as the tray can hold it.</summary>
public sealed class StepNode
{
    public required string Id { get; init; }

    public required int Round { get; init; }

    public required string Title { get; set; }

    public string Detail { get; set; } = string.Empty;

    public StepStatus Status { get; set; } = StepStatus.Pending;

    public TrafficLight Pacing { get; set; } = TrafficLight.Green;

    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
}

/// <summary>One firing of the kitchen: the goal, and the steps it produced.</summary>
public sealed class RoundInfo
{
    public required int Index { get; init; }

    public required string Goal { get; init; }

    public List<StepNode> Steps { get; } = [];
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
        _ => FluentIcons.Sparkle20Regular,
    };
}
