# Audit progress

Second security audit, started 2026-12-29, on 1.0.1 plus the uncommitted fix for notes dropping behind a dragged window.
Findings: [SECURITY_AUDIT.md](SECURITY_AUDIT.md). Raw notes and probes are in `docs/private/audit-2026-12-29/`, which Git ignores.

## Baseline, before any change
| Check | Result |
|---|---|
| Release build | 0 warnings, 0 errors |
| Unit / integration tests | 49 / 19 passed |
| Window tests on the published program | 52 passed, 1 failed, 17 opt-in skipped |
| The failed test, `A_long_title_moves_the_note_and_a_held_task_scrolls_the_list` | Uses the real mouse. Repeated: passed 2 of 3 |

## Phases
| Phase | State |
|---|---|
| 1 Discovery, baseline, threat model | Done |
| 2 Redundancy | Done |
| 3–9 Security, privacy, windows, overlays, input, storage, network, .NET | Done |
| 10 Performance | Done, except many hours of running |
| 11–13 Dependencies, repository, release | Done, except the scanners and a real installation |
| 14 Tests | Done. Not verified: see [REGRESSION_TEST_REPORT.md](REGRESSION_TEST_REPORT.md) |
| Final review | Done, see "Independent review" in [SECURITY_AUDIT.md](SECURITY_AUDIT.md) |

## Suspects, recorded before fixing
1. A restored backup may carry triggers that change notes later. Proven: B-01.
2. Damaged settings are accepted. Proven: B-03.
3. Broken rich text raises an error nobody handles. Proven: B-04.
4. Start-up fails without a message if the lock belongs to a copy with more rights. Proven: B-05.
5. One unreadable value locks the user out although backups exist. Proven: B-06.
6. "One backup a day" happens only when the program starts. Proven: B-02.
7. Text of permanently deleted notes stays in the file. Proven: B-07.
8. The last save may lose a race against the end of the process. Not shown: 8 of 8 forced crashes kept the text.
9. A failed permanent delete may drop an unsaved edit. Proven: B-08.
10. Uninstall removes things without checking that they are ours. Proven: B-09.
11. Text with a zero character is cut off. False alarm.
