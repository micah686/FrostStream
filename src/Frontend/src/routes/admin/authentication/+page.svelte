<script lang="ts">
  import { onMount } from 'svelte';
  import { Check, KeyRound, Plus, ShieldCheck, Trash2 } from '@lucide/svelte';
  import { getJson, sendJson } from '#lib/api/http.js';
  import { type LoginMode, type LoginSettings, passkey } from '#lib/authentication.js';

  const methods = [
    ['None', 'None (local network)', 'Anyone who can reach FrostStream can pick a profile.'],
    ['Shared', 'Shared login + profiles', 'Sign in once with a household password or passkey, then switch freely.'],
    ['Profile', 'Login per profile', 'Each profile has a password. Switching requires another sign-in.'],
    ['Oidc', 'OIDC (SSO)', 'Use an OpenID Connect provider to sign in.'],
    ['Proxy', 'Proxy header (forward auth)', 'Match a trusted reverse proxy’s username to a profile.']
  ] as const;
  const providers = {
    Rauthy: 'https://id.example.com/auth/v1/',
    Authentik: 'https://id.example.com/application/o/froststream/',
    Keycloak: 'https://id.example.com/realms/froststream',
    'Pocket ID': 'https://id.example.com'
  };
  const headers = {
    Authelia: 'Remote-User',
    Authentik: 'X-authentik-username',
    'OAuth2 Proxy (Keycloak or Rauthy)': 'X-Auth-Request-User'
  };
  const url = '/api/auth/settings';
  let settings = $state<LoginSettings>();
  let mode = $state<LoginMode>('None');
  let password = $state('');
  let clearPassword = $state(false);
  let clientSecret = $state('');
  let proxyKey = $state('');
  let showKey = $state(false);
  let removed = $state<number[]>([]);
  let generated = $state<number[]>([]);
  let credential = $state('');
  let notice = $state('');
  let error = $state('');
  let busy = $state(false);
  let originalClient = $state('');
  const title = (mode: LoginMode) => methods.find(m => m[0] === mode)?.[1];

  async function load(selectActive = true) {
    const data = await getJson<LoginSettings>(url);
    if (selectActive) mode = data.mode;
    data.oidc.origin ||= location.origin;
    data.proxy.address ||= data.peer;
    originalClient = JSON.stringify([data.oidc.issuer, data.oidc.clientId]);
    settings = data;
    password = clientSecret = proxyKey = credential = '';
    clearPassword = showKey = false;
    generated = [];
    removed = [];
  }
  onMount(() => { void load().catch(e => error = e.message); });

  function preset(name: string) {
    if (!settings || !name) return;
    settings.oidc.bundled = name === 'bundled';
    if (Object.hasOwn(providers, name)) {
      settings.oidc = {
        bundled: false, issuer: providers[name as keyof typeof providers],
        scopes: name === 'Rauthy' ? 'openid profile email groups' : 'openid profile email',
        origin: location.origin, clientId: 'froststream', gateway: false, claim: 'sub', logoutUrl: ''
      };
      clientSecret = '';
    }
  }
  function randomKey() {
    return Array.from(crypto.getRandomValues(new Uint8Array(24)), b => b.toString(16).padStart(2, '0')).join('');
  }

  async function run(action: 'activate' | 'save' | 'test' | 'enroll') {
    if (!settings || busy) return;
    busy = true;
    error = notice = '';
    try {
      if (action === 'test') {
        await sendJson(url + '/test', 'POST', settings.oidc);
        notice = 'Discovery and signing keys verified. Sign in to check the client credentials and profile mapping.';
      } else if (action === 'enroll') {
        credential = await passkey(true);
        notice = 'Passkey ready. Save or activate to finish registration.';
      } else {
        const result = await sendJson<{ invalidate: boolean; mode: LoginMode }>(url, 'PUT', {
          revision: settings.revision, mode, activate: action === 'activate',
          profiles: settings.profiles.map(p => ({ ...p, password: mode === 'Profile' ? p.password : undefined })),
          ...(mode === 'Shared' && { username: settings.username, password, clearPassword, passkey: credential || null, removePasskeys: removed }),
          ...(mode === 'Oidc' && { oidc: settings.oidc, clientSecret }),
          ...(mode === 'Proxy' && { proxy: settings.proxy, proxyKey })
        });
        if (result.invalidate) {
          const destination = '/admin/authentication';
          location.replace(result.mode === 'Oidc' && !settings.oidc.bundled
            ? `/signin?returnTo=${encodeURIComponent(destination)}`
            : destination);
          return;
        }
        await load(false);
        notice = 'Configuration saved.';
      }
    } catch (e) { error = (e as Error).message; }
    finally { busy = false; }
  }
