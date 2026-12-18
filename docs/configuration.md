# Configuration

## The tenant and client IDs

The app needs the **Directory (tenant) ID** and **Application (client) ID** of your Entra app
registration ([how to create it](entra-registration.md)). It reads them from the first of these
that has both:

| Order | Where | Set by | In Settings |
|---|---|---|---|
| 1 | `HKLM\SOFTWARE\BorisPeople` (`TenantId`, `ClientId`) | IT, with an Intune registry setting or Group Policy | Greyed out: set by your administrator |
| 2 | `HKCU\Software\BorisPeople` (`TenantId`, `ClientId`) | The installer (`TENANTID`/`CLIENTID`), or the user in **Settings > Connection** | Editable |
| 3 | `appsettings.json` next to the exe | Developers running from source ([Building](building.md)) | Editable (saving writes to 2) |

If none has them, the app offers to open Settings when it starts. **Settings > Connection** says
your IT admins will have to provide the IDs, and links to [the setup guide](entra-registration.md).
The IDs are masked and can't be copied out.

## Per-user settings

Everything a user chooses is saved in `HKCU\Software\BorisPeople`:

| Value | Set from | Values |
|---|---|---|
| `StatusFilter` | Filter pill, Settings > Directory | `Active` (default), `Disabled`, `All` |
| `HideGuests` | Filter pill, Settings > Directory | `True` (default) / `False` |
| `LicensedOnly` | Filter pill, Settings > Directory ("Show shared mailboxes" off) | `True` (default) / `False` |
| `DepartmentFilter` | Department pill, Settings > Directory | A department, or `All departments` |
| `AutoRefreshMinutes` | Settings > Directory | `60` (default), `15`, `0` (on launch only) |
| `PhotoRefreshHours` | Settings > Directory | How long a profile photo is kept before it is fetched again: `24` (default), `1`, `168`, `0` (until the app restarts). **Refresh** always fetches them again |
| `Theme` | Settings > Appearance | `System` (default), `Light`, `Dark` |
| `SeasonalThemes` | Settings > Appearance, or the MSI's `SEASONALTHEMES` | `True` (default) / `False` |
| `DefaultView` | Settings > Appearance | `Large` (default), `Compact` |
| `ShowPhotos` | Settings > Appearance | `True` (default) / `False` |
| `GalleryShowAll` | The gallery's "Include people without a photo" | `True` / `False` (default: photos only) |
| `CloseAction` | Settings > Appearance | `Taskbar` (default), `Tray`, `Exit` |
| `AutoUpdate` | Settings > About, or the MSI's `AUTOUPDATE` | `Automatic` (default), `Notify`, `Off` |
| `NextUpdateCheck` | Set by the app | When the next daily update check is due (UTC) |

### Filters

- **Active / Disabled / All** use the account's `accountEnabled`.
- **Hide guests** hides `userType` Guest (people invited from other organisations).
- **Licensed only** hides accounts with no licence: shared, room and equipment mailboxes, and
  service accounts. Microsoft Graph has no "shared mailbox" flag, so this is the closest test.

### Closing the window

| `CloseAction` | The window's close button |
|---|---|
| `Taskbar` | Minimises to the taskbar |
| `Tray` | Hides the window and shows an icon in the system tray: click it to reopen, right-click for **Open** or **Exit** |
| `Exit` | Quits |

<kbd>Ctrl</kbd>+<kbd>Q</kbd> always quits.

### Large and compact

**Compact** is a 420-pixel-wide window with just the list; picking someone shows their card in its
place. Maximising the compact window switches to the large view, and restoring it goes back.
`DefaultView` is the view the app opens in.

### Gallery

**Gallery** in the header swaps the list for photo tiles with names, using the same search and
filters. It shows only people with a photo unless **Include people without a photo** is ticked
(`GalleryShowAll`); photos load in the background, four at a time, and people appear as theirs
arrives. Clicking someone opens their card: in the large view the gallery closes to show it, in
compact the card swaps in over the gallery and **All people** goes back to it. The gallery is
unavailable while profile photos are turned off.

## Logging

The app logs to `%LOCALAPPDATA%\BorisPeople\logs\BorisPeople-<date>.log`, one file a day, kept for
14 days. It records start-up, the configuration source, how many users loaded, and errors with
their details. To log more, change `minlevel` in `nlog.config` next to the exe (for example to
`Debug`).

## Settings sections

| Section | What it holds |
|---|---|
| **Connection** | Connection status and **Test connection**, the tenant and client IDs, and a link to the setup guide |
| **Directory** | The filters the app opens with, the department, shared mailboxes, auto-refresh, how often profile photos are fetched again |
| **Appearance** | Theme, default view, profile photos, what closing the window does |
| **About** | The installed version, how updates are installed, and links to the source code, releases and issue tracker |
