# Directory Viewer

Windows desktop app (WinUI 3 / .NET 8) that shows Entra ID users, their contact details, and reporting relationships using Microsoft Graph.

## Features

- **Single Sign-On via Windows Broker (WAM)**: Uses `Microsoft.Identity.Client` and `Microsoft.Identity.Client.Broker` (`PublicClientApplication.OperatingSystemAccount`) with interactive fallback.
- **3-Column Split View + Org Tree**:
  - **Left pane**: Searchable, department-filterable directory of Entra ID users (`GET /users`).
  - **Center pane**: Full contact card (`displayName`, `mail`, `jobTitle`, `department`, `businessPhones`, `mobilePhone`, `officeLocation`), profile photo (`GET /users/{id}/photo/$value`), and clickable immediate manager (`GET /users/{id}/manager`).
  - **Right pane**: Full upward management chain (`GET /users/{id}?$expand=manager($levels=max)&$count=true` with `ConsistencyLevel: eventual`) and one-level direct reports (`GET /users/{id}/directReports`). Click any person in the chain or direct reports to navigate to them.
- **Registry + `appsettings.json` Configuration**:
  - Installed builds read `HKLM\SOFTWARE\DirectoryViewer` (`TenantId` and `ClientId`).
  - Local development builds fall back to `appsettings.json` (git-ignored).
  - Displays a clear "Application Not Configured" setup screen if both are missing.

## Project Structure

- `DirectoryViewer.sln` – Visual Studio 2022 solution (`x64`)
- `src/DirectoryViewer/` – WinUI 3 (.NET 8) Windows desktop application
  - `Services/ConfigurationService.cs` – Reads `HKLM\SOFTWARE\DirectoryViewer` with fallback to `appsettings.json`
  - `Services/AuthService.cs` – MSAL + Windows Broker authentication
  - `Services/GraphService.cs` – Microsoft Graph REST calls for users, photos, manager, management chain, and direct reports
  - `MainWindow.xaml` / `MainWindow.xaml.cs` – 3-column split view UI
- `installer/DirectoryViewer.Installer/` – WiX v4+ MSI installer project (`Package.wxs`)

## App registration

Each organisation creates its own. An Entra-joined device provides single sign-on, but a registration is still required.

1. Entra admin center > App registrations > New registration (single tenant).
2. Authentication > Add a platform > Mobile and desktop applications.
3. Add redirect URI: `ms-appx-web://microsoft.aad.brokerplugin/{client_id}`
4. API permissions > Microsoft Graph > Delegated > `User.Read.All`.
5. Grant admin consent.
6. Note the Application (client) ID and Directory (tenant) ID.

No client secret or certificate is needed.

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

Installed copies read `HKLM\SOFTWARE\DirectoryViewer`. Developers running from source can copy `src/DirectoryViewer/appsettings.example.json` to `src/DirectoryViewer/appsettings.json` (which is excluded via `.gitignore`):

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
- .NET 8 SDK and Visual Studio 2022 with the **Windows application development** workload.

Build the application:

```powershell
dotnet build src/DirectoryViewer/DirectoryViewer.csproj -c Release -p:Platform=x64
```

Build the MSI installer (`DirectoryViewer.msi`):

```powershell
dotnet build installer/DirectoryViewer.Installer/DirectoryViewer.Installer.wixproj -c Release -p:Platform=x64
```

## Silent install & Intune

Install silently and populate `HKLM\SOFTWARE\DirectoryViewer`:

```cmd
msiexec /i DirectoryViewer.msi TENANTID=<guid> CLIENTID=<guid> /qn
```

For Microsoft Intune, deploy as a line-of-business app with `TENANTID=<guid> CLIENTID=<guid> /qn` as command-line arguments, or wrap as a Win32 app using the full `msiexec` command. Existing `TenantId` and `ClientId` values in the registry are preserved automatically on upgrade if no parameters are passed.
