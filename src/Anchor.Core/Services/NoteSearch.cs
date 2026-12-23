using Anchor.Core.Models;

namespace Anchor.Core.Services;

public readonly record struct TextMatch(Guid BlockId, int Start, int Length);

public static class NoteSearch
{
    /// <summary>Every place a phrase occurs, ignoring case. Hidden completed tasks can be skipped.</summary>
    public static IReadOnlyList<TextMatch> Find(IEnumerable<DocumentBlock> blocks, string query)
    {
        var matches = new List<TextMatch>();
        if (query.Length == 0) return matches;
        foreach (var b in blocks)
            for (var i = b.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase); i >= 0; i = b.Text.IndexOf(query, i + query.Length, StringComparison.OrdinalIgnoreCase))
                matches.Add(new TextMatch(b.Id, i, query.Length));
        return matches;
    }
}
