# Progress

*Implemented* means written and building. *Verified* means a check that could fail did pass; which one is in [testing.md](testing.md).

| Phase | Implemented | Verified | Open |
|---|---|---|---|
| 0 Audit and baseline | Yes | Yes | |
| 1 Prototype | Yes, `experiments/InkLab` | Yes, on this PC's touchscreen driver with injected input | |
| 2 Data and saving | Yes | Yes | |
| 3 Notepad mode | Yes | Simulated input | A real finger |
| 4 Both mode | Yes | Simulated input | A real finger; input methods (IME) |
| 5 Tools | Yes | Simulated input and pictures | A real pen: pressure, eraser end, palm |
| 6 Other features | Yes | Yes | High contrast by eye |
| 7 Speed, memory, security | Yes | Yes, on one PC | |
| 8 Tests, documents, test build | Yes | Yes | INK-1 to INK-12, MV-1 to MV-6 |

## Faults found and fixed on the way
| Fault | Found by |
|---|---|
| **After an upgrade, a damaged notes file could not be repaired from an older backup.** Anchor called all backups of 1.0.x unusable and offered to start empty | Reading the code again in phase 7; now a test |
| In Both, the pen looked chosen, but the mouse did not draw: the switch for it was a separate, easily hidden button | **The user, with a mouse**; now a test |
| **The first tap on any button after drawing or scrolling with a finger was lost** | Simulated touch, while testing the fault above; now a test |
| Two fingers did not scroll: letting go of the mouse made WPF drop every finger | Simulated touch |
| The page jumped after drawing at its end or when zoomed | Simulated touch |
| Automatic ink could hardly be seen after a change of theme, and came back black | Pictures |
| In a checklist, marks could become invisible when the blank line or missing line they belonged to was not shown | Review; now a test |
| "Export all" as text could write one note's picture over another's | Review; now a test |
| Drawing in a note whose ink could not be read ended in an error | Reading the code; now a test |

## Older than this feature
`Checkboxes_fit_the_text_at_every_size_and_scaling(scaling: 1)` failed once in the first run, before any change, and passed in all later ones. The test depends on timing.

## Trying a build
Give it a data folder of its own. **Without `--data-dir` it would upgrade the real notes,** and an older installed version could not open them any more except from the backup.

```powershell
.\scripts\publish.ps1
.\release\app\Anchor.exe --data-dir "$env:USERPROFILE\Documents\AnchorInkTest"
```
