<script lang="ts">
  import { Star } from "@lucide/svelte";
  import { channelPreferences, personalLibrary, updateChannel } from '#lib/personalLibrary.svelte.js';

  let { id }: { id: number } = $props();
  const prefs = $derived(channelPreferences(id));
  let busy = $state(false);
  let error = $state('');

  async function save(patch: { favorite?: boolean; followed?: boolean; allowShorts?: boolean }) {
    busy = true;
    error = '';
    try { await updateChannel(id, patch); }
    catch { error = 'Could not update channel preferences.'; }
    finally { busy = false; }
  }
</script>

<div class="flex flex-wrap items-center gap-2">
  <button type="button" class="btn btn-sm" aria-pressed={!!prefs?.favorite}
    disabled={busy || !personalLibrary.ready} onclick={() => save({ favorite: !prefs?.favorite })}>
    <Star class="size-4" fill={prefs?.favorite ? "currentColor" : "none"} />
    {prefs?.favorite ? "Remove from favorites" : "Add to favorites"}
  </button>
  <button type="button" class="btn btn-sm btn-neutral" aria-pressed={prefs?.followed === true}
    disabled={busy || !personalLibrary.ready} onclick={() => save({ followed: !prefs?.followed })}>
    {prefs?.followed ? 'Following' : 'Follow channel'}
  </button>
  <label class="flex items-center gap-2 text-sm">
    <input type="checkbox" class="checkbox checkbox-sm" checked={prefs?.allowShorts === true}
      disabled={busy || !personalLibrary.ready} onchange={(event) => save({ allowShorts: event.currentTarget.checked })} />
    Allow Shorts for this channel
  </label>
  {#if error}<span role="alert" class="text-error text-sm">{error}</span>{/if}
</div>
