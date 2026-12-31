namespace Anchor.Core.Models;

public enum ThemeChoice { System, Light, Dark }

public enum SecondLaunch { ShowNotes, NewNote }

public enum TargetClosed { KeepFloating, CloseNote, PinToDesktop }

public enum MotionChoice { System, On, Off }

/// <summary>App-wide preferences. Launch at startup is not here: Windows itself is the source of truth for it.</summary>
public sealed record AppSettings
{
    public bool RestoreNotes { get; init; } = true;
    public NoteKind DefaultKind { get; init; }
    public SecondLaunch SecondLaunch { get; init; }
    public bool ExitWhenLastNoteCloses { get; init; }
    public string NewNoteHotkey { get; init; } = "Ctrl+Alt+N";
    public ThemeChoice Theme { get; init; }
    public MotionChoice Motion { get; init; }
    public NoteAppearance DefaultAppearance { get; init; } = new();
    public PinMode DefaultPinMode { get; init; }
    public bool DefaultLocked { get; init; }
    public TargetClosed TargetClosed { get; init; }
    public InkSettings Ink { get; init; } = new();
}

/// <summary>Handwriting preferences. The tools change them too, if <see cref="RememberTools"/> is on.</summary>
public sealed record InkSettings
{
    /// <summary>The colour of the note's text, whatever the theme makes that. Strokes keep it as it is, so they stay readable in another theme. Real colours are 0xFFrrggbb.</summary>
    public const uint Automatic = 0;

    public InputMode DefaultMode { get; init; }
    public Paper DefaultPaper { get; init; } = new();
    public bool FingerDraws { get; init; } = true;
    public bool PenOnly { get; init; }
    public bool Pressure { get; init; } = true;
    public bool ContinueBelow { get; init; } = true;
    public bool PinchZoom { get; init; }
    public bool RememberTools { get; init; } = true;

    public InkTool Tool { get; init; }
    public bool MouseDraws { get; init; }
    public uint PenColor { get; init; }
    public uint PencilColor { get; init; }
    public uint HighlighterColor { get; init; } = 0xFFFFD400;
    public double PenSize { get; init => field = Size(value, 2); } = 2;
    public double PencilSize { get; init => field = Size(value, 2); } = 2;
    public double HighlighterSize { get; init => field = Size(value, 16); } = 16;
    public double EraserSize { get; init => field = Size(value, 16); } = 16;
    public bool EraseStrokes { get; init; }
    /// <summary>Colours chosen by hand, newest first, as "RRGGBB,RRGGBB".</summary>
    public string RecentColors { get; init; } = "";

    /// <summary>These preferences with the tools, colours and sizes of others.</summary>
    public InkSettings WithTools(InkSettings o) => this with
    {
        Tool = o.Tool, MouseDraws = o.MouseDraws, PenColor = o.PenColor, PencilColor = o.PencilColor, HighlighterColor = o.HighlighterColor,
        PenSize = o.PenSize, PencilSize = o.PencilSize, HighlighterSize = o.HighlighterSize, EraserSize = o.EraserSize, EraseStrokes = o.EraseStrokes, RecentColors = o.RecentColors,
    };

    private static double Size(double value, double otherwise) => double.IsFinite(value) ? Math.Clamp(value, InkStroke.MinSize, InkStroke.MaxSize) : otherwise;
}
