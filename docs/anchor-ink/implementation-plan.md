# Plan

The order in which the feature was built. Status: [progress.md](progress.md).

| Phase | Content | Done when |
|---|---|---|
| 0 | Read the project, run the tests, measure 1.0.4 | Baseline recorded, older faults listed apart |
| 1 | Prototype `experiments/InkLab`: shared page, touch and pen, scrolling, typing below ink | Architecture chosen from measurements |
| 2 | Modes, strokes, anchors, schema 2, saving, undo | Core and database tests pass |
| 3 | Notepad mode, menu | Simulated finger, pen and mouse draw in the real window; ink comes back |
| 4 | Both mode, typing below drawings, reflow | Every rule of "typing below a drawing" has a test |
| 5 | All tools, paper, zoom | Each tool tested or seen in a picture |
| 6 | Checklists, export, clipboard, settings, pinning, themes | All older tests still pass |
| 7 | Measurements, leaks, limits, privacy | Numbers in [performance.md](performance.md) |
| 8 | Full tests on the Release build, upgrade from the real 1.0.4, documents, test build | Results in [testing.md](testing.md) |

## Risks seen at the start
- Changing the text editor could break undo, formatting or checklists. So it was left as it is, and got only questions such as "where is this line".
- A plain note must cost nothing extra. So the ink page exists only when needed.
- Old notes must survive the upgrade, and an old Anchor must not damage new files.
- No pen is available here, and simulated input is not a hand. So physical checks are listed, not claimed.
