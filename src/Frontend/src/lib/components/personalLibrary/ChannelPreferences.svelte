<script lang="ts">
  import { onMount } from 'svelte';
  import { libraryEntry, personalLibrary } from '#lib/personalLibrary.svelte.js';

  let { accountId }: { accountId: number } = $props();
  let alias = $state('');
  let ready = $state(false);
  let busy = $state(false);
  let error = $state('');
  const id = $derived(String(accountId));
  const followed = $derived(Boolean(libraryEntry('follow', id)));

  onMount(() => {
    personalLibrary.load().then(() => {
      alias = libraryEntry('alias', id)?.name ?? '';
      ready = true;
    }).catch((err) => { error = err.message; });
  });

  async function save(kind: 'follow' | 'alias') {
    busy = true;
    error = '';
    try {
      await personalLibrary.change([{
        entry: { kind, id, ...(kind === 'alias' && { name: alias.trim() }) },
        remove: kind === 'follow' ? followed : !alias.trim()
      }]);
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not change channel preferences.';
    } finally {
      busy = false;
    }
  }
</script>

<div class="mt-3 flex flex-wrap items-end gap-3">
  <button class="btn btn-sm btn-neutral" disabled={!ready || busy} onclick={() => save('follow')}>
    {followed ? 'Unfollow channel' : 'Follow channel'}
  </button>
  <details>
    <summary class="cursor-pointer text-sm">Personal display name</summary>
    <form class="mt-2 flex flex-wrap items-end gap-2" onsubmit={(event) => { event.preventDefault(); void save('alias'); }}>
      <label class="grid gap-1 text-xs">
        Display name (blank uses original)
        <input class="input input-sm" maxlength="120" bind:value={alias} />
      </label>
      <button class="btn btn-sm btn-primary" disabled={!ready || busy}>Save</button>
    </form>
  </details>
</div>
{#if error}<p role="alert" class="mt-2 text-sm text-error">{error}</p>{/if}
