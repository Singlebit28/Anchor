# Regression tests, 2026-12-29

Windows 11 build 26300, one display at 125%, normal user rights, made-up notes in throwaway folders. The real notes on the PC were never opened. "Candidate" is a release build made from a clean copy of the source with the fixes.

| Suite | Before | After |
|---|---|---|
| Release build | 0 warnings | 0 warnings |
| Unit | 49 passed | 50 passed |
| Integration | 19 passed | 31 passed |
| Windows, on the published program | 52 passed, 1 failed | 76 passed, 0 failed. This time with the feature checks and real programs, skipped before |
| Lines in the feature checks | not run | 123 passed and 1 failed in the first run, 124 passed in the second |

- **The test that failed before**, `A_long_title_moves_the_note_and_a_held_task_scrolls_the_list`, moves the real mouse. Before the fixes it also failed 1 of 3 repeats, while other work ran on the PC. Afterwards it passed in the full run and 6 of 6 times alone. The fixes did not touch what it tests; the cause is not proven.
- The full window run was made twice, the second time after the corrections from the independent review. Two small changes to the restore check followed. After the first, the whole-program, pinning and screen tests (56) passed again; after the second, the unit, integration and whole-program tests (20) passed on the final candidate.
- The finished 1.0.2 files were tested once more: see "Second security audit" in [testing.md](../testing.md).
- A backup made by the published 1.0.1 is accepted for restore.
- **The failed line** is known from before the audit: of 20 notes switched to a checklist and back, 6 were still in memory a few seconds after closing.
- 18 new test cases, and 3 existing ones that were made stricter, failed before the fixes and pass now. Skipped: the two measuring tests, run separately ([PERFORMANCE_AUDIT.md](PERFORMANCE_AUDIT.md)).

## The requested scenarios
| # | Scenario | Result |
|---|---|---|
| 1–4 | Create, edit, save and reopen, delete a note | Passed |
| 5–6 | Checklists; text to checklist and back | Passed |
| 7–9 | Formatting, colour, transparency | Passed |
| 10 | Pin to a program | Passed: test windows, Chrome, Edge, VS Code, File Explorer |
| 11 | Pin to the desktop | Passed with a stand-in. Real Win+D NOT VERIFIED |
| 12–13 | Always on top, on and off | Passed |
| 14–16 | Target minimized, restored, closed | Passed |
| 17 | Target restarted | Closing and crashing passed: the note becomes free. Nothing in the code attaches it again by itself. Starting the program again was NOT VERIFIED separately |
| 18 | Several windows of one program | Passed, two windows each. Separate processes of one program NOT VERIFIED |
| 19 | Many notes at once | Passed, 10 measured |
| 20 | Between monitors | Placement rules passed as unit tests. A real second monitor NOT VERIFIED |
| 21 | Restart Anchor | Passed |
| 22 | Without administrator rights | Passed, all runs |
| 23 | Without internet | No connection or open port in 12 samples of the running candidate, and no network code. With the cable out: NOT VERIFIED |
| 24 | Paste formatted content | Passed, also broken content |
| 25 | Malformed settings | Passed |
| 26 | Large notes | Passed, 5,000 lines |
| 27–28 | Interrupted saves, sudden end | Passed |
| 29–30 | Cleaning up after notes and after exit | Passed, except the known line above |
| 31 | Start at sign-in | Starting quietly with the sign-in option passed. The registry entry was only read in the code; a real sign-in NOT VERIFIED |
| 32 | Install and uninstall | The changed script passed with stand-in names. The real setup on a clean account NOT VERIFIED |
| 33 | Existing data | Passed for data made by 1.0.1, and for Stickly's file names and folders with files made by the tests. Notes files and backups first created by a real Stickly build NOT VERIFIED |
| 34 | Earlier bugs | Passed: F1 to F11, checkbox layout, drag fix |

Look and layout: no XAML, style or size was changed. The only visible addition is one message (B-05).
