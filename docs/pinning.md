# Pinning

The first evidence comes from `experiments/PinLab`; the finished code repeats it in `tests/Anchor.Windows.Tests`. Both ran 2026-12-23 on Windows 11 build 26300, one 1920×1200 display at 125%.

## Concepts in one minute
- **HWND**: a number Windows uses to name a window. It is only valid while the window lives and can later be reused for a different window, so Anchor never saves one.
- **Z-order**: the front-to-back stack of windows. Pinning is mostly about choosing a place in that stack.
- **WinEvents**: Windows can call us when another window moves, minimizes, closes or gains focus. We react to events instead of polling. We use *out-of-context* hooks, so none of our code is loaded into the other app.

## Selected approach
Every note is an ordinary, independent top-level window. It is never made a child of, or owned by, a foreign window.

| Mode | How |
|---|---|
| Desktop | Tool window, no minimize/maximize box, placed with `HWND_BOTTOM`. While pinned, `WM_WINDOWPOSCHANGING` adds `SWP_NOZORDER` to every change we did not make, so clicking to edit does not raise it. |
| Window | Placed directly above its target with `SetWindowPos(note, GW_HWNDPREV(target), SWP_NOACTIVATE)`. Re-seated on target move/size, when the target changes its own place in the stack, and on any foreground change. Hidden on minimize, shown on restore. |
| Always on top | `HWND_TOPMOST`. |
| Floating | Normal window. |

Every transition goes through one *detach to floating* step (release hooks, restore styles, clear topmost), then applies the new mode.

### When the user asks for a note
Choosing a window to pin to, **Bring to front**, a new note, the tray icon, **Show open notes** and starting Anchor again put notes in front (`NotePin.BringToFront`).

- The note is made topmost and ordinary again in the same step, because Windows ignores a plain "to the top" from a program that is not in front. It never stays topmost.
- The window it is pinned to is placed right behind it. If that window is minimized it is restored first, but not by the actions that show all notes. If none of the notes can be seen, the tray icon and **Show open notes** open the list of notes.
- A desktop note uses the same lift as Show Desktop below: it returns to the bottom when a window of another program comes to the front.

### Show Desktop (Win+D)
Windows offers no documented exemption. Per Raymond Chen, Show Desktop minimizes windows that have a minimize box, then raises the desktop above the rest. Notes have no minimize box. When the desktop host (`Progman`/`WorkerW`) becomes foreground **and is actually above the note**, the note is lifted to just above it; when another app comes forward, it returns to the bottom. The z-order check matters: without it, a plain click on the desktop would lift notes over other apps.

The lift and drop were tested against a stand-in window. **The real Win+D is not yet verified**; it has to be checked by hand (MV-1 in [testing.md](testing.md)).

## Rejected
| Candidate | Evidence | Verdict |
|---|---|---|
| `SetParent` into another process's window | When the parent process crashed, the note's HWND was destroyed with it | Rejected: an Explorer crash would destroy live notes |
| Cross-process owner (`GWLP_HWNDPARENT`) | Note survived owner crash and hang in the lab. Community reports say a Progman-owned window is still hidden by Win+D on Windows 11 and gains a taskbar entry | Not needed: the unowned approach passed every test, without coupling the two windows |
| `WorkerW` / `0x052C` trick | On this build `WorkerW` is a *child* of `Progman`, not the older top-level layout | Rejected: undocumented and has already changed |
| Global topmost for window pins | Covers unrelated apps | Rejected: a pinned note must not get in the way of other programs |
| Polling | | Rejected: costs CPU all the time, and events were delivered in 0 ms median, 16 ms max (clock resolution is about 16 ms) |

## Findings that shape the code
- Maximizing raises a target **without** a foreground event, so re-seating must also happen on location changes.
- When a drag ends, Windows raises the dragged window once more, after its last location change. Notes are re-seated on `EVENT_SYSTEM_MOVESIZEEND` too.
- Chrome and Edge raise their window on a click even when it is already in front, so there is **no** foreground event; File Explorer does it for its title bar and toolbar. Windows announces every such raise with `EVENT_OBJECT_REORDER` on the desktop window (object `OBJID_CLIENT`, not a whole window). The event comes from the thread that raised the window, so a hook limited to the target's thread receives it and Anchor's own re-seating does not trigger it. Mouse-capture events are no substitute: a File Explorer toolbar click has none.
- A maximized window's rectangle overhangs the screen (`-9,-9`); use `DWMWA_EXTENDED_FRAME_BOUNDS` for the visible frame.
- WPF removes `WS_EX_LAYERED`. A `WM_STYLECHANGING` hook that puts it back gives uniform transparency. Pixel-checked: 200/255 white over red read `C8C8FF`. `AllowsTransparency` is not used: in one indicative run it took more private memory (157 vs 121 MB for five 700×700 windows).
- In normal use, `HWND_BOTTOM` placed a note just above the shell (one build, one session). Show Desktop deliberately breaks this order; see above.

- After a foreground change, Windows and the target app may still be reordering windows. One immediate placement can lose that race, so a placement is checked again after 60, 200 and 500 ms, and then never until the next event.

## Fallback
Nothing depends on being embedded in Explorer, so an Explorer crash cannot take a note down. If a desktop placement call fails, the note stays an ordinary visible, editable window and shows a status message. `TaskbarCreated` (broadcast when Explorer restarts) triggers re-placement and tray re-creation.

## Known limits
- Shell z-order behaviour is undocumented and may change between Windows builds.
- Events from elevated apps are not delivered to a normal process, so elevated windows are not offered as targets.
