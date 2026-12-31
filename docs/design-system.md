# Design system

Quiet, native, and mostly writing area. Colours are in `Themes/Light.xaml`, `Dark.xaml` and `HighContrast.xaml` under the same names; shapes, type and controls are in `Themes/Controls.xaml`. Views use names only, never a colour value.

## Colours

| Name | Light | Dark | Used for |
|---|---|---|---|
| Background | `#F8F8F6` | `#191A1C` | Notes list, settings |
| Surface | `#FFFFFF` | `#222326` | Notes, menus, dialogs |
| TextPrimary | `#242424` | `#F1F1F1` | Text |
| TextSecondary | see file | `#A8A8A8` | Hints, dates, icons at rest |
| Line | `#E5E5E3` | `#343538` | Hairlines |
| Accent | `#526C61` | `#91B3A4` | The active thing: ticked, pinned, selected tab, main button |
| Danger | see file | `#EE9C8F` | Errors and permanent deletion only |

Seven note colours (Plain, Sand, Rose, Sage, Sky, Lavender, Graphite) each have a light and a dark version, so a note keeps its character when the theme changes. Menus and the notes list use the stronger `Mark.*` tones, because the real fills are too alike as small dots.

The accent is Anchor's own, not the Windows accent. `ThemeService.UseOwnAccent` redirects the few Windows control brushes that would otherwise show it. High contrast uses only system colours.

## Type
Segoe UI Variable Text, falling back to Segoe UI. 12 for captions, 14 for text, 16 for headings. The editor goes from 10 to 32. Icons are Segoe Fluent Icons.

## Space and shape
Multiples of 4. Corners: 4 for controls, 6 for panels and menus. The only shadow is under menus.

## Behaviour
- **At rest** a note shows a title, three icons, and two more in the footer. Formatting buttons appear only while text is selected. Drag handles and remove buttons appear only on the row under the mouse.
- **Drawing tools** appear only in Notepad and Both, on a row of their own below the text, 32 units high. They never cover the note.
- **Hover** adds a faint fill, **pressed** a stronger one, **keyboard focus** a 2-unit accent ring.
- **Motion** is one 120 ms fade for notices, and none when Windows or the user turns animations off.
- **Messages** say what happened and what to do next, in a bar inside the note they concern.
- **Irreversible actions** put Cancel on the Enter key and name the thing being deleted.

## Accessibility
- Every control has a name for screen readers; tasks are read by their text.
- Everything works from the keyboard. Reordering has Alt+Up and Alt+Down beside dragging.
- State is never shown by colour alone: a pinned note changes icon and tooltip, a finished task is struck through as well as dimmed.
