using System.Collections.Immutable;

namespace Anchor.Core.Models;

[Flags]
public enum TextStyle { None = 0, Bold = 1, Italic = 2, Underline = 4 }

/// <summary>A styled stretch of a block's text, in UTF-16 characters.</summary>
public readonly record struct FormatRun(int Start, int Length, TextStyle Style)
{
    public int End => Start + Length;
}

/// <summary>
/// One logical line of a note, which is also one task in checklist mode.
/// The ID stays the same for the block's whole life, so tasks are never matched by their text.
/// </summary>
/// <param name="Spacer">A blank line kept for note mode and hidden in checklist mode.</param>
public sealed record DocumentBlock(Guid Id, string Text, bool Done = false, bool Spacer = false)
{
    public ImmutableArray<FormatRun> Runs { get; init; } = [];

    public bool IsBlank => string.IsNullOrWhiteSpace(Text);

    public static DocumentBlock New(string text = "") => new(Guid.NewGuid(), text);

    public DocumentBlock WithText(string text, IEnumerable<FormatRun> runs) =>
        this with { Text = text, Runs = Normalize(runs, text.Length) };

    /// <summary>The part of this block between two offsets, keeping ID and formatting.</summary>
    public DocumentBlock Slice(int start, int end) => WithText(
        Text[start..end],
        Runs.Select(r => (From: Math.Max(r.Start, start), To: Math.Min(r.End, end), r.Style))
            .Where(r => r.To > r.From)
            .Select(r => new FormatRun(r.From - start, r.To - r.From, r.Style)));

    /// <summary>Appends another block's text and formatting. This block's ID and state win.</summary>
    public DocumentBlock Append(DocumentBlock other) => WithText(
        Text + other.Text,
        Runs.Concat(other.Runs.Select(r => r with { Start = r.Start + Text.Length })));

    /// <summary>Sorts runs, clips them to the text and merges neighbours, so equal formatting compares equal.</summary>
    public static ImmutableArray<FormatRun> Normalize(IEnumerable<FormatRun> runs, int length)
    {
        var result = ImmutableArray.CreateBuilder<FormatRun>();
        foreach (var run in runs.OrderBy(r => r.Start))
        {
            var start = Math.Max(run.Start, result.Count > 0 ? result[^1].End : 0);
            var end = Math.Min(run.End, length);
            if (run.Style == TextStyle.None || end <= start) continue;
            if (result.Count > 0 && result[^1].End == start && result[^1].Style == run.Style)
                result[^1] = result[^1] with { Length = end - result[^1].Start };
            else
                result.Add(new FormatRun(start, end - start, run.Style));
        }
        return result.ToImmutable();
    }

    // ImmutableArray compares by reference, so record equality needs help to compare formatting by value.
    public bool Equals(DocumentBlock? other) =>
        other is not null && Id == other.Id && Done == other.Done && Spacer == other.Spacer
        && Text == other.Text && Runs.AsSpan().SequenceEqual(other.Runs.AsSpan());

    public override int GetHashCode() => HashCode.Combine(Id, Text, Done, Spacer);
}
