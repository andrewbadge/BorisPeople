# Building from source

## Prerequisites

- Windows 10 or 11, x64.
- The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- Visual Studio 2026 with the **Windows application development** workload and the
  **MSVC Build Tools for x64/x86** component (the Windows App SDK build needs the C++ tools).
- To open the installer project in Visual Studio: the
  [HeatWave](https://marketplace.visualstudio.com/search?term=HeatWave&target=VS)
  extension. The command line needs nothing extra; WiX comes from NuGet.

## Build

The app:

```powershell
dotnet build BorisPeople/BorisPeople.csproj -c Release -p:Platform=x64
```

The MSI (it publishes a self-contained copy of the app first):

```powershell
dotnet build BorisPeople.Installer/BorisPeople.Installer.wixproj -c Release -p:Platform=x64
```

It is written to `BorisPeople.Installer\bin\x64\Release\BorisPeople.msi`. Building
`BorisPeople.slnx` builds both, the app first.

The version comes from `<Version>` in `Directory.Build.props`, and is stamped on both the app and
the MSI. Raise it for each release so the MSI upgrades the previous one.

WiX is pinned to 4.0.5: later versions require accepting the Open Source Maintenance Fee EULA.

## Run from Visual Studio

1. Open `BorisPeople.slnx`, set **BorisPeople** as the startup project, and choose the
   **BorisPeople (Unpackaged)** profile.
2. Give it the IDs: copy `BorisPeople/appsettings.example.json` to `BorisPeople/appsettings.json`
   and fill them in. That file is git-ignored and is never put in the MSI.

   ```json
   {
     "AzureAd": {
       "TenantId": "<your-tenant-id>",
       "ClientId": "<your-client-id>"
     }
   }
   ```

   Or skip it and enter them in the app's Settings, which saves them for your Windows account.
3. Run (F5).

## Demo mode

Start the app with `--demo` to show a made-up organisation (Contoso, 34 people) instead of your
directory:

```powershell
BorisPeople\bin\x64\Release\net10.0-windows10.0.19041.0\win-x64\BorisPeople.exe --demo
```

There is no sign-in and nothing is read from Microsoft Graph. Every name, email and phone number is
fictional (the phone numbers are from the ranges ACMA reserves for fiction). The demo includes a
guest, a disabled account and two shared mailboxes so the filters have something to hide.
Changes made in a demo session, filters or Settings, are not saved.

The screenshots in the README and in `docs/images` are taken from demo mode, so they show no real
people.
