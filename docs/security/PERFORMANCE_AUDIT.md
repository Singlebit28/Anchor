# Performance, before and after (2026-12-29)

Same PC, same day, nothing else running. "Before" is 1.0.1 plus the drag fix, "after" is that plus the audit fixes. Both are release builds made the same way. Start is three runs; idle values cover 6 seconds, 5 seconds after the start.

| | 1 note, before | 1 note, after | 10 notes, before | 10 notes, after |
|---|---|---|---|---|
| Idle CPU | 0.00 % | 0.00 % | 0.00 % | 0.00 % |
| Working set | 96 MB | 96 MB | 142 MB | 130 MB |
| Private memory | 32 MB | 32 MB | 68 MB | 62 MB |
| Start | 523 / 510 / 548 ms | 503 / 535 / 563 ms | 1374 / 1376 / 1658 ms | 1134 / 1154 / 1161 ms |
| Threads | 26 | 26 | 26 | 26 |
| Handles | 569 | 569 | 670 | 664 |
| GDI / USER objects | 23 / 41 | 23 / 41 | 122 / 93 | 116 / 87 |
| Disk while idle | 0 bytes | 0 bytes | 0 bytes | 0 bytes |

| One note of 5,000 lines | Before | After |
|---|---|---|
| Private memory | 63 / 77 / 63 MB | 76 / 63 / 63 / 62 MB |

| Save time, median of 60, two runs | Before | After |
|---|---|---|
| 20 lines | 0.8 / 0.8 ms | 0.8 / 0.7 ms |
| 500 lines | 3.3 / 3.2 ms | 3.3 / 3.4 ms |
| 5,000 lines | 24.4 / 24.6 ms | 29.3 / 23.5 ms |

**Reading:** no measurable change, in either direction. The differences are the usual variation between runs. The audit was not a speed-up, and it cost nothing.

## Background work
- No polling and no busy waiting. Following a window uses Windows events and only while a note is pinned.
- Every timer waits once for a short pause (after an edit, a search, a display change or an error) and then stops.
- The new check for the daily backup is one look for a file after a save. No timer was added.

## Known, not changed
- Of 20 notes switched to a checklist and back, 3 to 6 stay in memory for a while (6 in one run of this audit, few enough to pass in the other). Already recorded in [testing.md](../testing.md). It did not grow without limit over 240 notes.
- 96 MB working set for one note, most of it .NET and WPF.

NOT VERIFIED: many hours of running, waking from sleep, GPU load (Anchor draws without the graphics driver).
