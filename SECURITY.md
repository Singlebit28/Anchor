# Security

## Supported versions
Only the newest 1.0.x release gets security fixes.

## Reporting a problem
Please do not describe a security problem in a public issue. On this repository's page, open the **Security** tab and choose **Report a vulnerability**, which only the maintainer can read. If that button is missing, open an issue that says only that you want to report something privately.

Helpful to include: the Anchor and Windows versions, the steps, and what an attacker could gain. Never include real notes, a real `anchor.db` or a backup.

## What to expect of Anchor
- It runs with your normal rights and never needs administrator rights.
- It has no network code. See [PRIVACY.md](PRIVACY.md).
- Backups are checked before they replace your notes, and your current notes are backed up first. Still, restore only backups you made yourself.
- The last audit is in [docs/security](docs/security/SECURITY_AUDIT.md).

## Known limits, not vulnerabilities
- Notes, backups and exports are not encrypted. Other programs running under your Windows account can read them.
- The program and its installer are not digitally signed. Compare downloads with the published `SHA256SUMS.txt`.
- The .NET runtime is included in the download, so its security updates arrive only with a new Anchor release.
