using System.IO;
using System.Windows;
using System.Windows.Documents;
using Anchor.Core.Models;

namespace Anchor.App.Controls;

/// <summary>
/// Translates between note blocks and WPF's rich text. Each paragraph carries its block's ID in Tag,
/// which is how a line keeps its identity (and its completion mark) while the user edits around it.
/// </summary>
public static class BlockText
{
    public static Paragraph ToParagraph(DocumentBlock block)
    {
        var p = new Paragraph { Tag = block.Id, Margin = new Thickness(0) };
        Fill(p, block);
        return p;
    }

    public static void Fill(Paragraph p, DocumentBlock block)
    {
        p.Inlines.Clear();
        var position = 0;
        foreach (var run in block.Runs)
        {
            Add(block.Text[position..run.Start], TextStyle.None);
            Add(block.Text[run.Start..run.End], run.Style);
            position = run.End;
        }
        Add(block.Text[position..], TextStyle.None);

        void Add(string text, TextStyle style)
        {
            if (text.Length == 0) return;
            var r = new Run(text);
            if (style.HasFlag(TextStyle.Bold)) r.FontWeight = FontWeights.Bold;
            if (style.HasFlag(TextStyle.Italic)) r.FontStyle = FontStyles.Italic;
            if (style.HasFlag(TextStyle.Underline)) r.TextDecorations = TextDecorations.Underline;
            p.Inlines.Add(r);
        }
    }

    public static void Show(FlowDocument target, NoteDocument document)
    {
        target.Blocks.Clear();
        target.Blocks.AddRange(document.Blocks.Select(ToParagraph).ToList());
    }

    /// <summary>Reads the editor back. Completion comes from the previous version, matched by ID; unchanged blocks are reused.</summary>
    public static NoteDocument Read(FlowDocument source, NoteDocument? previous = null)
    {
        var known = previous?.Blocks.ToDictionary(b => b.Id) ?? [];
        return new NoteDocument(Paragraphs(source.Blocks).SelectMany(Read).Select(b =>
        {
            if (!known.TryGetValue(b.Id, out var old)) return b;
            var same = b with { Done = old.Done, Spacer = old.Spacer };
            return same.Equals(old) ? old : same;
        }));
    }

    /// <summary>
    /// Writes block IDs back to the paragraphs after a read, because splitting a line leaves two paragraphs
    /// with one ID. Returns false if the text on screen no longer matches line for line and must be redrawn.
    /// </summary>
    public static bool Stamp(FlowDocument source, NoteDocument document)
    {
        if (source.Blocks.Count != document.Blocks.Length || source.Blocks.Any(b => b is not Paragraph)) return false;
        var i = 0;
        foreach (var p in source.Blocks)
        {
            var id = document.Blocks[i++].Id;
            if (p.Tag is not Guid old || old != id) p.Tag = id;
        }
        return true;
    }

    /// <summary>A paragraph as blocks. Usually one; a line break inside it (Shift+Enter) starts another.</summary>
    public static IReadOnlyList<DocumentBlock> Read(Paragraph paragraph)
    {
        var id = paragraph.Tag is Guid g ? g : Guid.Empty;
        var result = new List<DocumentBlock>();
        var text = new System.Text.StringBuilder();
        var runs = new List<FormatRun>();
        Visit(paragraph.Inlines, TextStyle.None);
        End();
        return result;

        void End()
        {
            result.Add(new DocumentBlock(id, "").WithText(text.ToString(), runs));
            text.Clear();
            runs.Clear();
        }

        void Visit(InlineCollection inlines, TextStyle outer)
        {
            foreach (var inline in inlines)
            {
                // Underline is not inherited by nested elements, so it is carried down by hand.
                var style = (inline.FontWeight >= FontWeights.SemiBold ? TextStyle.Bold : 0) | (inline.FontStyle != FontStyles.Normal ? TextStyle.Italic : 0)
                    | (outer & TextStyle.Underline) | (inline.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true ? TextStyle.Underline : 0);
                switch (inline)
                {
                    case Run r:
                        var lines = NoteDocument.SplitLines(r.Text);
                        for (var i = 0; i < lines.Length; i++)
                        {
                            if (i > 0) End();
                            runs.Add(new FormatRun(text.Length, lines[i].Length, style));
                            text.Append(lines[i]);
                        }
                        break;
                    case Span s: Visit(s.Inlines, style); break;
                    case LineBreak: End(); break;
                }
            }
        }
    }

