# How it works

## Sign-in

Boris People is a public client (no secret, no certificate) that signs in with MSAL
(`Microsoft.Identity.Client`) through the Windows account broker (WAM):

1. It first tries a silent sign-in as the account already signed in to Windows
   (`PublicClientApplication.OperatingSystemAccount`).
2. If that needs the user (first use, MFA, consent), it shows the standard Windows sign-in prompt.

The token is for Microsoft Graph with the delegated `User.Read.All` permission, so the app sees
exactly what the signed-in user is allowed to see. It never writes to the directory.

## Microsoft Graph calls

| Need | Call |
|---|---|
| All users (paged, 999 a page) | `GET /users` |
| Fields | `$select=id,accountEnabled,userType,assignedLicenses,displayName,mail,userPrincipalName,jobTitle,department,businessPhones,mobilePhone,officeLocation` |
| Management chain | `GET /users/{id}?$expand=manager($levels=max)&$count=true` with header `ConsistencyLevel: eventual` |
| Direct reports (one level) | `GET /users/{id}/directReports` |
| Photo | `GET /users/{id}/photo/$value` |
| Test connection (Settings) | `GET /users?$top=1&$select=id` |

The whole list loads at start-up and on **Refresh** (and on the auto-refresh timer, hourly by
default). Opening a person loads their reporting line, direct reports and photos.

## Actions

| Button | Opens |
|---|---|
| Email | `mailto:<mail>`: your default mail app |
| Call | `tel:<number>` (mobile first, then business phone): your default calling app, such as Teams or Phone Link |
| Chat in Teams | `https://teams.microsoft.com/l/chat/0/0?users=<userPrincipalName>` |
| Copy email | The clipboard |

## What it stores

- **Nothing from the directory is saved to disk.** Users and photos are held in memory while the
  app runs.
- Settings and the IDs: the registry ([Configuration](configuration.md)).
- The sign-in token: the Windows account broker's own token store.
- Logs: `%LOCALAPPDATA%\BorisPeople\logs`, which hold counts and errors, not directory data.

## The code

| File | What it does |
|---|---|
| `Services/AuthService.cs` | MSAL and the Windows broker |
| `Services/GraphService.cs` | The Graph calls above, behind `IDirectoryService` |
| `Services/DemoDirectory.cs` | The made-up organisation for `--demo` ([Building](building.md#demo-mode)) |
| `Services/ConfigurationService.cs` | The IDs and per-user settings |
| `MainWindow.xaml(.cs)` | The large and compact views, filters, actions, closing behaviour |
| `SettingsDialog.xaml(.cs)` | The Settings window: Connection, Directory, Appearance and About |
| `Avatar.cs` | Coloured initials, replaced by the photo when it loads |
| `TrayIcon.cs` | The system tray icon (Win32 `Shell_NotifyIcon`) |
| `Services/SeasonalTheme.cs` | Which season it is (Christmas, New Year, Easter, Halloween) and the `--season` switch |
| `*Theme.xaml`, `Assets/BorisPeople*.ico` | Each season's colours, and the app icon in its hat |
