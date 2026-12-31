# Testing

Result words: Passed, Failed, Blocked, Untested, Requires Manual Verification. A successful build is never counted as native verification.

## How to run
- `.\scripts\test.ps1` runs everything automatic. The window tests open small windows of their own for about a minute; do not use the mouse meanwhile.
- Real apps: set `ANCHOR_REAL_APPS=1`. It opens and closes its own Chrome, Edge, VS Code and File Explorer windows.
- Measurements: publish, then set `ANCHOR_PERF=1` and `ANCHOR_EXE` to the published program, and run the tests in Release.
- `.\scripts\test-installer.ps1` installs, upgrades and uninstalls the real setup. It refuses to run where Anchor or Stickly, or the notes of either, already exist.

## Automated results (2026-12-23, version 1.0.0, Windows 11 build 26300, one display at 125%)

| Suite | Covers | Result |
|---|---|---|
| Unit, 49 | Documents, conversion round trips, undo, save order, export, search, placement, pin transitions | Passed |
| Integration, 19 | Database, migrations, backup, restore, damage, backups that cannot be read back, unusual files, notes from Stickly | Passed |
| Windows, 52 | Pinning, the real screens in both themes, real mouse drags, whole-program runs | Passed |
| The published program, 17 | Notes from portable Stickly, crash recovery, sign-out, second launch, tray, restore, export, damaged file, portable copy, read-only folder, screen-reader toggles | Passed |
| Installer, 17 | Silent and with its windows: install without administrator rights or .NET, refuse to uninstall while running, upgrade over a running copy, start at sign-in, desktop shortcut, launch at the end, uninstall, notes kept or deleted as answered | Passed under the old name, Stickly. Blocked under the name Anchor: the script refuses to run where an installed copy or its notes already exist |

### Renaming from Stickly (2026-12-23)
Same test counts before and after, plus 5 new tests. The real-app and measurement results on this page were taken under the old name and not repeated. The feature check was repeated on 2026-12-23, after the fixes below.

| Check | Result |
|---|---|
| Notes, settings and backups come over, also from a `-wal` left by a crash; originals unchanged; not repeated; a damaged file is recognised and can be repaired from the copied backup | Passed |
| The published `Stickly.exe`, killed after typing, then `Anchor.exe` on the same folder; neither opens a folder the other has open | Passed |
| Portable copy with `SticklyData`; Anchor waits while Stickly runs | Passed |
| Setup over Stickly: same folder, old files and shortcuts gone, one uninstall entry, start at sign-in moved with its Task Manager state; uninstall answered No keeps and Yes deletes both data folders; a new install uses the new folder | Passed, 13 checks with stand-in names, another AppId and dummy program files |
| Another program that is also called Stickly keeps its start entry and its data folder; our own are still moved and deleted | Passed, 5 checks with stand-in names and another AppId |
| Setup shows the whole terms of use and keeps Next off until they are accepted; install with a desktop shortcut and uninstall through the windows | Passed with a stand-in program, stand-in names and another AppId |
| Real Anchor setup over a real, running Stickly, and the first start on `%LocalAppData%\Stickly` | Requires Manual Verification (MV-7) |

### Note behind its window after a drag (2026-12-24, after 1.0.1)

