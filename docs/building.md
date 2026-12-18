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

WiX is pinned to 4.0.5: later versions require accepting the Open Source Maintenance Fee EULA.

## Versions and releases

The version is `<Version>` in `Directory.Build.props`: one `major.minor.patch` value, stamped on
the exe and the MSI, and used as the release tag (`v1.2.0`).

**Every PR that changes the app raises it.** Raise the minor number for a new feature
(`1.2.0` → `1.3.0`) and the patch number for a fix (`1.2.0` → `1.2.1`). The **Build** workflow's
*Version raised* check fails a PR that changes `BorisPeople/` or `BorisPeople.Installer/` without a
higher version than `main`; changes to docs and workflows don't need one. A higher version is also
what lets the MSI upgrade a copy that is already installed.

### GitHub Actions

| Workflow | When | What it does |
|---|---|---|
| **Build** (`build.yml`) | Every push to `main` and PR into `main` | Builds the app and the MSI and checks the MSI (exe, icon, no `appsettings.json`, per-user). On PRs it also checks the version was raised, and keeps the MSI for 7 days: download it from the run's **Summary** page, under **Artifacts**, to try the change before merging |
| **Release** (`release.yml`) | By hand: **Actions → Release → Run workflow** | Reads the version, refuses one that is already tagged or not higher than the last release, builds and checks the MSI, and publishes a GitHub Release `v<version>` with `BorisPeople-<version>.msi` attached and the merged PRs listed |

To release: merge the PRs, then run **Release**. Tick **prerelease** for a test build, or **force**
to publish a version that isn't higher than the last one (the MSI then won't upgrade older copies).

**Dependabot** (`.github/dependabot.yml`) opens weekly PRs for NuGet package and GitHub Actions
updates (MSAL and the Windows App SDK grouped; WiX left pinned). The Build workflow checks each one;
nothing merges automatically. Dependabot can't raise the version, so its PRs skip the version check:
if a release would only carry dependency updates, raise the patch number first.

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

### Seasonal themes

The app dresses up for Christmas (December), New Year (1–7 January), Easter (Good Friday to Easter
Monday) and Halloween (24–31 October), unless **Settings > Appearance > Seasonal themes** is off.
To see one any time of year, add `--season` with `christmas`, `newyear`, `easter` or `halloween`
(or `none` for the plain look), which overrides both the date and the setting:

```powershell
BorisPeople\bin\x64\Release\net10.0-windows10.0.19041.0\win-x64\BorisPeople.exe --demo --season christmas
```

The screenshots in the README and in `docs/images` are taken from demo mode, so they show no real
people.
