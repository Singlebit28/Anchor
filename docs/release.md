# Making a release

1. Set `<Version>` in `Directory.Build.props` and update `CHANGELOG.md` and `release\Release-Notes.md`.
2. Run `.\scripts\package.ps1`. It tests, publishes, and writes to `release\`:
   - `Anchor-Setup-<version>.exe`
   - `Anchor-Portable-<version>.zip`
   - `Terms-of-Use.txt`, `Third-Party-Licences.txt` and `SHA256SUMS.txt`
3. Do the checks below on the finished files, not on a developer build.

Needs the .NET 10 SDK and Inno Setup 6 (`.\scripts\check-environment.ps1` checks both).

## Choices
- **Self-contained folder.** The .NET runtime is included, so nothing else must be installed.
- **Not a single file.** It would unpack its native parts to a temp folder at first start and gains little, since the installer and the zip are each one file already.
- **Not trimmed.** WPF does not support trimming.
- **Per user.** Installs to `%LocalAppData%\Programs\Anchor` with no administrator prompt.

## Terms of use
Anchor's code is under the MIT License. The .NET runtime includes six Microsoft files that may be passed on only to people who agree to terms protecting them, so setup shows `assets\Terms-of-Use.txt` and both downloads contain it. A silent install does not show it. If a new .NET version changes the list of such files, update that text and `Third-Party-Licences.txt`.

## Upgrade and uninstall
- The installer recognises an older copy by its fixed `AppId`, asks a running Anchor to save and close, and replaces the program. Notes live in another folder and are not touched.
- Stickly, the old name, has the same `AppId`. Setup replaces it in the folder it is in (normally `Programs\Stickly`), removes its program files and shortcuts, and moves start at sign-in to the new name. A new install goes to `Programs\Anchor`. The notes move at Anchor's first start, see [database.md](database.md).
- Uninstalling keeps the notes. It asks whether to delete them, with **No** as the default. **Yes** also deletes the originals in `%LocalAppData%\Stickly`, if `stickly.db` is there. A silent uninstall always keeps them.

## Build path
Release builds contain no debug information, because it would include the folder and user name of whoever built them. `publish.ps1` stops if one of Anchor's own files still contains the path of your user folder.

## Checks
Run `.\scripts\test-installer.ps1`, then the manual list (MV-1 to MV-7) in [testing.md](testing.md).

## Not signed
There is no code-signing certificate. Windows SmartScreen will probably warn on first start. Publish `SHA256SUMS.txt` with the files so that people can compare.
