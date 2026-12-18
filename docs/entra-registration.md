# Registering the app in Entra ID

Boris People signs users in with their Windows account and reads the directory through Microsoft Graph. Each organisation registers it once in its own tenant. The registration is a public client, so it needs no client secret or certificate.

## What you need

- An account that can create app registrations (Application Developer or above).
- An account that can grant tenant-wide admin consent (Privileged Role Administrator, Cloud Application Administrator or Global Administrator). Admin consent is needed because `User.Read.All` is an admin-only delegated permission.

## 1. Create the registration

1. In the [Microsoft Entra admin center](https://entra.microsoft.com), go to **Identity > Applications > App registrations > New registration**.
2. **Name:** `Boris People` (what users see if they are ever shown a sign-in prompt).
3. **Supported account types:** *Accounts in this organizational directory only (Single tenant)*.
4. **Redirect URI:** leave it empty for now. It needs the client ID, which you only get after registering.
5. Select **Register**.
6. On the **Overview** page, copy the **Application (client) ID** and the **Directory (tenant) ID**.

## 2. Add the broker redirect URI

The app signs in through the Windows broker (WAM), which only accepts a redirect URI built from the client ID.

1. Go to **Authentication > Add a platform > Mobile and desktop applications**.
2. In **Custom redirect URIs**, enter the URI below, with your client ID in place of `{client_id}`:

   ```
   ms-appx-web://microsoft.aad.brokerplugin/{client_id}
   ```

3. Select **Configure**.

Leave **Allow public client flows** set to *No*. The app uses only interactive and broker sign-in, not device code or username/password flows.

## 3. Add the Graph permission and grant consent

1. Go to **API permissions > Add a permission > Microsoft Graph > Delegated permissions**.
2. Select **User > User.Read.All**, then **Add permissions**.
3. Select **Grant admin consent for \<your tenant\>** and confirm. The status column should show a green tick.

`User.Read.All` is the only permission the app requests. It covers everything the app reads: the user list, contact details, profile photos, managers, the management chain and direct reports. The `User.Read` permission added by default can stay; it is harmless.

Because the permission is delegated, a user sees only what their own account can read in the directory.

### Optional permissions

Three more delegated permissions each turn on one extra on the contact card. Add whichever you want
the same way, and grant admin consent for them. The app never asks users for them: without consent,
that extra simply doesn't show, and everything else works as before.

| Permission | Turns on |
|---|---|
| **Presence > Presence.Read.All** | A Teams availability dot (available, busy, away, offline) on the avatars of the person, their reporting line and their direct reports |
| **Mail > Mail.Read** | Their automatic reply: "Out of office until Mon 5 Jan" and its message. Graph's mail tips need this permission, but the app reads no mail with it |
| **Calendars > Calendars.ReadBasic** | Their local time ("9:14 PM · 1 h behind"), from the time zone of their working hours, when it differs from yours |

Users pick these up the next time the app starts after consent is granted.

## 4. Give the IDs to the app

The app needs the tenant ID and client ID from step 1.

| Where it runs | How to set the IDs |
|---|---|
| Installed (MSI) | `msiexec /i BorisPeople.msi TENANTID=<tenant-id> CLIENTID=<client-id> /qn` writes them to `HKCU\Software\BorisPeople` for the user installing it. To lock them for everyone, push them to `HKLM\SOFTWARE\BorisPeople` with Intune or Group Policy. |
| Intune | Line-of-business app with `TENANTID=<tenant-id> CLIENTID=<client-id> /qn` as the command-line arguments, or a Win32 app with the full `msiexec` command. |
| Per user, from the app | Open **Settings** (gear button), enter both IDs and save. They are stored in `HKCU\Software\BorisPeople` and used when HKLM has no values. The app offers this on launch if nothing is configured. |
| From source | Copy `BorisPeople/appsettings.example.json` to `BorisPeople/appsettings.json` and fill in `TenantId` and `ClientId`. The file is git-ignored. |

On upgrade, the installer keeps the existing registry values if no IDs are passed. More in
[Install](install.md) and [Configuration](configuration.md).

## 5. Check it works

Start the app on an Entra-joined device. It should sign in without a prompt and list your users.

| Symptom | Likely cause |
|---|---|
| "Application Not Configured" screen | No IDs in `HKLM\SOFTWARE\BorisPeople`, `HKCU\Software\BorisPeople` (the installer or the Settings dialog) or `appsettings.json`. Use **Open Settings** to enter them. |
| `AADSTS50011` (redirect URI mismatch) | The broker redirect URI is missing, or it contains a different client ID. |
| `AADSTS65001` (consent required), or a consent prompt users can't approve | Admin consent for `User.Read.All` has not been granted. |
| `AADSTS700016` (application not found) | Wrong client ID, or the registration is in a different tenant from the tenant ID. |
| A sign-in prompt on every start | The device is not Entra-joined or registered, so the broker has no Windows account to use. |
