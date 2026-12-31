# Installing Anchor

You need 64-bit Windows 11. You do not need administrator rights, .NET or an internet connection.

## Installed version
1. Run `Anchor-Setup-<version>.exe`.
2. Windows may say "Windows protected your PC", because Anchor is not digitally signed. If you got the file from a source you trust, choose **More info**, then **Run anyway**. To check the file first, run `Get-FileHash Anchor-Setup-<version>.exe` in PowerShell and compare the result with `SHA256SUMS.txt`.
3. Accept the terms of use and follow the steps. A desktop shortcut is optional.

Start Anchor from the Start menu. To keep it on the taskbar, right-click its Start menu entry and choose **Pin to taskbar**. To open it at sign-in, turn that on in Anchor's Settings.

**Upgrade:** run the newer setup. Your notes and settings stay.

**Uninstall:** Windows Settings → Apps → Installed apps → Anchor. Exit Anchor from its tray icon first. You are asked whether to delete your notes too; the default is to keep them.

Your notes are in `%LocalAppData%\Anchor`.

## If you used Stickly
Anchor is the new name of Stickly. Run the Anchor setup: it replaces Stickly and keeps your shortcuts and start at sign-in. If Stickly was pinned to the taskbar, pin Anchor again. The first time Anchor starts, it copies your notes, settings and backups.

The originals stay in `%LocalAppData%\Stickly`. Once you have seen your notes in Anchor you can delete that folder. Until then it still holds the notes as they were, including any you later delete in Anchor.

## Portable version
1. Unzip `Anchor-Portable-<version>.zip` to a folder you can write to, such as a USB stick or Documents. Not Program Files.
2. Read `Terms-of-Use.txt` in that folder. Using Anchor means you agree to it.
3. Run `Anchor.exe`.

Notes are kept in the `AnchorData` folder next to the program, separate from an installed Anchor. The portable version writes nothing to the registry and cannot start at sign-in. Do not delete `portable.txt`: it is what makes this copy portable.

**Update:** exit Anchor, then unzip the new version over the old folder. `AnchorData` is not in the zip, so your notes stay.

**From portable Stickly:** exit Stickly, copy the `SticklyData` folder next to `Anchor.exe`, then start Anchor. It copies the notes into `AnchorData`.
