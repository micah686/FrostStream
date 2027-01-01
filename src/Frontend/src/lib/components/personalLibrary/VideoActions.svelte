<script lang="ts">
  import { onMount } from 'svelte';
  import { ArchiveRestore, CircleMinus, Pin, PinOff } from '@lucide/svelte';
  import { libraryEntry, personalLibrary, type EntryKind } from '#lib/personalLibrary.svelte.js';

  let { mediaGuid, watchControls = false }: { mediaGuid: string; watchControls?: boolean } = $props();
  let busy = $state(false);
  let ready = $state(false);
  let error = $state('');
  const pinned = $derived(Boolean(libraryEntry('pin', mediaGuid)));
  const buttonClass = $derived(watchControls
    ? 'btn btn-sm btn-neutral text-xs disabled:opacity-60'
    : 'btn btn-xs btn-neutral');
  const dismissed = $derived(Boolean(libraryEntry('dismiss', mediaGuid)));

  onMount(() => {
    personalLibrary.load().then(() => { ready = true; }).catch((err) => { error = err.message; });
  });

  async function toggle(kind: EntryKind, remove: boolean) {
    busy = true;
    error = '';
    try {
      await personalLibrary.change([{ entry: { kind, id: mediaGuid }, remove }]);
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not update video.';
    } finally {
      busy = false;
    }
  }
</script>

<div class="flex flex-wrap gap-2">
  <button type="button" class={buttonClass} disabled={busy || !ready} onclick={() => toggle('pin', pinned)}>
    {#if watchControls}
      {#if pinned}<PinOff class="h-4 w-4" />{:else}<Pin class="h-4 w-4" />{/if}
    {/if}
    {pinned ? 'Unpin' : 'Pin'}
  </button>
  <button type="button" class={buttonClass} disabled={busy || !ready} onclick={() => toggle('dismiss', dismissed)}>
    {#if watchControls}
      {#if dismissed}<ArchiveRestore class="h-4 w-4" />{:else}<CircleMinus class="h-4 w-4" />{/if}
    {/if}
    {dismissed ? 'Restore' : 'Dismiss'}
  </button>
  {#if error}<span role="alert" class="text-xs text-error">{error}</span>{/if}
</div>
