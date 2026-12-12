# Boris People

Windows desktop app (WinUI 3 / .NET 10) that shows Entra ID users, their contact details, and reporting relationships using Microsoft Graph.

## Features

- **Single Sign-On via Windows Broker (WAM)**: Uses `Microsoft.Identity.Client` and `Microsoft.Identity.Client.Broker` (`PublicClientApplication.OperatingSystemAccount`) with interactive fallback.
- **3-Column Split View + Org Tree**:
  - **Left pane**: Searchable, department-filterable directory of Entra ID users (`GET /users`).
  - **Center pane**: Full contact card (`displayName`, `mail`, `jobTitle`, `department`, `businessPhones`, `mobilePhone`, `officeLocation`), profile photo (`GET /users/{id}/photo/$value`), and clickable immediate manager (`GET /users/{id}/manager`).
  - **Right pane**: Full upward management chain (`GET /users/{id}?$expand=manager($levels=max)&$count=true` with `ConsistencyLevel: eventual`) and one-level direct reports (`GET /users/{id}/directReports`). Click any person in the chain or direct reports to navigate to them.
- **Configuration** (first found wins):
  - `HKLM\SOFTWARE\BorisPeople` (`TenantId` and `ClientId`), set by the MSI / Intune. Shown read-only in Settings.
  - `HKCU\Software\BorisPeople`, set from the in-app **Settings** dialog (gear button). The app offers to open it on launch if nothing is configured.
  - `appsettings.json` (git-ignored) for local development.
  - Filter choices (status, department, hide guests, licensed only) are remembered per user in `HKCU\Software\BorisPeople`.
- **Logging** with NLog to `%LOCALAPPDATA%\BorisPeople\logs\BorisPeople-<date>.log` (14 days kept). Change the level in `nlog.config` next to the exe.
- **Starts at sign-in** once installed (`HKLM\...\CurrentVersion\Run`). Install with `AUTOSTART=0` to leave it out; users can also turn it off in Settings > Apps > Startup.

## Project Structure

- `BorisPeople.slnx` – Visual Studio solution (`x64`)
- `Directory.Build.props` – shared build settings and the version stamped on the app and MSI
- `BorisPeople/` – WinUI 3 (.NET 10) Windows desktop application
  - `Services/ConfigurationService.cs` – Reads the IDs from HKLM, then HKCU (Settings dialog), then `appsettings.json`; stores per-user preferences
  - `Services/AuthService.cs` – MSAL + Windows Broker authentication
  - `Services/GraphService.cs` – Microsoft Graph REST calls for users, photos, manager, management chain, and direct reports
  - `MainWindow.xaml` / `MainWindow.xaml.cs` – 3-column split view UI
- `BorisPeople.Installer/` – WiX 4.0.5 MSI installer project (`Package.wxs`)

## App registration

Each organisation creates its own: a single-tenant public client with the broker redirect URI and delegated `User.Read.All` with admin consent. No client secret or certificate is needed. Step-by-step guide: [docs/entra-registration.md](docs/entra-registration.md).

## Graph calls

| Need | Call |
|---|---|
| All users (paged) | `GET /users` |
| Contact details | `$select=displayName,mail,jobTitle,department,businessPhones,mobilePhone,officeLocation` |
| Manager | `GET /users/{id}/manager` |
| Management chain | `GET /users/{id}?$expand=manager($levels=max)&$count=true` with header `ConsistencyLevel: eventual` |
| Direct reports (one level) | `GET /users/{id}/directReports` |
| Photo | `GET /users/{id}/photo/$value` |

## Configuration

Installed copies read `HKLM\SOFTWARE\BorisPeople`; otherwise users can enter the IDs in the app's **Settings** dialog (saved to `HKCU\Software\BorisPeople`). Developers running from source can copy `BorisPeople/appsettings.example.json` to `BorisPeople/appsettings.json` (which is excluded via `.gitignore`):

```json
{
  "AzureAd": {
    "TenantId": "<your-tenant-id>",
    "ClientId": "<your-client-id>"
  }
}
```

## Building on Windows

Prerequisites:
- .NET 10 SDK and Visual Studio 2026 with the **Windows application development** workload and the **MSVC Build Tools for x64/x86** component.

Build the application:

```powershell
dotnet build BorisPeople/BorisPeople.csproj -c Release -p:Platform=x64
```

Build the MSI installer (`BorisPeople.msi`):

```powershell
dotnet build BorisPeople.Installer/BorisPeople.Installer.wixproj -c Release -p:Platform=x64
```

## Silent install & Intune

Install silently and populate `HKLM\SOFTWARE\BorisPeople`:

```cmd
msiexec /i BorisPeople.msi TENANTID=<guid> CLIENTID=<guid> /qn
```

For Microsoft Intune, deploy as a line-of-business app with `TENANTID=<guid> CLIENTID=<guid> /qn` (add `AUTOSTART=0` to not start the app at sign-in) as command-line arguments, or wrap as a Win32 app using the full `msiexec` command. Existing `TenantId` and `ClientId` values in the registry are preserved automatically on upgrade if no parameters are passed.
