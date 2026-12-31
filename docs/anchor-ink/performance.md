# Performance of Anchor Ink

Measured on 2026-12-31 on one PC: Windows 11 build 26300, one display at 125%, .NET 10, Release build. Other programs were open, and a small build and test ran during the first minute of the ten-minute run. The build measured is the one just before the last small fixes (repair from older backups, ink of missing lines, names of exported pictures); none of them is in the code measured here except a check for ink whose line is not on screen. Start times vary by tens of percent from run to run; memory by a few MB.

## An ordinary text note costs what it did
Published builds, as separate programs. "Before" is the untouched 1.0.4.

| | 1.0.4 | With Anchor Ink |
|---|---|---|
| 1 text note: working set / private | 104 / 32 MB | 104 / 32 MB |
| 10 text notes | 137 / 62 MB | 141 / 63 MB |
| 1 note of 5,000 lines | 151 / 76 MB | 138 / 63 MB |
| Start with 1 note, three times | 1644, 1169, 756 ms | 720, 674, 672 ms |
| Start with 10 notes | 1356, 1225, 1212 ms | 1287, 1257, 1263 ms |
| Idle CPU | 0.00 % | 0.00 % |

The differences are taken as noise, not as improvements: nothing in this feature should make a text note start faster, and the first starts of 1.0.4 were probably slowed by reading .NET from the disk.

## Notes with ink

| Open | Start | Working set / private | Idle CPU |
|---|---|---|---|
| 1 empty Notepad note | 742–785 ms | 105 / 32 MB | 0.00 % |
| 1 mixed, 50 strokes | 869–896 ms | 112 / 37 MB | 0.00 % |
| 1 mixed, 1,000 strokes | 870–884 ms | 113 / 38 MB | 0.00 % |
| 1 mixed, 5,000 strokes | 960–1,016 ms | 123 / 48 MB | 0.00 % |
| 1 mixed, 10,000 strokes | 964–1,017 ms | 123 / 50 MB | 0.00 % |
| 10 mixed, 50 strokes each | 2,115–2,166 ms | 161 / 78 MB | 0.00 % |
| 1 of 100 stored, 1,000 strokes each | 986–997 ms | 116 / 43 MB | 0.00 % |

Ten mixed notes take about 0.9 s longer to start than ten text notes, because each needs the page and the toolbar. The last row shows that the ink of closed notes is not loaded.

## Speed by number of strokes
A stroke has 40 points. In process, with the page driven as its input handlers drive it. This is **Anchor's own work on the UI thread; the time until the screen shows it (rendering, the display) is not included.**

| | 0 | 1,000 | 5,000 | 10,000 |
|---|---|---|---|---|
| One movement of the pen, median | 0.1 ms | 0.1 ms | 0.1 ms | 0.1 ms |
| worst | 6.9 ms | 3.3 ms | 1.8 ms | 1.1 ms |
| Finishing a stroke, median / 95% | 1.5 / 37 ms | 2.5 / 3 ms | 5.6 / 8 ms | 8.4 / 22 ms |
| Scrolling one step, median / worst | | 1.3 / 38 ms | 1.2 / 24 ms | 1.0 / 30 ms |
| One typed character, median | 19 ms | 17 ms | 16 ms | 16 ms |
| Undoing two steps | 36 ms | 19 ms | 42 ms | 65 ms |
| Loading from the file | 1 ms | 7 ms | 39 ms | 81 ms |
| Showing all of it | 14 ms | 47 ms | 46 ms | 61 ms |
| Saving one more stroke | 4 ms | 3 ms | 14 ms | 37 ms |
| Saving everything the first time | 12 ms | 10 ms | 65 ms | 113 ms |
| Growth of the file | 64 KB | 432 KB | 1,900 KB | 3,732 KB |

Saving runs on another thread. The target for 60 frames a second is 16.7 ms per movement; Anchor's part of it is far below that. **The frame rate itself was not measured.**

## Ten minutes of writing
A letter of 40 points at 100 points a second, all the way down a page, with autosave running: 973 strokes.

| | Minute 1 | Minute 5 | Minute 10 |
|---|---|---|---|
| Movement, median / 95% / worst | 0.1 / 0.2 / 11.0 ms | 0.1 / 0.2 / 1.5 ms | 0.1 / 0.2 / 1.4 ms |
| CPU, of one core | 12.9 % | 8.6 % | 7.1 % |
| Collections, generation 0 / 1 / 2 | 13 / 2 / 1 | 15 / 1 / 0 | 16 / 2 / 0 |
| Heap / private | 12 / 51 MB | 14 / 56 MB | 16 / 60 MB |

After a full collection at the end the heap was 7 MB. All 973 strokes were in the file, which had 396 KB.

## Leaks
Ten notes with 200 strokes each. Memory after a full collection.

| | Start | Middle | End |
|---|---|---|---|
| Open and close, 200 times: heap | 14 MB | 22 MB | 25 MB |
| private / handles / GDI | 60 MB / 719 / 24 | 103 MB / 736 / 24 | 101 MB / 735 / 24 |
| Switch the mode, 300 times: heap | 13.4 MB | 13.5 MB | 13.5 MB |
| private / handles / GDI | 101 MB / 843 / 61 | 89 MB / 842 / 61 | 89 MB / 840 / 61 |

Both settle: opening and closing varies between 20 and 26 MB after the first 40 times and does not go on growing.

## How to repeat it
Publish, then set `ANCHOR_PERF=1` and `ANCHOR_EXE`, and run `PerformanceTests` in Release (`Ink_resources`, `Ink_latency`, `Repeated`, `Writing_for_minutes`).

## Not measured
Frames per second and the time from finger to light, which need a camera or special tools; battery; another PC; GPU load (Anchor draws without the GPU, decision D7).
