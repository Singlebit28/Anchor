namespace Anchor.Core.Pinning;

/// <summary>Decides z-order for all notes attached to one target, so several notes never fight for the same place.</summary>
public static class AttachmentStack
{
    /// <summary>
    /// Given every top-level window from front to back, says whether the notes already sit together
    /// directly above their target. If so, nothing needs to move.
    /// </summary>
    public static bool IsSeated(IReadOnlyList<nint> frontToBack, nint target, IReadOnlySet<nint> notes)
    {
        var t = -1;
        for (var i = 0; i < frontToBack.Count; i++) if (frontToBack[i] == target) { t = i; break; }
        if (t < 0) return true;
        var above = 0;
        while (t - 1 - above >= 0 && notes.Contains(frontToBack[t - 1 - above])) above++;
        return above == notes.Count;
    }

    /// <summary>The notes in their present front-to-back order, so re-seating keeps the one the user last used in front.</summary>
    public static IReadOnlyList<nint> Order(IReadOnlyList<nint> frontToBack, IReadOnlySet<nint> notes) =>
        [.. frontToBack.Where(notes.Contains)];
}