    private static IEnumerable<Paragraph> Paragraphs(BlockCollection blocks)
    {
        foreach (var block in blocks)
            switch (block)
            {
                case Paragraph p: yield return p; break;
                case Section s: foreach (var p in Paragraphs(s.Blocks)) yield return p; break;
                case List l: foreach (var p in l.ListItems.SelectMany(i => Paragraphs(i.Blocks))) yield return p; break;
                case Table t: foreach (var p in t.RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells).SelectMany(c => Paragraphs(c.Blocks))) yield return p; break;
            }
    }

    /// <summary>Clipboard content reduced to text with bold, italic and underline. Images, fonts and colours are dropped.</summary>
    public static IReadOnlyList<DocumentBlock>? FromClipboard(IDataObject data)
    {
        var plain = data.GetData(DataFormats.UnicodeText, true) as string;
        if (data.GetDataPresent(DataFormats.Rtf) && data.GetData(DataFormats.Rtf) is string rtf)
        {
            try
            {
                var temp = new FlowDocument();
                using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(rtf));
                new TextRange(temp.ContentStart, temp.ContentEnd).Load(stream, DataFormats.Rtf);
                var blocks = Read(temp).Blocks.ToList();
                if (blocks.Count > 1 && blocks[^1].Text.Length == 0 && plain?.EndsWith('\n') != true) blocks.RemoveAt(blocks.Count - 1);
                // If the rich version lost characters, the plain text is the one to trust.
                if (plain is null || Letters(string.Concat(blocks.Select(b => b.Text))) == Letters(plain)) return blocks;
            }
            catch (Exception) { } // WPF's reader fails in many ways on broken rich text; the plain text below is always usable
        }
        return string.IsNullOrEmpty(plain) ? null : NoteDocument.FromText(plain).Blocks;

        static string Letters(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c) && c != '\u00A0'));
    }

    // ---- Where the text is, for handwriting ----

    /// <summary>
    /// Gives every paragraph an ID of its own at once. Enter leaves two paragraphs with one ID; as in <see cref="NoteDocument"/>, the first
    /// piece with text keeps it.
    /// </summary>
    public static void Separate(FlowDocument source)
    {
        var owners = new Dictionary<Guid, Paragraph>();
        foreach (var p in source.Blocks.OfType<Paragraph>())
        {
            if (p.Tag is not Guid id || id == Guid.Empty) { p.Tag = Guid.NewGuid(); continue; }
            if (owners.TryAdd(id, p)) continue;
            if (IsBlank(owners[id]) && !IsBlank(p)) { owners[id].Tag = Guid.NewGuid(); owners[id] = p; } else p.Tag = Guid.NewGuid();
        }
    }

    public static bool IsBlank(Paragraph p) => p.Inlines.All(i => i is Run r && string.IsNullOrWhiteSpace(r.Text));

    /// <summary>The lines of a paragraph as they are wrapped now, in the units of the text box it is in.</summary>
    public static IEnumerable<TextRow> Rows(Paragraph p, Guid id)
    {
        for (var start = p.ContentStart.GetInsertionPosition(LogicalDirection.Forward); start is not null;)
        {
            var next = start.GetLineStartPosition(1, out var moved);
            if (moved == 0 || next is null || next.CompareTo(p.ContentEnd) >= 0) next = null;
            var (left, right) = (start.GetCharacterRect(LogicalDirection.Forward), (next ?? p.ContentEnd).GetCharacterRect(LogicalDirection.Backward));
            yield return new(id, left.Top, left.Bottom, left.Left, right.Right);
            start = next;
        }
    }

    // ---- Caret positions as text offsets ----

    public static int OffsetIn(Paragraph p, TextPointer pointer) => new TextRange(p.ContentStart, pointer).Text.Length;

    public static TextPointer PointerAt(Paragraph p, int offset)
    {
        var at = p.ContentStart;
        for (var next = at; next is not null && next.CompareTo(p.ContentEnd) < 0; next = next.GetNextContextPosition(LogicalDirection.Forward))
        {
            if (next.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text) continue;
            var length = next.GetTextRunLength(LogicalDirection.Forward);
            if (offset <= length) return next.GetPositionAtOffset(offset)!;
            offset -= length;
            at = next.GetPositionAtOffset(length)!;
        }
        return at.GetInsertionPosition(LogicalDirection.Backward);
    }
}
