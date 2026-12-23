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
}
