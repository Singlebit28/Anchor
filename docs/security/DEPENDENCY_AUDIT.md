# Dependency audit (2026-12-29)

Machine-readable list: [sbom.cdx.json](sbom.cdx.json) (CycloneDX), made from the program's own `Anchor.deps.json`.

## In the download
| Part | Version | Licence | Why |
|---|---|---|---|
| .NET runtime and Windows Desktop runtime | 10.0.16 | MIT, six Microsoft files under their own terms | Runs the program |
| Windows SDK projection (`Microsoft.Windows.SDK.NET.dll`, `WinRT.Runtime.dll`), from 1.0.3 | 10.0.22000.57 | Windows SDK License; MIT | Start at sign-in in the Store version (D16) |
| Microsoft.Data.Sqlite (and .Core) | 10.0.16 | MIT | Storage |
| SQLitePCLRaw: bundle, core, lib, provider | 2.1.14 | Apache 2.0 | Comes with Microsoft.Data.Sqlite. Contains SQLite 3.54.0 |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | View models |

Tests only, not in the download: xunit 2.9.3, xunit.runner.visualstudio 4.0.2, Microsoft.NET.Test.Sdk 18.13.0. Inno Setup 6.7.3 builds the installer.

## Results
| Check | Result |
|---|---|
| `dotnet list package --vulnerable --include-transitive`, all 8 projects | No known vulnerability |
| .NET 10 against Microsoft's release list | 10.0.16 of 2026-12-08 is the newest. The published 1.0.1 contains it too |
| Outdated | Microsoft.Data.Sqlite 11.0.1 exists. Not taken: 10.0.16 matches the .NET 10 long-term release |
| Deprecated | xunit 2.9.3 is marked "legacy". Tests only, no security meaning |
| Unused, duplicate or oddly named packages | None. Both direct packages are used |
| Source | nuget.org only. No install scripts, nothing is downloaded while running |
| Signatures in the build | All Microsoft, .NET Foundation and Community Toolkit files are validly signed. The four SQLitePCLRaw files are not signed by their maker |
| OSV-Scanner, Trivy, Semgrep, CodeQL, Gitleaks | **NOT VERIFIED**: not installed here |

## Classification
- Confirmed vulnerabilities that apply: none.
- To investigate: none.
- No effect on the program: xunit "legacy".
- False positive: analyzer rule CA2100 (SQL text from a variable). The SQL is constant and all values are parameters.

## Lock files
There are none. Direct versions are exact and NuGet picks the lowest allowed version of the others, so builds are repeatable, but package contents are not compared with a recorded hash. Adding `RestorePackagesWithLockFile` would close that. Recorded as B-14.

## Keeping up
The runtime is inside the download, so a .NET security update reaches users only with a new Anchor release. Check each month, on the second Tuesday.
