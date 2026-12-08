# Windows installer

Build the self-contained 64-bit Windows installer from the repository root:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build-installer.ps1 -Version 1.0.0
```

Output:

- `artifacts\installer\JX3BackupSwitcher-Setup-x64.exe`
- `artifacts\installer\JX3BackupSwitcher-Setup-x64.exe.sha256`

The installer is per-user and does not require administrator access or a
separate .NET installation. It installs under
`%LOCALAPPDATA%\Programs\JX3BackupSwitcher` and registers a standard Windows
uninstaller.

Developer databases, settings, logs, backups, and snapshots are removed from
the staging directory before packaging. Uninstall intentionally preserves the
runtime-created `data` directory so reinstalling or upgrading cannot silently
delete a user's ledger and configuration.

The generated binaries are unsigned unless a code-signing certificate is
provided separately. Windows SmartScreen may therefore show an unknown
publisher warning.