</script>

<svelte:head><title>Authentication · FrostStream</title></svelte:head>
<section class="space-y-6">
  <header>
    <h2 class="flex items-center gap-2 text-lg font-bold"><ShieldCheck class="size-5 text-primary" /> Authentication</h2>
    {#if settings}<p class="mt-1 text-sm text-base-content/70">Current method · <strong>{title(settings.mode)}</strong></p>{/if}
  </header>
  {#if settings}
    <fieldset class="space-y-3" disabled={busy}>
      <legend class="text-sm font-semibold">1. Choose a method</legend>
      <div class="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
        {#each methods as [value, label, hint]}
          <button type="button" aria-pressed={mode === value} onclick={() => { mode = value; notice = error = ''; }}
            class={['rounded-box border p-4 text-left text-sm transition-colors hover:border-primary',
              mode === value ? 'border-primary bg-primary/5' : 'border-base-300 bg-base-100']}>
            <span class="flex flex-wrap items-center justify-between gap-1 font-bold">{label}
              {#if settings.mode === value}<span class="flex items-center gap-1 text-xs text-primary"><Check class="size-3" /> Active</span>{/if}
            </span>
            <span class="mt-1.5 block text-xs leading-relaxed text-base-content/70">{hint}</span>
          </button>
        {/each}
      </div>
    </fieldset>
    <fieldset class="grid gap-4 rounded-box border border-base-300 bg-base-100 p-5 text-sm" disabled={busy}>
      <h3 class="font-semibold">2. Configure {title(mode)}</h3>
      {#if mode === 'None' || mode === 'Shared' || (mode === 'Oidc' && !settings.oidc.bundled && settings.oidc.gateway)}
        <p class="alert alert-warning text-sm">Anyone {mode === 'None' ? 'with network access' : 'who passes this login'} can select the administrator profile. Only use this on a trusted network or with trusted people.</p>
      {/if}
      {#if mode === 'Shared'}
        <label class="grid max-w-lg gap-1.5">Username (optional)
          <input class="input w-full" autocomplete="off" maxlength="64" bind:value={settings.username} />
        </label>
        <label class="grid max-w-lg gap-1.5">Household password
          <input class="input w-full" type="password" disabled={clearPassword} autocomplete="new-password"
            placeholder={settings.hasPassword ? 'Leave blank to keep the current password' : 'At least 10 characters'} bind:value={password} />
        </label>
        {#if settings.hasPassword}
          <label class="flex items-center gap-2"><input class="checkbox checkbox-sm" type="checkbox" bind:checked={clearPassword} onchange={() => password = ''} /> Remove password and use passkeys only</label>
        {/if}
        <div class="flex flex-wrap items-center justify-between gap-2 border-t border-base-300 pt-4">
          <strong>Passkeys</strong>
          <button class="btn btn-sm" disabled={!!credential} onclick={() => run('enroll')}><KeyRound class="size-4" /> Add passkey</button>
        </div>
        {#each settings.passkeys as created, i}
          <label class="flex flex-wrap items-center gap-2"><input class="checkbox checkbox-sm" type="checkbox" value={i} bind:group={removed} /> Remove passkey registered {new Date(created).toLocaleString()}</label>
        {:else}
          {#if !credential}<p class="text-base-content/60">No passkeys yet. Registration requires HTTPS or localhost.</p>{/if}
        {/each}
        {#if credential}<p>One new passkey pending <button class="link ml-2" onclick={() => credential = ''}>Discard</button></p>{/if}
      {:else if mode === 'Oidc'}
        <label class="grid max-w-lg gap-1.5">Provider template
          <select class="select w-full" onchange={event => preset(event.currentTarget.value)}>
            <option value="">Custom or saved configuration</option>
            {#if settings.bundled}<option value="bundled" selected={settings.oidc.bundled}>Rauthy · bundled directory</option>{/if}
            {#each Object.keys(providers) as name}<option value={name}>{name}</option>{/each}
            <option value="custom">Custom provider</option>
          </select>
        </label>
        {#if settings.oidc.bundled && settings.bundled}
          <p>Use the stack’s Rauthy directory, existing accounts and OpenFGA memberships. Choose another template to configure an independent client.</p>
          <p class="break-all font-mono text-xs">{settings.bundled.issuer} · {settings.bundled.clientId}</p>
          <label class="grid gap-1.5">Redirect URI<input readonly class="input w-full" value={settings.bundled.origin + '/auth/callback'} /></label>
        {:else}
          <div class="grid max-w-2xl gap-4">
            <label class="grid gap-1.5">Issuer URL
              <input class="input w-full" type="url" placeholder="https://id.example.com" bind:value={settings.oidc.issuer} />
              <span class="text-xs text-base-content/65">Replace the example domain, realm or app slug. Match the issuer exactly, including any trailing slash.</span>
            </label>
            <div class="grid gap-4 sm:grid-cols-2">
              <label class="grid gap-1.5">Client ID<input class="input w-full" bind:value={settings.oidc.clientId} /></label>
              <label class="grid gap-1.5">Client secret<input type="password" autocomplete="new-password" class="input w-full" bind:value={clientSecret}
                placeholder={settings.hasClientSecret && originalClient === JSON.stringify([settings.oidc.issuer,settings.oidc.clientId]) ? 'Leave blank to keep' : 'Required'} /></label>
            </div>
            <label class="grid gap-1.5">Scopes<input class="input w-full" bind:value={settings.oidc.scopes} /></label>
            <label class="grid gap-1.5">Public FrostStream origin<input type="url" class="input w-full" bind:value={settings.oidc.origin} /></label>
            <label class="grid gap-1.5">Redirect URI · register this with your provider
              <input class="input w-full" readonly value={settings.oidc.origin + '/auth/oidc/callback'} />
            </label>
            <label class="grid gap-1.5">Mapping
              <select class="select w-full" bind:value={settings.oidc.gateway}>
                <option value={false}>Identity → one profile</option>
                <option value={true}>Gateway → profile picker</option>
              </select>
            </label>
            {#if !settings.oidc.gateway}
              <label class="grid gap-1.5">ID token claim<input class="input w-full" bind:value={settings.oidc.claim} />
                <span class="text-xs text-base-content/65">Use sub or another unique claim users cannot change. Enter the exact claim value for each profile below.</span>
              </label>
            {/if}
            <label class="grid gap-1.5">Logout URL (optional)<input type="url" class="input w-full" bind:value={settings.oidc.logoutUrl} /></label>
            <button class="btn btn-sm w-fit" onclick={() => run('test')}>Test connection</button>
            <p class="text-xs text-base-content/70">If sign-in fails, open /signin in this browser within 10 minutes to undo activation. The option expires on administrator sign-in or server restart.</p>
          </div>
        {/if}
      {:else if mode === 'Proxy'}
        <div class="grid max-w-2xl gap-4">
          <p>Have the proxy strip client-supplied identity and key headers, authenticate users and set both headers itself. Activate through the proxy as the administrator.</p>
          <label class="grid gap-1.5">Proxy template
            <select class="select w-full" onchange={event => { if (settings && event.currentTarget.value) settings.proxy.header = event.currentTarget.value; }}>
              <option value="">Custom or saved headers</option>
              {#each Object.entries(headers) as [label, header]}<option value={header}>{label}</option>{/each}
            </select>
          </label>
          <label class="grid gap-1.5">Username header<input class="input w-full" bind:value={settings.proxy.header} /></label>
          <label class="grid gap-1.5">Trusted peer IP<input class="input w-full" bind:value={settings.proxy.address} />
            <span class="text-xs text-base-content/65">WebAPI sees {settings.peer} on this request. Supply the direct peer address.</span>
          </label>
          <label class="grid gap-1.5">Proxy key · X-FrostStream-Proxy-Key
            <input type="password" autocomplete="new-password" class="input w-full" placeholder={settings.hasProxyKey ? 'Leave blank to keep' : '32–256 letters, digits, - or _'} bind:value={proxyKey} oninput={() => showKey = false} />
          </label>
          <button class="btn btn-sm w-fit" onclick={() => { proxyKey = randomKey(); showKey = true; }}>Generate key</button>
          {#if proxyKey && showKey}<code class="break-all rounded-field bg-base-200 p-2 text-xs">{proxyKey}</code>{/if}
          <label class="grid gap-1.5">Logout URL (optional)<input type="url" class="input w-full" bind:value={settings.proxy.logoutUrl} /></label>
        </div>
      {/if}

      {#if mode !== 'Oidc' || !settings.oidc.bundled}
        <div class="flex items-center justify-between gap-2 border-t border-base-300 pt-4">
          <h4 class="font-semibold">Profiles</h4>
          <button class="btn btn-sm" disabled={settings.profiles.length >= 32}
            onclick={() => settings?.profiles.push({ subject: null, name: '', hasPassword: false, proxyIdentity: '', oidcIdentity: '' })}>
            <Plus class="size-4" /> Add profile
          </button>
        </div>
        <p class="text-xs text-base-content/65">Profile names and membership apply across methods. The first profile manages authentication. Other profiles have viewing access.</p>
        {#each settings.profiles as profile, i}
          <div class="flex flex-wrap items-end gap-3">
            <label class="grid min-w-40 flex-1 gap-1.5">{i === 0 ? 'Administrator' : 'Profile name'}
              <input class="input w-full" maxlength="64" bind:value={profile.name} />
            </label>
            {#if mode === 'Profile'}
              <label class="grid min-w-48 flex-1 gap-1.5">Password
                <input class="input w-full" type={generated.includes(i) ? 'text' : 'password'} autocomplete="new-password"
                  placeholder={profile.hasPassword ? 'Leave blank to keep' : 'At least 10 characters'} bind:value={profile.password} />
              </label>
              <button class="btn" onclick={() => { profile.password = randomKey().slice(0,20); generated.push(i); }}>Generate</button>
            {:else if mode === 'Proxy'}
              <label class="grid min-w-48 flex-1 gap-1.5">Header value<input class="input w-full" bind:value={profile.proxyIdentity} /></label>
            {:else if mode === 'Oidc' && !settings.oidc.gateway}
              <label class="grid min-w-48 flex-1 gap-1.5">Mapped identity<input class="input w-full" bind:value={profile.oidcIdentity} /></label>
            {/if}
            {#if i > 0}
              <button class="btn btn-square btn-ghost text-error" aria-label={`Remove profile ${profile.name}`}
                onclick={() => { if (!profile.subject || confirm('Remove access to this profile? Its saved data will remain.')) { settings?.profiles.splice(i, 1); generated = []; } }}>
                <Trash2 class="size-4" />
              </button>
            {/if}
          </div>
        {/each}
      {/if}
    </fieldset>
    <p class="text-xs text-base-content/65">Activating a method, changing active credentials or editing the profile list ends affected sessions. Copy generated passwords before saving.</p>
    {#if notice}<p class="alert alert-success text-sm" role="status">{notice}</p>{/if}
    <div class="flex flex-wrap justify-end gap-2">
      <button class="btn btn-ghost" disabled={busy} onclick={() => location.reload()}>Cancel</button>
      <button class={["btn", { "btn-primary": settings.mode === mode }]} disabled={busy} onclick={() => run('save')}>Save</button>
      {#if settings.mode !== mode}<button class="btn btn-primary" disabled={busy} onclick={() => run('activate')}>Activate</button>{/if}
    </div>
  {:else if !error}<span class="loading loading-spinner"></span>{/if}
  {#if error}<p class="alert alert-error text-sm" role="alert">{error}</p>{/if}
</section>
