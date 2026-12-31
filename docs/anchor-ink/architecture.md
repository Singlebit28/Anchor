# Architecture of Anchor Ink

## The choice
Three approaches were compared, with a working prototype in `experiments/InkLab` (real windows, injected touch and pen).

| Approach | For | Against | Verdict |
|---|---|---|---|
| 1. A transparent `InkCanvas` over the text box | Little code | It takes all input or none, has its own undo and selection, and knows nothing about the text below it. Text typed after a drawing runs through it. Ink drifts when text reflows | Rejected |
| 2. A document of text blocks and ink blocks | Text can never run into ink | Ink over text needs a second layer anyway. Every text feature (undo, find, checklists, selection across blocks) would have to be rebuilt | Rejected |
| **3. One page with two layers and anchors** | The text view stays as it was. Ink can be anywhere. Text keeps clear of drawings through paragraph spacing that is worked out, never stored | Ink has to follow its text when that moves | **Chosen** |

## One page, one coordinate system
`InkSurface` is a `ScrollViewer`. Its page holds, from back to front: `PaperLayer`, the unchanged text view (`NoteEditor` or `ChecklistView`), `InkLayer`, `InkMarks` (lasso, frame, eraser), `InkRuler`. Text and ink scroll and zoom together because they are on the same page. All positions are in units of the page, so scrolling, zoom and display scaling cannot change them.

A note in Note mode without ink or paper never creates any of this.

## How ink holds on to text
Every stroke stores its points and an **anchor**: a line of text (by its stable ID), where that line was when the stroke was drawn, and

- for an **annotation**, a character in the line. It is shown shifted by however far that character has moved. Ink beside the text follows only up and down.
- for a **drawing**, "below this line". It also keeps up to 10 units free below itself.

`InkPlacement.Of` decides which it is, from the ink's bounds (thickness included) and the lines of text on screen. `InkDocument.Spaces` works out the space above each line that keeps text clear of drawings. That space is never stored, so erasing, moving, resizing, undo and redo need no special case.

| When | An annotation | A drawing |
|---|---|---|
| Its line wraps differently, or text is added above | moves with its character, keeps its shape | moves with the line above it |
| Its line is edited | stays with the character; if that was deleted, at the place where it was | stays |
| Its line is split or joined | goes to the line that has the character now | stays below |
| Its line is deleted | goes to the end of the line above | goes below the line above |
| Its task is moved | goes with the task | keeps its place between the tasks |
| Its task is hidden | is hidden with it | stays, below the nearest visible task |
| Its line cannot be found any more | stays at its place on the page | the same |
| Its task is ticked or the note is converted | stays | stays |

Ink is never removed by editing text. An annotation is not stretched: after a change of text size or line breaks, a circle around several words may no longer surround all of them.

## Typing below a drawing
Committing a drawing with no text after it arms `_goOnBelow`. The next typed character, Enter or paste then starts a new line at the end (or uses the empty one that is there), and the derived space puts it 10 units below the ink. Clicking or tapping in the text, or moving the caret, disarms it.

## Input
Everything is decided when something touches the page: either the ink takes that pointer until it is lifted, or the text view gets it as if there were no ink.

- WPF repeats each touch as mouse input. If the ink took the touch, those copies are swallowed.
- **Second finger:** a stroke younger than 300 ms or shorter than 24 units is taken back, and the two fingers scroll.
- **Pen and hand:** while the pen is near, and 0.7 s after, touches are ignored. This works without help from the screen; Windows' own palm rejection comes on top.
- **Interrupted touch:** if Windows takes a touch away, what was really drawn is kept; a mere tap is dropped.
- The ink never takes the caret, so drawing does not open the touch keyboard. A tap with the text tool asks for it.

## Drawing on screen
`InkLayer` keeps one visual per stroke, only for strokes near the visible part. A new stroke is one insertion. The stroke being drawn is cut into pieces of 32 points, so only its tail is drawn again. Highlighter strokes of one colour share one opacity, so overlapping them does not get darker, and they lie under the pen strokes. Nothing runs while nothing happens: the only timer moves the page while a pointer that draws is held at its edge.

"Automatic" ink is stored as automatic and drawn in the colour of the text, so it stays readable when the theme changes. Every other colour stays exactly as chosen.

## Undo, saving, memory
- `EditState` has the ink beside the text, so there is one history. Ink is an immutable list that shares what did not change; a step costs a few hundred bytes, not a copy.
- A stroke is stored as a row of its own and never rewritten: a change makes a new stroke with a new ID. Saving compares IDs and writes only the difference, in the same transaction as the text.
- The ink of a closed note is not in memory. It is read when the note opens, and released when the note is closed and everything is saved. `InkDocument.IsLoaded` is false in between, and such a value can be neither edited nor saved over the file.

## Where the code is
| Project | Files |
|---|---|
| Core | `Models/Ink.cs` (strokes, anchors, placement, spaces), `Services/InkCodec.cs`, `Services/PdfWriter.cs`, `UndoHistory`, `Note` |
| Infrastructure | `NotesDatabase` (schema 2), `SqliteNoteStore` |
| Windows | `Display/ColorPicker.cs`, `Display/TouchKeyboard.cs` |
| App | `Controls/InkSurface*.cs`, `InkLayer.cs`, `InkToolbar.cs`, `InkRuler.cs`, `PaperLayer.cs`, `Services/InkExport.cs`; the text views gained `INoteBody` members for positions and spaces |

No dependency was added.
