# Known limitations of Anchor Ink

## Needs a person
No real finger, pen or hand has touched this feature yet. Automated tests use touch and pen input that Windows simulates; that shows Anchor handles what Windows reports, not how writing feels or how a real palm behaves. The list is in [testing.md](testing.md).

## By design, for now
- **Annotations are not stretched.** After a change of text size or line breaks, a mark stays with its first character but may no longer cover the same words.
- **Two fingers move the page directly**; it does not glide on after they lift.
- **The live stroke is drawn on the UI thread**, not by WPF's separate ink thread. The ink thread (`DynamicRenderer`) was not tried, because the ruler, the straight line and the shared highlighter opacity need the points first. If the PC is very busy, ink can lag behind the pen.
- **PDF pages are pictures.** Text in them cannot be searched or copied. A real text PDF would need a library.
- **Pictures, PDF and copied ink use the theme that is on now.** "Automatic" ink is white in a picture made in the dark theme.
- **Tools, colours and sizes are shared by all notes.** Input mode and paper belong to each note.
- **No handwriting recognition**, so search does not find handwritten words.
- **While ink is selected**, Ctrl+C, X, D and Delete mean the ink. Esc lets go of it.
- **After any touch, WPF ignores the mouse for about half a second**, in every kind of note. That was so before.
- **Undo ends when a note is closed**, as before.
- **Zoom is not remembered** when a note is closed.

## Not checked
Input methods for Chinese, Japanese and Korean while going on below a drawing; high contrast by eye; scaling other than 125%; a second monitor.
