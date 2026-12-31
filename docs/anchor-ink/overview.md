# Anchor Ink

Handwriting and drawing inside ordinary Anchor notes. Each note has its own **input mode**, chosen in **⋯ → Input mode**:

| Mode | Keyboard | Finger | Pen | Mouse |
|---|---|---|---|---|
| **Note** (default, as before) | types | selects and scrolls | as a finger | places the caret, selects |
| **Notepad** | shortcuts only; the text cannot be changed | draws | draws | draws |
| **Both** | types | draws | draws | places the caret, selects; draws after the pen was chosen with the mouse, after drawing with it in Notepad, with **Draw with the mouse**, or while the eraser, lasso, line or hand is chosen |

In both drawing modes two fingers scroll. Switching never changes or removes anything: text stays text, ink stays ink. In Note mode existing ink is shown but cannot be touched.

## Drawing and typing in one note
- **Below the text** ink is a *drawing*. Typing after it goes on just below it, without blank lines.
- **On the text** ink is an *annotation* (a circle, an underline, a highlight). It moves nothing, and typing goes on where it was.
- **A click in the text** always wins: typing goes where the caret was put.

## Tools
Pen, pencil, highlighter, eraser (parts or whole strokes, and the other end of a pen), lasso (move, resize, copy, duplicate, delete), straight line, ruler, hand, text tool for touch, colours, sizes, undo and redo, five kinds of paper, zoom. What does not fit in a small window is in the **⋯** at the end of the toolbar.

## More
[architecture](architecture.md) · [data format](data-format.md) · [testing](testing.md) · [performance](performance.md) · [known limitations](known-limitations.md) · [progress](progress.md) · [plan](implementation-plan.md)
