using System.Collections.Immutable;

namespace Anchor.Core.Models;

public enum NoteKind { Text, Checklist }

public enum NoteColor { Default, Sand, Rose, Sage, Sky, Lavender, Graphite }

public enum PinMode { Floating, Desktop, Window, AlwaysOnTop }

public sealed record NoteAppearance
{
    public const double MinFontSize = 10, MaxFontSize = 32, DefaultFontSize = 14, MinOpacity = 0.4;

    public NoteColor Color { get; init; }
    public double FontSize { get; init => field = double.IsFinite(value) ? Math.Clamp(value, MinFontSize, MaxFontSize) : DefaultFontSize; } = DefaultFontSize;
    public double Opacity { get; init => field = double.IsFinite(value) ? Math.Clamp(value, MinOpacity, 1) : 1; } = 1;
    public bool Compact { get; init; }
    public bool Frosted { get; init; }
}

/// <summary>
/// A window position in device-independent units, relative to its monitor's work area.
/// Storing it this way keeps it correct when scaling or resolution changes.
/// </summary>
public sealed record WindowPlacement(string Monitor, double X, double Y, double Width, double Height)
{
    public const double DefaultWidth = 340, DefaultHeight = 420, MinWidth = 220, MinHeight = 140;
}

/// <summary>Offset from a target window's nearest corner, in device-independent units.</summary>
public sealed record AttachOffset(bool FromRight, bool FromBottom, double Dx, double Dy);

/// <param name="TargetApp">Executable name only (for example chrome.exe), used to suggest what to reattach to.</param>
public sealed record PinSettings(PinMode Mode = PinMode.Floating, bool Locked = false, AttachOffset? Offset = null, string? TargetApp = null);

/// <summary>An immutable snapshot of one note. Changing a note means replacing the snapshot.</summary>
public sealed record Note
{
    public required Guid Id { get; init; }
    public string Title { get; init; } = "";
    public NoteKind Kind { get; init; }
    public NoteDocument Document { get; init; } = NoteDocument.Empty();
    public bool HideCompleted { get; init; }
    public InputMode Input { get; init; }
    public InkDocument Ink { get; init; } = InkDocument.Empty;
    public Paper Paper { get; init; } = new();
    public DateTimeOffset Created { get; init; }
    public DateTimeOffset Modified { get; init; }
    public DateTimeOffset? Deleted { get; init; }
    public bool IsOpen { get; init; }
    public NoteAppearance Appearance { get; init; } = new();
    public PinSettings Pin { get; init; } = new();
    public ImmutableDictionary<PinMode, WindowPlacement> Placements { get; init; } = ImmutableDictionary<PinMode, WindowPlacement>.Empty;

    /// <summary>The title, or the first line with text, or a plain fallback.</summary>
    public string DisplayTitle
    {
        get
        {
            var text = !string.IsNullOrWhiteSpace(Title) ? Title : Document.Blocks.FirstOrDefault(b => !b.IsBlank)?.Text;
            if (text is null && Ink.Count > 0) return "Handwritten note";
            if (text is null) return Kind == NoteKind.Checklist ? "Empty checklist" : "Empty note";
            text = text.Trim();
            if (text.Length <= 60) return text;
            var cut = char.IsHighSurrogate(text[58]) ? 58 : 59;
            return text[..cut].TrimEnd() + "…";
        }
    }

    /// <summary>Nothing typed and nothing drawn.</summary>
    public bool IsBlank => Document.IsBlank && Ink.Count == 0 && Ink.Damaged.IsEmpty;

    public Note WithKind(NoteKind kind) => kind == Kind ? this : this with
    {
        Kind = kind,
        Document = kind == NoteKind.Checklist ? Document.ForChecklist() : Document.ForNote(),
    };

    public bool Matches(string query) =>
        Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Document.Blocks.Any(b => b.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase));
}
