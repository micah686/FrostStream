# Authentication and profiles

Open **Settings → Administration → Authentication** as the administrator. Lite starts in **None** with its existing Admin profile. Full starts with **OIDC → Rauthy · bundled directory**. The configured OpenFGA bootstrap administrator group and bootstrap owners can change this setting in Full.

Choose a card to edit a method. **Save** stores an inactive method for later or applies edits to the active method. **Activate** validates, saves and switches methods. Changing the active configuration ends existing browser sessions and invalidates previously issued cast and podcast links. Sign in again and issue new links where needed.

The settings live in the encrypted Lite secret store or Full’s OpenBao store. Keep the corresponding keys and secret backups. The UI updates the running WebAPI immediately. Run a single WebAPI instance for these settings. The process holds the current configuration, passkey challenges and recovery receipts in memory. Full still provisions its bundled services and uses the stack’s original Rauthy client when the bundled directory is selected.

## Profiles

The first local profile administers the server. Other local profiles have viewing and personal library access. Profile names can change without changing ownership. Adding, renaming or removing profiles applies across the local methods, mapped SSO and proxy login. Removing a profile removes access and leaves its data in storage. A new profile with the same name gets a new identity.

The bundled directory keeps its existing accounts, grants and login flow separate. Switching away disables bundled browser and bearer authentication. Returning to the bundled directory restores access through those accounts. Local profiles never inherit directory accounts based on matching names.

- **None** automatically selects the only profile or shows a picker. Anyone who can reach the service can select the administrator. Restrict network access before using this mode.
- **Shared login + profiles** accepts a household password, a passkey or either. Set an optional username for password login. Register passkeys on the HTTPS hostname people will use, or on localhost during development. Save the new key before leaving the page. Everyone who signs in can select any profile.
- **Login per profile** uses each profile name as its login. Enter or generate a separate password for each profile and copy generated values before saving. Use **Switch profile** to sign out and select another login. Use this mode or identity mapping when profiles require isolation.

## OIDC

Select a template and replace the sample domain, realm or application slug. Register a confidential authorization-code client with PKCE and the **exact redirect URI** shown in FrostStream. The built-in directory uses `/auth/callback`. Independently configured clients use `/auth/oidc/callback`.

| Template | Example issuer |
| --- | --- |
| Rauthy | `https://id.example.com/auth/v1/` |
| [Authentik](https://docs.goauthentik.io/add-secure-apps/providers/oauth2/) | `https://id.example.com/application/o/froststream/` |
| [Keycloak](https://www.keycloak.org/securing-apps/oidc-layers) | `https://id.example.com/realms/froststream` |
| Pocket ID | `https://id.example.com` |

**Identity** matches one ID token claim to one profile. Prefer the stable subject claim `sub`. Enter a unique value for every profile, including the administrator. Unknown identities cannot sign in. **Gateway** gives everyone admitted by the provider access to the entire picker, including the administrator. Restrict access at the provider accordingly.

**Test connection** verifies discovery, issuer and signing keys. Test the actual login immediately after activation. If it fails, open `/signin` in the activating browser and choose **Restore previous sign-in settings** within ten minutes. The recovery option expires on administrator sign-in, a subsequent configuration write or a restart. Custom SSO sessions last eight hours. An optional logout URL can send the browser to the provider after local logout.

## Proxy header

Use a trusted reverse proxy that authenticates each request, including requests for `/api`, `/auth` and `/stream`. Block direct access to backend ports. Strip incoming copies of both headers and set them at the trusted proxy after authentication.

1. Choose a username header. The presets use `Remote-User` for Authelia, `X-authentik-username` for Authentik and `X-Auth-Request-User` for OAuth2 Proxy.
2. Set **Trusted peer IP** to the immediate peer WebAPI sees. This can be the frontend proxy. Forwarded client IP headers are ignored.
3. Generate a proxy key. Configure the proxy to inject it in `X-FrostStream-Proxy-Key`. Keep the key out of client responses and logs.
4. Map exact username header values to profiles. Open the settings page through the proxy as the mapped administrator before activating. FrostStream verifies the peer, key and administrator mapping on activation and checks the proxy identity on every request.
5. Set the proxy logout URL if available. The proxy controls the session.

Provider client secrets, proxy keys and passwords are write-only. A blank credential field retains an existing credential for the same configuration. Changing an OIDC issuer or client ID requires re-entering its secret.
