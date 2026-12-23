using Anchor.Core.Models;

namespace Anchor.Core.Pinning;

/// <summary>What a pin mode does to a real window. Implemented with Win32, and by a fake in tests.</summary>
public interface IPinDriver
{
    /// <summary>Releases hooks and special styles, leaving an ordinary floating window. Must be safe to call twice.</summary>
    void ResetToFloating();
    /// <summary>Applies a mode to an ordinary window. Returns a reason if it is impossible.</summary>
    string? TryApply(PinMode mode, nint target);
}

public sealed record PinResult(PinMode Mode, string? Problem)
{
    public bool Ok => Problem is null;
}

/// <summary>
/// One note's pin mode. Every change passes through Floating, so hooks and styles from the old mode
/// are always gone before the new mode starts, and a failure always lands in a safe state.
/// </summary>
public sealed class PinStateMachine(IPinDriver driver)
{
    public PinMode Mode { get; private set; } = PinMode.Floating;
    public nint Target { get; private set; }

    public PinResult Change(PinMode mode, nint target = 0)
    {
        if (mode == PinMode.Window && target == 0) return new PinResult(Mode, "Choose a window to pin to.");
        if (mode == Mode && target == Target) return new PinResult(Mode, null);

        Detach();
        if (mode == PinMode.Floating) return new PinResult(Mode, null);

        string? problem;
        try { problem = driver.TryApply(mode, target); }
        catch (Exception e) { problem = e.Message; }
        if (problem is not null)
        {
            driver.ResetToFloating();
            return new PinResult(Mode, problem);
        }
        Mode = mode;
        Target = mode == PinMode.Window ? target : 0;
        return new PinResult(Mode, null);
    }

    /// <summary>Back to floating: used for unpinning, for a closed target and at shutdown.</summary>
    public void Detach()
    {
        driver.ResetToFloating();
        Mode = PinMode.Floating;
        Target = 0;
    }
}
