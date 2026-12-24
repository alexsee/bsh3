# Preview and stable side by side

## Release packaging

From `src`, build one installer at a time. This needs Inno Setup (`iscc.exe` on PATH):

```powershell
./build-release-local.ps1 -Channel stable -BuildVersion 3.9.4 -InfoVersion 3.9.4.0
./build-release-local.ps1 -Channel preview -BuildVersion 4.0.0-beta1 -InfoVersion 4.0.0.1
```

- Always increase `InfoVersion` for a new release, including successive betas. The app and the
  updater read it instead of `BuildVersion`.
- Both channels write `tools/setup/output/backupservicehome-<version>-win64.exe`. Use different
  versions, or copy the first installer before building the other channel.
- `v3.9.4` tags release stable and `preview-v4.0.0-beta1` tags release Preview.

## Runtime isolation

The WinUI Preview defaults to `Program Files\brightbits\Backup Service Home 4`.
Its installer requires x64-compatible Windows and uses 64-bit installation mode.
Existing installations retain their previously selected directory; choose the new
directory explicitly or uninstall the old Preview before reinstalling to move it.
The stable WinForms app installs into a different folder, and each app registers its
own Windows service. They share one database file:

`%AppData%\Alexosoft\Backup Service Home 3\backupservicehome.bshdb`

Only one of them may run its engine. The stable app and the Preview both take the mutex `BackupServiceHome3`.

## Login

Each product has its own Run value:

- Stable: `BackupServiceHome3Run`
- Preview: `BackupServiceHome3PreviewRun`, set to `"C:\...\BSH.MainApp.exe" -autostart`

If both values are present, Windows starts both programs at login. The Preview installer shows the optional task “Automatischen Start der stabilen Version deaktivieren”. It is checked the first time (`checkedonce`). Leaving it checked deletes `BackupServiceHome3Run` so only the Preview starts. Uncheck it to keep the stable autostart entry. Uninstalling the Preview does not recreate that entry.

When Preview is started with `-autostart` and the stable app already holds `BackupServiceHome3`, Preview exits without a dialog and writes a log line. A normal launch (Start Menu, shortcut, or no `-autostart`) still shows the “already running” message.

The reverse is unchanged stable behavior: if Preview is already running, it holds `BackupServiceHome3`, and the stable app’s existing single-instance check exits quietly with no message.
