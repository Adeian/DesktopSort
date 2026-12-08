# DesktopSort

A Windows tray app (C# / .NET 11 WinForms) that keeps your desktop icons organized into
**areas** based on **what double-clicking the icon would do**.

## Download

Get the latest version from the [Releases page](https://github.com/Adeian/DesktopSort/releases/latest).
Each release has two kinds of download, each for x64 and ARM64 PCs:

| File | What it is |
|---|---|
| `DesktopSort-Setup-<version>-x64.msi` | **Installer.** Installs for the current user, so no administrator rights are needed. It goes to `%LOCALAPPDATA%\Programs\DesktopSort`, adds a Start menu shortcut, and starts DesktopSort. You can uninstall it from *Settings > Apps*. |
| `DesktopSort-<version>-x64.exe` | **Portable app.** A single self-contained `.exe` with nothing to install and no .NET runtime required. Put it anywhere and run it. |

Use the `arm64` files on ARM-based PCs. `SHA256SUMS.txt` lists the file checksums.

The downloads are signed with a **self-signed** certificate (`CN=DesktopSort`). That shows whether a file
was changed after it was built, but Windows doesn't trust a self-signed certificate on its own. So other PCs
still show "Unknown publisher", and Windows SmartScreen may warn the first time you run one.
To run it anyway, choose *More info > Run anyway*.

**Portable mode:** by default, settings are kept in `%APPDATA%\DesktopSort`. To keep them next to the
portable `.exe` instead (for example on a USB stick), create an empty file named `DesktopSort.portable`
in the same folder. Settings then go to a `DesktopSort-data` folder beside the exe.

Requires Windows 10 or 11.

## How icons are sorted

Each icon is resolved to its effective action. Shortcuts (`.lnk`) are followed to their target,
internet shortcuts (`.url`) are read for their URL, and Store-app shortcuts are recognized.

| Action | Examples | Default area |
|---|---|---|
| Launch a program | `.exe`/`.bat`/`.msi` targets, Store apps, `steam://` links | Programs |
| Open a folder | folders, drive roots, shortcuts to folders | Folders |
| Open a website | `http(s)://` shortcuts | Web Links |
| Open a file | anything else, filtered by extension or by the app that opens it | Media, Archives & Installers, Documents |
| Open a system location | Recycle Bin, This PC, Control Panel, `ms-settings:` | System |
| Unknown / broken | unresolvable shortcuts | Other (catch-all) |

Areas are checked top to bottom and the first match wins. Each area's rule can combine:
action kinds, an optional list of file extensions, and an optional "opened by" program-name filter.
You can also pin individual icons to an area.

## Using it

- **Move an area:** drag its colored header.
- **Resize an area:** drag its left, right, or bottom edge, or the grip in the bottom-right corner.
  Height follows the content when "Size each area's height to fit its icons" is on.
- **Move an icon to another area:** drag it into that area. DesktopSort remembers it (a pin).
  If you drop an icon anywhere else, it's put back.
- **Right-click a header:** rename, change color, add/remove areas, lock areas, organize now, settings.
- **Double-click a header:** rename.
- **Tray icon menu:** Settings, Organize now, Pause, Lock areas, Show areas, Re-arrange areas,
  Restore original icon layout, Exit. Double-clicking the tray icon opens Settings.
- **Settings tabs:**
  - *General:* startup, enforcement interval, sorting, snapping, appearance, maintenance.
  - *Areas:* add, remove, reorder, and edit area rules, color, and position.
  - *Desktop icons:* shows what each icon does and which area it goes to. Use it to pin or unpin icons.

Starting `DesktopSort.exe` while it's already running opens the settings of the running copy.

## Safety

On first run DesktopSort saves the current icon positions and desktop view flags to
`%APPDATA%\DesktopSort\original-layout.json`. To put everything back, use
**Restore original icon layout** from the tray menu, or exit the app and run:

```
DesktopSort.exe --restore
```

DesktopSort turns off Explorer's "Auto arrange icons" and "Align icons to grid" while it runs.
Without that, Explorer would override the positions it sets.

## Build

Requires the .NET 11 SDK. The installer is built with the WiX Toolset v5 SDK, which is restored
from NuGet automatically.

```powershell
.\build\build.ps1                          # portable .exe and .msi for x64 and arm64 -> .\artifacts
.\build\build.ps1 -Version 1.2.0 -Architectures x64
dotnet build DesktopSort.slnx              # just compile the app
```

**Code signing** is optional. Pass a code-signing certificate and the script signs `DesktopSort.exe`
before packing it into the installer, then signs the `.msi`. Signing needs `signtool.exe` from the Windows SDK.

```powershell
.\build\build.ps1 -CertificateThumbprint <thumbprint>                     # certificate in Cert:\CurrentUser\My
.\build\build.ps1 -CertificatePfx .\cert.pfx -CertificatePassword (Read-Host -AsSecureString)
```

To make a self-signed certificate for testing:

```powershell
New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=DesktopSort' -CertStoreLocation Cert:\CurrentUser\My -KeyLength 3072 -NotAfter (Get-Date).AddYears(5)
```

In GitHub Actions, the workflow signs when the repository secrets `SIGNING_PFX_BASE64` (the `.pfx` file,
base64-encoded) and `SIGNING_PFX_PASSWORD` are set. Without them it builds unsigned.

Publishing a GitHub release runs the *Build* workflow, which attaches the artifacts to the release
if it doesn't have any yet. Every push and pull request is built as well.

Settings are stored in `%APPDATA%\DesktopSort\settings.json`, and the log is in `log.txt` in the same folder.

Command-line options:

| Option | Effect |
|---|---|
| `--settings` | Start and open the settings window. |
| `--restore` | Put icons back where they were before DesktopSort first ran. Exit the app first. |
| `--exit` | Close the running copy. The installer uses this. |
| `--dump <file>` | Write every desktop icon with its position, action, and target area. Doesn't move anything. |

## License

[MIT](LICENSE)
