<script lang="ts">
  import { onMount } from 'svelte';
  import { page } from '$app/state';
  import { KeyRound, LogIn, ShieldCheck, UserRound } from '@lucide/svelte';
  import { getJson, sendJson, installApiFetch, logout } from '#lib/api/http.js';
  import { type LoginPrompt, passkey } from '#lib/authentication.js';

  let prompt = $state<LoginPrompt>();
  let username = $state('');
  let password = $state('');
  let busy = $state(false);
  let failure = $state('');
  const destination = $derived.by(() => {
    const path = page.url.searchParams.get('returnTo') || '/';
    return path.startsWith('/') && !path.startsWith('//') && !path.includes('\\') &&
      new URL(path, location.origin).origin === location.origin ? path : '/';
  });

  async function refresh() {
    prompt = await getJson<LoginPrompt>('/api/auth/signin');
    if (prompt.mode === 'Profile') username = prompt.profiles[0] ?? '';
  }

  onMount(() => {
    installApiFetch();
    const error = page.url.searchParams.get('error');
    if (error) failure = error === 'mapping'
      ? 'Your identity is not linked to a FrostStream profile.' : 'Provider sign-in failed. Try again or contact your administrator.';
    void refresh().catch(e => failure = e.message);
  });

  async function submit(action: 'login' | 'passkey' | 'pick' | 'undo', name = '') {
    if (busy) return;
    failure = '';
    busy = true;
    try {
      if (action === 'undo') {
        await sendJson('/api/auth/signin/undo', 'POST', {});
        location.replace('/admin/authentication');
        return;
      }
      const body = action === 'passkey' ? { credential: await passkey(false) }
        : action === 'pick' ? { username: name } : { username, password };
      const result = await sendJson<{ picker: boolean }>('/api/auth/signin', 'POST', body);
      password = '';
      if (result.picker) await refresh();
      else location.replace(destination);
    } catch (e) {
      failure = (e as Error).message;
    } finally { busy = false; }
  }
</script>

<svelte:head><title>Sign in · FrostStream</title></svelte:head>

<main class="grid min-h-dvh place-items-center bg-base-200 px-4 py-10">
  <section class="card w-full max-w-md gap-5 border border-base-300 bg-base-100 p-7 shadow-sm">
    <div class="flex items-center gap-2 text-sm font-bold tracking-wide text-primary"><ShieldCheck class="size-5" /> FrostStream</div>
    <h1 class="text-2xl font-bold">{prompt?.picker ? 'Who’s watching?' : 'Sign in'}</h1>
    {#if failure}<p role="alert" class="alert alert-error text-sm">{failure}</p>{/if}
    {#if prompt}
      {#if prompt.picker}
        <div class="grid grid-cols-2 gap-3">
          {#each prompt.profiles as name}
            <button class="btn h-auto flex-col gap-2 py-5 hover:border-primary" disabled={busy} onclick={() => submit('pick', name)}>
              <UserRound class="size-7 text-primary" /><span class="max-w-full truncate">{name}</span>
            </button>
          {/each}
        </div>
        {#if prompt.mode !== 'None' && prompt.authenticated}
          <button class="btn btn-ghost" onclick={() => logout()}>Sign out</button>
        {/if}
      {:else if prompt.mode === 'Oidc'}
        <a data-sveltekit-reload href={`/auth/login?returnTo=${encodeURIComponent(destination)}`} class="btn btn-primary">
          <LogIn class="size-4" /> Continue with SSO
        </a>
      {:else if prompt.mode === 'Proxy'}
        {#if prompt.authenticated}
          <a data-sveltekit-reload class="btn btn-primary" href={destination}>Continue to FrostStream</a>
        {:else}
          <p>Your proxy did not supply a recognized identity. Open FrostStream through the trusted proxy or contact your administrator.</p>
          <button class="btn" onclick={() => location.reload()}>Try again</button>
        {/if}
      {:else}
        {#if prompt.password}
          <form class="grid gap-4" onsubmit={(event) => { event.preventDefault(); void submit('login'); }}>
            {#if prompt.mode === 'Profile'}
              <label class="grid gap-1.5 text-sm">Profile
                <select class="select w-full" bind:value={username}>
                  {#each prompt.profiles as name}<option value={name}>{name}</option>{/each}
                </select>
              </label>
            {:else if prompt.username}
              <label class="grid gap-1.5 text-sm">Username
                <input class="input w-full" required autocomplete="username" bind:value={username} />
              </label>
            {/if}
            <label class="grid gap-1.5 text-sm">{prompt.mode === 'Profile' ? 'Password' : 'Household password'}
              <input class="input w-full" type="password" autocomplete="current-password" required bind:value={password} />
            </label>
            <button class="btn btn-primary" disabled={busy}><LogIn class="size-4" /> Sign in</button>
          </form>
        {/if}
        {#if prompt.passkey}
          <button class="btn btn-outline" disabled={busy} onclick={() => submit('passkey')}><KeyRound class="size-4" /> Use a passkey</button>
        {/if}
      {/if}
      {#if prompt.undo}
        <button class="btn btn-ghost text-sm" disabled={busy} onclick={() => submit('undo')}>Restore previous sign-in settings</button>
      {/if}
    {:else if !failure}<span class="loading loading-spinner"></span>{/if}
  </section>
</main>
