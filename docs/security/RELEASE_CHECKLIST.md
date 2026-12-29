# Release checklist

## Done for the code
- [x] No open critical, high, medium or low finding
- [x] No known vulnerable package; newest .NET 10
- [x] No secrets or personal data in the files or the history
- [x] A release build and a setup can be made from a clean copy: 252 files, no debug files, no notes, no path of the builder's folder; Defender found nothing
- [x] Public documents match the code

## Before the next release
- [ ] **Order:** do not push this source before 1.0.2 can be downloaded. The tests and the audit show how the faults of 1.0.1 are triggered
- [x] In a copy of the new build with your own notes: Settings → Data → Restore, choose one of your backups. If "Replace all current notes with this backup?" appears, it is accepted; press Cancel. This matters for notes that began in Stickly
- [x] Set the version, 1.0.2, in `Directory.Build.props`, `installer\Anchor.iss`, `app.manifest`, `CHANGELOG.md`, `release\Release-Notes.md`, README and the guides
- [x] Run `.\scripts\package.ps1`
- [ ] Compare `SHA256SUMS.txt` with the files after uploading
- [ ] For the setup: run `.\scripts\test-installer.ps1` in a Windows account without Anchor or Stickly
- [ ] By hand: MV-1 to MV-7 in [testing.md](../testing.md)
- [x] In the PRIVACY and SECURITY_AUDIT files, name the released version

## On GitHub
- [ ] Check that **private vulnerability reporting** is on; SECURITY.md relies on it
- [ ] Turn on Dependabot alerts and secret scanning
- [ ] Protect `main` and the version tags against force pushes
- [ ] Two-factor sign-in on the account

## Decide
- [ ] Code signing. Without it Windows warns, and checksums on the same page protect only against damaged downloads
- [ ] Look through `marketing\` before adding it: two pictures show the taskbar of the PC they were made on
