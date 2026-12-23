using System.Text;
using Anchor.Core.Models;

namespace Anchor.Core.Services;

/// <summary>Turns notes into text. Plain text drops formatting; Markdown keeps bold and italic (underline has no Markdown form).</summary>
public static class NoteExporter
{
    public static string ToText(Note note)
    {
        var body = note.Kind == NoteKind.Checklist
            ? note.Document.Blocks.Select(b => b.Spacer ? "" : $"[{(b.Done ? "x" : " ")}] {b.Text}")
            : note.Document.Blocks.Select(b => b.Text);
        return Compose(note.Title, "", body);
    }

    public static string ToMarkdown(Note note)
    {
        var body = note.Kind == NoteKind.Checklist
            ? note.Document.Blocks.Select(b => b.Spacer ? "" : $"- [{(b.Done ? "x" : " ")}] {Inline(b)}")
            // Two trailing spaces keep a single line break in Markdown.
            : note.Document.Blocks.Select(b => b.IsBlank ? "" : EscapeLineStart(Inline(b)) + "  ");
        return Compose(note.Title, "# ", body);
    }

    /// <summary>A safe, unique file name for a note. <paramref name="taken"/> is updated.</summary>
    public static string FileName(Note note, string extension, ISet<string> taken)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string([.. note.DisplayTitle.Select(c => invalid.Contains(c) || char.IsControl(c) ? '-' : c)]).Trim(' ', '.', '…');
        var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        var reserved = stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]));
        if (name.Length == 0 || reserved) name = "Note " + name;
        name = name.Trim();
        var candidate = name + extension;
        for (var i = 2; !taken.Add(candidate.ToUpperInvariant()); i++) candidate = $"{name} ({i}){extension}";
        return candidate;
    }

    private static string Compose(string title, string titlePrefix, IEnumerable<string> lines)
    {
        var text = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(title)) text.Append(titlePrefix).Append(title.Trim()).Append("\r\n\r\n");
        return text.AppendJoin("\r\n", lines).Append("\r\n").ToString();
    }

    private static string Inline(DocumentBlock block)
    {
        var text = new StringBuilder();
        var position = 0;
        foreach (var run in block.Runs)
        {
            text.Append(Escape(block.Text[position..run.Start]));
            text.Append(Wrap(block.Text[run.Start..run.End], run.Style));
            position = run.End;
        }
        return text.Append(Escape(block.Text[position..])).ToString();
    }

    private static string Wrap(string text, TextStyle style)
    {
        var mark = (style.HasFlag(TextStyle.Bold) ? "**" : "") + (style.HasFlag(TextStyle.Italic) ? "*" : "");
        var core = text.Trim();
        if (mark.Length == 0 || core.Length == 0) return Escape(text);
        // Markdown ignores markers next to spaces, so the spaces stay outside.
        var lead = text[..text.IndexOf(core, StringComparison.Ordinal)];
        return lead + mark + Escape(core) + mark + text[(lead.Length + core.Length)..];
    }

    private static string Escape(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\\' or '*' or '_' or '`' or '[' or ']' or '<' or '>') result.Append('\\');
            result.Append(c);
        }
        return result.ToString();
    }

    private static string EscapeLineStart(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.Length > 0 && trimmed[0] is '#' or '-' or '+') return line.Insert(line.Length - trimmed.Length, "\\");
        var digits = trimmed.TakeWhile(char.IsAsciiDigit).Count();
        return digits > 0 && digits < trimmed.Length && trimmed[digits] is '.' or ')'
            ? line.Insert(line.Length - trimmed.Length + digits, "\\") : line;
    }
}
