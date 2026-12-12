# Install

`BorisPeople.msi` installs Boris People for every user of the PC. It is self-contained: the .NET 10
runtime and the Windows App SDK are inside it, so the PC needs nothing else. Windows 10 or 11, x64.

Before installing, an administrator registers the app in Entra ID once for the organisation. See
[Registering the app in Entra ID](entra-registration.md). That gives you the two IDs the app needs:
the **Directory (tenant) ID** and the **Application (client) ID**.

## What the installer does

| What | Where |
|---|---|
| The app | `C:\Program Files\BorisPeople\` |
| Start menu shortcut | **Boris People** |
| Starts at sign-in, for every user | `HKLM\Software\Microsoft\Windows\CurrentVersion\Run`, value `BorisPeople` (unless `AUTOSTART=0`) |
| The IDs, if given | `HKLM\SOFTWARE\BorisPeople`, values `TenantId` and `ClientId` |

It is a per-machine install, so it needs administrator rights (a UAC prompt when run by hand).

## Installer options

| Property | Default | What it does |
|---|---|---|
| `TENANTID` | none | Directory (tenant) ID: a GUID, or a domain such as `contoso.onmicrosoft.com` |
| `CLIENTID` | none | Application (client) ID of the app registration |
| `AUTOSTART` | `1` | `0` to install without starting at sign-in |

The IDs are only written when both are given. Without them, each user is asked for them the first
time the app opens, and they are saved for that user only. See [Configuration](configuration.md).

## Silent install

```cmd
msiexec /i BorisPeople.msi TENANTID=<tenant-id> CLIENTID=<client-id> /qn
```

Add `AUTOSTART=0` to leave out starting at sign-in. Users can also turn that off themselves in
**Settings > Apps > Startup** or Task Manager.

## Intune

Either:

- **Line-of-business app:** upload `BorisPeople.msi` and put
  `TENANTID=<tenant-id> CLIENTID=<client-id> /qn` in the command-line arguments, or
- **Win32 app:** wrap the MSI and use the full `msiexec` command above as the install command.
  Detection: the MSI product code.

Assign it to devices, since it installs per machine.

## Upgrades

Install the newer MSI over the top; it replaces the old version. If `TENANTID` and `CLIENTID` are
not passed, the values already in `HKLM\SOFTWARE\BorisPeople` are kept.

If the app is running when an upgrade starts, the installer asks for it to be closed. Closing the
window normally only minimises it, so quit it with <kbd>Ctrl</kbd>+<kbd>Q</kbd> (or **Exit** on the
tray icon's menu) first.

## Uninstall

From **Settings > Apps > Installed apps**, or:

```cmd
msiexec /x BorisPeople.msi /qn
```

This removes the app, the shortcut, the sign-in entry and the `HKLM` IDs. Each user's own settings
(`HKCU\Software\BorisPeople`) and logs (`%LOCALAPPDATA%\BorisPeople\logs`) are left behind.
