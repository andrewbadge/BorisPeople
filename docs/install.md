# Install

`BorisPeople.msi` installs Boris People for the user who runs it, without administrator rights. It
is self-contained: the .NET 10 runtime and the Windows App SDK are inside it, so the PC needs
nothing else. Windows 10 or 11, x64.

Before installing, an administrator registers the app in Entra ID once for the organisation. See
[Registering the app in Entra ID](entra-registration.md). That gives you the two IDs the app needs:
the **Directory (tenant) ID** and the **Application (client) ID**.

Download `BorisPeople-<version>.msi` from the
[latest release](https://github.com/andrewbadge/BorisPeople/releases/latest). The commands below call
it `BorisPeople.msi`: use the name of the file you downloaded.

## What the installer does

| What | Where |
|---|---|
| The app | `%LOCALAPPDATA%\Programs\BorisPeople\` |
| Start menu shortcut | **People** (also its name in Installed apps) |
| Starts at sign-in | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `BorisPeople` (unless `AUTOSTART=0`) |
| The IDs, if given | `HKCU\Software\BorisPeople`, values `TenantId` and `ClientId` |

It is a per-user install: no UAC prompt, and anyone can install, upgrade and uninstall it
themselves. Each user of a shared PC installs their own copy.

IDs passed to the installer can still be changed by the user in Settings. To lock them, push them to
`HKLM\SOFTWARE\BorisPeople` instead (for example with an Intune registry setting or Group Policy):
the app reads that first, and greys the fields out. See [Configuration](configuration.md).

## Installer options

| Property | Default | What it does |
|---|---|---|
| `TENANTID` | none | Directory (tenant) ID: a GUID, or a domain such as `contoso.onmicrosoft.com` |
| `CLIENTID` | none | Application (client) ID of the app registration |
| `AUTOSTART` | `1` | `0` to install without starting at sign-in |
| `AUTOUPDATE` | `Automatic` | `Notify` to only tell users about new versions, `Off` to never check (for example when Intune deploys updates) |

The IDs are only written when both are given. Without them, each user is asked for them the first
time the app opens (**Settings > Connection**, which links to the setup guide), and they are saved for
that user only. See [Configuration](configuration.md).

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

Assign it to users, and install it in the user context, since it installs per user.

## Upgrades

The app checks GitHub Releases once a day (a day after the last check, give or take up to two
hours at random) and by default installs a new version itself: it downloads the MSI, checks it
against the release's SHA-256, waits until the window isn't in the foreground, then installs it
silently and starts again minimised. The installer log is `%TEMP%\BorisPeople-update.log`. Users
pick **Install automatically**, **Notify me only** or **Off** in **Settings > About**; `AUTOUPDATE`
sets it at install time. Only an installed copy updates itself, never one built from source or
started with `--demo`. If Intune deploys new versions, pass `AUTOUPDATE=Off`.

To update by hand, install the newer MSI over the top; it replaces the old version. If `TENANTID` and `CLIENTID` are
not passed, the values already in `HKCU\Software\BorisPeople` are kept.

**From 1.0.0:** version 1.0.0 installed per machine, and a per-user install can't replace it. Uninstall
1.0.0 first (it needs administrator rights), then install the new version.

If the app is running when an upgrade starts, the installer asks for it to be closed. Closing the
window normally only minimises it, so quit it with <kbd>Ctrl</kbd>+<kbd>Q</kbd> (or **Exit** on the
tray icon's menu) first.

## Uninstall

From **Settings > Apps > Installed apps**, or:

```cmd
msiexec /x BorisPeople.msi /qn
```

This removes the app, the shortcut, the sign-in entry and the IDs. The user's other settings
(`HKCU\Software\BorisPeople`) and logs (`%LOCALAPPDATA%\BorisPeople\logs`) are left behind.
