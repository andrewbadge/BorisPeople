<div align="center">

# Boris People

**A fast Windows people directory for Microsoft 365: find anyone in your organisation, see how to reach them, and who they work with.**

[![Release](https://img.shields.io/github/v/release/andrewbadge/BorisPeople?label=release)](https://github.com/andrewbadge/BorisPeople/releases/latest)
[![Build](https://img.shields.io/github/actions/workflow/status/andrewbadge/BorisPeople/build.yml?branch=main&label=build)](https://github.com/andrewbadge/BorisPeople/actions/workflows/build.yml)
![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
![WinUI](https://img.shields.io/badge/WinUI-3-0F6CBD)
![Microsoft Graph](https://img.shields.io/badge/Microsoft%20Graph-v1.0-F25022)
[![Licence](https://img.shields.io/badge/licence-GPL--3.0--or--later-blue)](LICENSE)

[Features](#features) ·
[Quick start](#quick-start) ·
[Install](docs/install.md) ·
[App registration](docs/entra-registration.md) ·
[Configuration](docs/configuration.md) ·
[How it works](docs/how-it-works.md) ·
[Build from source](docs/building.md) ·
[License](docs/license.md)

</div>

---

Boris People reads your organisation's Entra ID (Azure AD) directory through Microsoft Graph and
shows everyone in one window: search by name, title or email, filter by department, and open a
person to see their contact details, who they report to, and who reports to them. One click emails,
calls or starts a Teams chat.

- **Signs in with your Windows account.** No extra password: it uses the account you are already
  signed in to Windows with.
- **Large or compact.** A three-column view for a big screen, or a narrow window that sits beside
  your work.
- **Photo gallery.** Faces and names at a glance; click one to open their card.
- **Sensible filters, remembered.** Hide disabled accounts, guests and shared mailboxes by default;
  your choices are kept between sessions.
- **Stays out of the way.** Starts at sign-in, and closing it minimises it (or hides it in the
  system tray, if you prefer).
- **Keeps itself up to date.** Checks GitHub once a day and installs new versions while you're not
  using it, or only tells you, or doesn't check: your choice, or your IT team's.

### Features

<!-- Screenshots use the built-in demo organisation (--demo), so no real people are shown.
     An HTML table rather than Markdown so the two columns keep their own image widths. -->
<table>
<tr>
<td colspan="2" valign="top"><img src="docs/images/large-light.png" alt="The large view: a letter-grouped people list on the left, Ethan Brooks's contact card in the middle with Email, Call, Chat in Teams and Copy email buttons, and his reporting line and direct reports on the right"><br><b>Large view.</b> The people list, a contact card, and the organisation: the full reporting line up to the top, and direct reports. Click anyone in it to open them.</td>
</tr>
<tr>
<td width="50%" valign="top"><img src="docs/images/compact-list.png" alt="The compact view: a narrow window with a search box, a 3 filters pill, a department pill and the people list" width="300"><br><b>Compact view.</b> A narrow window with just the list. Maximise it and it opens out into the large view.</td>
<td width="50%" valign="top"><img src="docs/images/compact-person.png" alt="The compact view showing Ethan Brooks: contact details, Reports to Liam Carter, and three direct reports" width="300"><br><b>A person, compact.</b> Pick someone and their card takes the list's place, with icon buttons to email, call, chat or copy their address.</td>
</tr>
<tr>
<td colspan="2" valign="top"><img src="docs/images/large-dark.png" alt="The large view in the dark theme"><br><b>Light, dark or your Windows setting.</b> Every value has a copy button on hover.</td>
</tr>
<tr>
<td width="50%" valign="top"><img src="docs/images/settings-connection.png" alt="Settings, Connection section: Connected to contoso.com, 34 users synced, and the masked tenant and client IDs" width="400"><br><b>Connection.</b> Shows whether it's connected, with a connection test. The tenant and client IDs, which your IT admins provide, are masked, with a link to the setup guide.</td>
<td width="50%" valign="top"><img src="docs/images/settings-directory.png" alt="Settings, Directory section: default user filter, department, show shared mailboxes, and auto-refresh" width="400"><br><b>Directory.</b> Who appears when the app opens, and how often it refreshes.</td>
</tr>
<tr>
<td width="50%" valign="top"><img src="docs/images/settings-appearance.png" alt="Settings, Appearance section: theme cards, default view, profile photos, and what closing the window does" width="400"><br><b>Appearance.</b> Theme, the view it opens in, profile photos or initials, and what closing the window does: minimise to the taskbar, hide in the system tray, or quit. <kbd>Ctrl</kbd>+<kbd>Q</kbd> always quits.</td>
<td width="50%" valign="top"><img src="docs/images/settings-about.png" alt="Settings, About section: Boris People version 1.1.0, and links to the source code, releases and issue tracker" width="400"><br><b>About.</b> The installed version, with links to the source code, releases and the issue tracker.</td>
</tr>
</table>

### Why Boris?

Boris is a spoodle, the dog of the author, [Andrew Badge](https://github.com/andrewbadge), and the
namesake of the Boris family of small Windows tools, alongside
[BorisCodeStatus](https://github.com/andrewbadge/BorisCodeStatus).

## Quick start

**Requirements:** Windows 10 or 11 (x64), and a Microsoft 365 / Entra ID organisation. Nothing else:
the installer includes everything the app needs.

1. **Register the app in Entra ID** (an administrator, once per organisation). It needs one
   delegated permission, `User.Read.All`, and no secret (three optional ones add presence,
   out of office and local time to the contact card). See
   [Registering the app in Entra ID](docs/entra-registration.md).
2. **Install the MSI.** IT can push it with the IDs built in, so users never see a setup
   step:
   ```cmd
   msiexec /i BorisPeople.msi TENANTID=<tenant-id> CLIENTID=<client-id> /qn
   ```
   Or run it yourself (no administrator rights needed: it installs for you only) and enter the
   IDs when the app asks. See [Install](docs/install.md) for Intune, RMM tools such as Action1, and
   the other options.
3. **Open People** from the Start menu. It signs in with your Windows account and loads the
   directory. From then on it starts when you sign in.

Download `BorisPeople-<version>.msi` from the
[latest release](https://github.com/andrewbadge/BorisPeople/releases/latest), or build it yourself
with [Building from source](docs/building.md).

## Documentation

| Page | What it covers |
|---|---|
| [Install](docs/install.md) | The MSI, silent install, Intune and RMM tools (Action1), installer options, upgrades and uninstalling |
| [Registering the app in Entra ID](docs/entra-registration.md) | The app registration, its one permission, and where the IDs go |
| [Configuration](docs/configuration.md) | Where the IDs come from, what is saved per user, the Settings sections, closing behaviour, logging |
| [How it works](docs/how-it-works.md) | Sign-in, the Microsoft Graph calls, and what the app stores |
| [Building from source](docs/building.md) | Prerequisites, building the app and the MSI, versions and releases, the GitHub Actions workflows, running from Visual Studio, demo mode |
| [License](docs/license.md) | GPL-3.0-or-later, third-party components, trademarks |

## Repository layout

| Path | What it holds |
|---|---|
| [`BorisPeople/`](BorisPeople) | The WinUI 3 app (.NET 10) |
| [`BorisPeople.Installer/`](BorisPeople.Installer) | The WiX 4 MSI installer |
| [`docs/`](docs) | Everything linked above, and the screenshots |
| [`.github/`](.github) | The Build and Release workflows, and Dependabot |
| `BorisPeople.slnx` | The Visual Studio solution |
| `Directory.Build.props` | Shared build settings and the version stamped on the app and the MSI |
| `LICENSE` | The GNU General Public License v3, which the MSI installs beside the app as `LICENSE.txt` |