| Check | Result |
|---|---|
| `Notes_stay_in_front_when_a_drag_of_their_target_ends` (real mouse, two notes, three drags) without the fix | Failed 4 of 4, on the first drag |
| The same test with the fix | Passed 4 of 4 alone, and in the full run |
| Debug build, note pinned to a Microsoft Edge window, four drags, checked for 2 s after each | Passed |
| All tests, Debug: unit 49, integration 19, Windows 53 (17 opt-in checks skipped) | Passed |
| Published program with the fix, 2026-12-29 | Passed, in a release build made for the audit; the files in `release\` have not been rebuilt |

One early run, before the fix, stopped with "the window did not move" instead. It did not happen again in the 9 runs after it; cause not known.

### Note behind its window after a click (2026-12-30, after 1.0.3)
Reported by the user with Chrome. The window raised itself on a click without a foreground event. Cause and signal: docs/pinning.md, "Findings that shape the code".

| Check | Result |
|---|---|
| `Notes_stay_in_front_when_their_target_raises_itself` (two notes, three raises) without the fix / with it | Failed / Passed |
| Real app test, now with three real clicks inside the window: Chrome and Edge without the fix | Failed |
| The same with the fix: Chrome, Edge, VS Code, File Explorer | Passed |
| One-off probe, real clicks on page, title bar and toolbar in the same four apps: order right one second after each click | Passed; middle click in Chrome and Edge and right click in Edge Untested (a menu covered the spot) |
| Full run, debug build: unit 50, integration 32, Windows 60 (17 opt-in tests skipped, the four real app tests among them; those were run separately) | Passed |
| `Anchor.exe` from the finished files, a note pinned to Chrome through the menu and the window list, five real clicks in the page (one-off script) | 1.0.4: Passed 5 of 5. 1.0.3: note behind Chrome from the second click on |

### Release files 1.0.4 (2026-12-30)

| Check | Result |
|---|---|
| Release build: unit 50, integration 32, Windows 64 with the four real apps, 16 opt-in tests skipped | Passed |
| Whole-program tests and all feature checks with `Anchor.exe` from the finished ZIP | Passed: 34 tests, 124 feature checks without a failure |
| ZIP and Store package hold exactly the built program; checksums match; no debug files, notes or user folder path; Store identity and version 1.0.4.0 | Passed |
| Microsoft Defender on setup, ZIP and Store package | Found nothing |
| Running setup 1.0.4: first install, upgrade, uninstall | Untested: `test-installer.ps1` refuses on a PC with Anchor. Only the version number in `installer\Anchor.iss` changed since 1.0.3 |
| Store package installed, and Microsoft's certification | Requires Manual Verification (MV-8) |

### Microsoft Store package (2026-12-29, version 1.0.3)

| Check | Result |
|---|---|
| Unit 50, integration 32 (new: the Store version copies an installed Anchor's notes, also from a `-wal`, and leaves them unchanged) | Passed |
| All window tests, Debug: 59, 17 opt-in checks skipped (new: manifest and code use the same names) | Passed |
| Whole-program tests with the published 1.0.3 files that are in the package | Passed: 21, 3 opt-in checks skipped |
| Inside `Anchor-Store-1.0.3.msix`: identity as in Partner Center, version 1.0.3.0, no other package needed, no portable marker | Passed |
| Everything that needs the package installed, and Microsoft's certification | Requires Manual Verification (MV-8) |

### Second security audit (2026-12-29, after 1.0.1)
Results for every requested scenario: [security/REGRESSION_TEST_REPORT.md](security/REGRESSION_TEST_REPORT.md). Before and after: [security/PERFORMANCE_AUDIT.md](security/PERFORMANCE_AUDIT.md).

| Check | Result |
|---|---|
| Unit 50, integration 31 | Passed |
| Changed uninstaller with stand-in names, three cases | Passed |
| Running program, 12 samples: no connection or open port | Passed |
| Release files 1.0.2 of 2026-12-29: unit 50, integration 31; the ZIP holds exactly the built program; Defender found nothing | Passed |
| Window tests with the program from the finished 1.0.2 ZIP, with real apps and feature checks | 75 of 76 passed. `The_mouse_moves_resizes_and_reorders_and_a_lock_stops_the_first_two` stopped because another window lay in front; it then passed 5 of 5 times alone and with its group of 24. Feature checks: 123 passed, 1 failed, the known one about notes that stay in memory |
| Setup 1.0.2 over an installed 1.0.1, 2026-12-29, run by the user | Passed: the installed files are identical to the build, there is one entry in Installed apps, both shortcuts point to it, all 13 notes loaded and the log has no errors |
| Restoring one of the user's own backups in the portable 1.0.2 | Passed, reported by the user |
| Setup 1.0.2: first install on a PC without Anchor, uninstall | Untested |
| Anchor really started as administrator while a second copy starts | Requires Manual Verification |

### Checklist layout (2026-12-23)
Checkboxes were too large, too low and too far from the text: the row template's `TaskCheck` style never applied, because `ToggleBox` sets its own style in code, which wins inside a template.

| Check | Result |
|---|---|
| `Checkboxes_fit_the_text_at_every_size_and_scaling`: text size 10, 14, 16, 24, 32; converted, added, ticked and wrapped tasks; to text and back; resized; closed and opened again | Passed; failed before the fix |
| The same at 100 and 150% | Passed for layout and rounding only, simulated inside WPF; real display scaling Requires Manual Verification (MV-4) |
| Light and dark, italic and bold tasks, Settings unchanged | Passed, by eye at 125% |
| Real clicks: tick, untick, remove, undo, add, reorder (`C_Checklist` in `FeatureChecks`) | Passed |
| Version 1.0.1, release build of 2026-12-24: unit, integration and Windows tests, with the whole-program tests and all 14 opt-in feature checks on the published `Anchor.exe` | Passed, 124 feature checks without a failure |
| Setup 1.0.1 over an installed 1.0.0, 2026-12-24 | Passed, by the user: version 1.0.1 is installed and running, and checklists look right. A first install on a PC without Anchor is Untested |
| Focus ring around a checkbox (Shift+Tab from a task's text) | Requires Manual Verification: simulated keys do not make WPF show it |

At text size 10 to 12 the remove button makes one-line rows up to 4 units taller than their text needs.

`The_mouse_moves_resizes_and_reorders_and_a_lock_stops_the_first_two` and `Notes_yield_to_other_apps_and_clicking_one_brings_its_target_along` failed in one full run and once each in the next three repeats, then passed 6 times in a row and in a full run. Both use the real mouse, and the drag ended at the wrong place, so somebody using the mouse is likely but not proven.

### Windows matrix

| Check | Result |
|---|---|
| Chrome, Edge, VS Code, File Explorer: two windows each with its own note; move, minimize, restore, cover, close | Passed |
| Several notes on one window; notes in all modes at once | Passed |
| Target maximized, hidden, hung, crashed | Passed (test windows) |
| Desktop note stays low while edited, and survives a raised desktop | Passed (stand-in, not the real Win+D) |
| Taskbar-restarted message brings the tray icon back | Passed (message sent to Anchor only, not a real Explorer restart) |
| Global shortcut | Passed for the message Windows sends; pressing the real keys is untested |
| Export, manual backup and restore through the Windows file dialogs | Passed |
| Light and dark appearance | Passed, by eye |
| High contrast | Every colour resolves to a Windows system colour; appearance Requires Manual Verification |
| Real Win+D, Explorer restart, second monitor, other scaling, sleep, Windows restart, Alt+Tab list | Requires Manual Verification (MV-1 to MV-5) |

## Anchor Ink (2026-12-31, version 1.1.0)
Results, what is simulated, and the manual list INK-1 to INK-12: [anchor-ink/testing.md](anchor-ink/testing.md). Measurements: [anchor-ink/performance.md](anchor-ink/performance.md). Real touch, pen and palm: **Requires Manual Verification.**

`ANCHOR_OLD_EXE` points one more test at a published 1.0.x: it makes notes with it, upgrades them, and checks that the old program refuses the new file.

### Store package 1.1.0 (2026-12-31, built from commit f0344b5)

| Check | Result |
|---|---|
| Unit 78, database and files 49 | Passed |
| All window tests with the program in the package, with Chrome, Edge, VS Code and File Explorer, 20 opt-in tests skipped | 102 passed, 2 failed in the full run: a mouse drag that reorders a checklist, and a test that could not get the focus |
| Those two tests again | Passed 8 of 8, twice of these with the whole `AppTests` group. Taken for interference on the shared desktop; not proven |
| `Anchor-Store-1.1.0.msix` holds exactly the built program; identity as in Partner Center, version 1.1.0.0; no debug files, notes or user folder path | Passed |
| Microsoft Defender on the package | Found nothing |
| Package installed, and Microsoft's certification | Requires Manual Verification (MV-8) |

## Measurements (published build, same PC)

| | Target | 1 note | 10 notes | 25 notes | 1 open, 100 stored | 1 note of 5000 lines |
|---|---|---|---|---|---|---|
| Start, slowest of 3 | 2 s | 0.74 s | 1.31 s | **2.27 s** | 0.79 s | 0.78 s |
| Working set | 50 MB (one note) | **96 MB** | 127 MB | 182 MB | 102 MB | 133 MB |
| Private memory | | 32 MB | 60 MB | 105 MB | 36 MB | 63 MB |
| Idle CPU | below 1 % | 0.00 % | 0.00 % | 0.00 % | 0.00 % | 0.00 % |
| Handles | | 569 | 660 | 812 | 569 | 570 |

| | Target | 12 lines | 5000 lines |
|---|---|---|---|
| New note | 200 ms | median 63–73 ms, worst 92 ms. The first after start took 78 and 310 ms | |
| Stored after typing stops | 1 s | 0.76–0.81 s | 0.83–0.89 s |
| Handling one keystroke | | 19–52 ms | 77–104 ms |
| Switch to checklist | | 83 ms | 217 ms |

**Performance check (2026-12-23, after the fixes)**
Ten open notes changed neither the total CPU nor the GPU load of the PC beyond the noise. Idle: no disk writes, about one wake-up a second. A note followed its moving target 2 ms behind (median), and following it writes nothing to disk.

| Published build | Before | After |
|---|---|---|
| CPU time, start and 10 s of typing | 4.4 s | 2.4 s |
| Working set after that | 134 MB | 119 MB |
| Work on each app switch with a desktop note, done up to 4 times | 0.31 ms, 210 KB | 0.10 ms, 24 KB |
| Closed checklists still in memory after a full collection | 101 of 101 | 2 of 301 |
| Start with 25 open notes | 1.87–1.94 s | 1.76–1.78 s |

The real-app tests and the published-program tests passed again. 68 pictures of the screens match the old build, apart from the test folder's name in two.

### Network (2026-12-23)
While the whole-program tests started the published program, its connections and loaded files were listed about every second: 17 starts, 80 samples, no TCP or UDP endpoint. Windows' socket library (`ws2_32.dll`) was not in any list. `wininet.dll` and four .NET files (`System.Net.Primitives`, `.Requests`, `.WebClient`, `.WebHeaderCollection`) were loaded; Anchor's source uses no network function of theirs, so WPF probably loads them. This is a short observation, not a proof.

**Missed targets**
- **Memory.** 96 MB against 50 MB, most of it shared pages of the .NET runtime and WPF; Anchor's own private part is 32 MB. Software drawing already halved that (decision D7). Going much lower would mean leaving WPF.
- **Starting with 25 open notes** is close to the limit: 2.27 s in the table above, 1.8 to 1.9 s when measured again later that day. Each window is created in turn.
- **The very first new note** after start can take about 0.3 s while .NET compiles the code.

Not measured: memory over many hours. Repeated pin and unpin cycles left no extra handles.

## M0 lab results (2026-12-23, Windows 11 build 26300, one display at 125%)
Targets were test windows created by the lab, not yet real applications.

| Check | Result |
|---|---|
| Unowned note survives target crash; stays movable while target hangs | Passed |
| `SetParent` note survives parent crash | Failed (approach rejected) |
| Desktop layer: above shell, below apps, focusable without rising | Passed |
| Lift above a raised window and drop back (stand-in for Show Desktop) | Passed |
| Attach: follow move/resize, minimize, restore, maximize, close | Passed |
| Another window covers the note; returning restores it | Passed |
| Uniform transparency | Passed |
| Editor block IDs through Enter, join, delete, paste | Passed, with rules in [architecture.md](architecture.md) |
| Real Win+D | Requires Manual Verification (MV-1) |
| Explorer restart | Requires Manual Verification (MV-2) |
| Second monitor, other scaling, sleep/resume | Requires Manual Verification (MV-3 to MV-5) |

## Feature check (2026-12-23)

`FeatureChecks` and three tests in `ProcessTests` (marked "(program)" in the report, run on the published exe) use the app with real mouse and key input and note what fails. They are skipped unless `ANCHOR_FEATURES` names a report file; a failure is written there and does not fail the test run. F1 to F11 were found this way and all are fixed. F1 to F5 and F7 to F11 failed in the run just before the fixes and passed in the run after them; `AppTests` now covers them in every test run, except the tray icon and the second start, which only the "(program)" checks cover. Those send the tray icon's message; a click on the real icon still has to be tried by hand.

One line still fails, and did so equally before the fixes: of 20 notes switched to a checklist and back, 3 to 6 are still in memory a few seconds after closing. The cause is not known. Over 240 ordinary notes, 2 or 3 stay and memory does not grow.

| # | Result | What happens |
|---|---|---|
| F1 | Fixed 2026-12-23 | Pinning to a window that is behind another one sent the note behind too, while it kept the keyboard |
| F2 | Fixed 2026-12-23 | A tray icon click, "Show open notes" and starting Anchor again left covered notes covered |
| F3 | Fixed 2026-12-23 | "Bring to front" did nothing for a covered desktop note, or for a note whose window is minimized |
| F4 | Fixed 2026-12-23 | Pinning to a minimized window hid the note at once, without a message |
| F5 | Fixed 2026-12-23 | With "new notes: pinned to the desktop", a new note opened behind the other windows |
| F6 | Fixed 2026-12-23 | Every closed checklist stayed in memory, because its rows were still subscribed to the note's tasks. Published program after a full garbage collection: 101 of 101 closed checklists still in memory before the fix, 2 of 301 after it, with 4 MB of live data left. Closed text notes were never leaked: WPF keeps them for about two seconds. Without a forced collection .NET still lets memory rise between its own collections: 32 MB private at the start, 89 MB after 300 checklists, rising ever more slowly. While an automation tool reads the windows, some closed ones stay longer (14 of 250), and private memory went up and down between 79 and 131 MB in one run and reached 169 MB in another. *Before the fix:* memory climbs with use. Published program, two runs: 123 to 124 MB working set at first, 177 to 181 MB after opening and closing 75 text notes, 190 to 199 MB after 75 checklists more, where the climb slows. |
| F7 | Fixed 2026-12-23 | Choosing a ticked pin mode again did not turn it off |
| F8 | Fixed 2026-12-23 | "Saved." after Ctrl+S stayed until dismissed. It now goes away after 4 seconds |
| F9 | Fixed 2026-12-23 | Holding a dragged task at the edge of a long list did not scroll it. It now scrolls about 8 tasks a second |
| F10 | Fixed 2026-12-23 | A long title filled most of the header, and dragging on it did not move the note |
| F11 | Fixed 2026-12-23 | Esc did not close Settings or the notes list |

`Notes_come_back_as_they_were_after_a_restart` failed once, then passed 6 times in a row. The cause was found during the renaming: the test host reported "done" before it had closed the database, so the test could delete its folder too early. With the file name `anchor.db` this happened every time in a direct comparison (`stickly.db`: never in 8 runs). The host now closes the database first. The app itself was not at fault.

Not covered by any check: Win+D, Explorer restart, wallpaper change, second monitor, other scaling, sleep and Windows restart, virtual desktops; elevated and protected targets; exclusive full screen; reduced motion and the look of high contrast; a full disk. The installer checks and the performance tests were not repeated in this round.

## Manual verification

### MV-1 Win+D
Pin a note to the desktop and attach another to Notepad.
1. Press Win+D, wait 2 s, press Win+D again.
2. Click an empty part of the desktop, then press Win+D twice again.
3. While the desktop is showing, type in the desktop note.
4. Press Alt+Tab.

**Expected:** the desktop note stays visible and editable each time, and afterwards other windows cover it again. The Notepad note hides and returns with Notepad. Alt+Tab lists neither pinned note. **Observed:** not run yet.

### MV-2 Explorer restart
Task Manager → Windows Explorer → Restart, with one desktop-pinned and one window-pinned note open. **Expected:** both notes and the tray icon are present afterwards and text is intact. **Observed:** not run yet.

### MV-3 Second monitor
Move a note to the second monitor, unplug it, plug it back in. **Expected:** the note moves to a visible place, then returns. **Observed:** not run yet; no second monitor here.

### MV-4 Scaling 100, 150, 200%
Settings → System → Display → Scale, with notes open. **Expected:** text sharp, placement sensible, nothing clipped. **Observed:** not run yet (125% is the everyday setting here).

### MV-5 Sleep, resume and Windows restart
Turn on launch at startup and restart Windows. **Expected:** open notes return in place. **Observed:** not run yet.

### MV-6 High contrast
Settings → Accessibility → Contrast themes → pick one → Apply. Look at a note, a checklist, the notes list and Settings. **Expected:** everything readable in the theme's colours. **Observed:** not run yet.

### MV-7 From Stickly to Anchor
With Stickly installed and running, run `Anchor-Setup-1.0.2.exe` and let it start Anchor. **Expected:** Stickly closes; all notes, places and settings are there; one Start menu entry, one desktop shortcut if there was one, one uninstall entry; `%LocalAppData%\Stickly` is still there. **Observed:** not run yet.

### MV-8 Store version
Install Anchor Notes from the Store, for example through a private audience, best on a PC or account without real notes. **Expected:** (1) with an Anchor from the setup file running, it asks to exit that one, then copies its notes and leaves the originals; (2) "Open Anchor when I sign in" can be turned on and off and shows the same in Windows Settings → Apps → Startup; turned off there, Anchor explains where to turn it on; (3) after signing in, Anchor starts without opening the notes list; (4) restoring a backup restarts Anchor with the same data folder; (5) **Open data folder** shows `anchor.db`; (6) after uninstalling, the Store version's folder is gone and `%LocalAppData%\Anchor` is untouched. **Observed:** not run yet.
