# Full security

Full starts with the bundled Rauthy integration described below. Both editions support [UI-managed browser authentication](../../../docs/authentication.md). Full retains OpenFGA authorization in every mode. For the issuer, client, directory key and proxy settings see the [deployment guide](DEPLOYMENT.md).

## Bundled Rauthy request identity

Both JWT bearer and BFF access tokens must match the configured issuer, RS256 signing keys, lifetime, API audience, authorized client and Bearer purpose. The OIDC identity and the access token must identify the same person. The protected NATS ticket stores the external subject alongside its FrostStream binding. Refresh checks that binding and retains the original session deadline.

[Principal construction](Auth/RauthyPrincipalFactory.cs) checks UserInfo against the external subject and reads the current enabled account by ID. It keeps only distinct, valid groups present in both responses. A scoped empty array means no memberships. Missing UserInfo membership fails authentication. Provider roles do not confer privileges. DataBridge resolves the exact issuer and external subject to the stable application subject used for ownership and OpenFGA.

Every authenticated bearer or browser application request rechecks membership and reconciles OpenFGA before authorization. This costs live provider, DataBridge and OpenFGA requests. An outage blocks protected access. The unexpired protected ticket alone can still obtain a CSRF token and perform CSRF-protected local logout. The API removes the ticket before attempting provider discovery. Exclude callback parameters, logout response bodies and provider logout query strings from proxy logs and tracing.

## Directory and grants

The pinned Rauthy 0.38.3 OpenAPI schema exposes these paths relative to the issuer. Keep the [Swagger UI](https://sebadob.github.io/rauthy/swagger.html) disabled on public deployments.

| Path | Use |
| --- | --- |
| `users?page_size=100` | Filter names and emails locally. HTTP 200 returns the directory. HTTP 206 supplies `x-continuation-token` for the next `continuation_token` query. |
| `users/{id}` | Verify the account by exact ID, including enabled state. Resolve display names through the reverse identity map. |
| `groups` | Return valid OpenFGA group names. |
| `oidc/userinfo` | Send only the user's access token. The three directory paths use a separate Users and Groups read-only API key. |

Autocomplete accepts 2–128 characters, visits at most ten pages, checks at most twenty matching users and returns up to ten suggestions. On a lookup failure, enter the exact **FrostStream subject** or group name manually. A successful search can establish the same stable binding used on first login. Never link a user by email.

The configured administrator group and explicit bootstrap owner subjects receive the all-endpoints bundle. Other groups require grants. A failed membership read or write blocks the request. Revocations are applied before additions.

## Recovery and media links

See the [Full recovery guide](RECOVERY.md) for database, key and grant verification.

Sign in to issue a channel feed link with `POST /api/media/channels/{accountId}/audio/podcast-token` or reconnect a receiver with `POST /api/media/watch/{mediaGuid}/cast-token`. Use the normal authenticated, CSRF-protected clients. Treat the URLs as credentials. Full generates a process-local cast secret by default. Set a strong private `Cast__TokenSecret` consistently on WebAPI replicas if cast credentials must survive restarts or cross replicas.
