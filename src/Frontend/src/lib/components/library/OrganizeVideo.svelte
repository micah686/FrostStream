<script lang="ts">
  import { FolderCog } from '@lucide/svelte';
  import Modal from '#lib/components/ui/Modal.svelte';
  import {
    effectiveTags, mergeTags, personalLibrary, safeTags, updateVideo, videoPreferences, updateTags,
    type MediaIdentity
  } from '#lib/personalLibrary.svelte.js';

  let { media, compact = false }: { media: MediaIdentity; compact?: boolean } = $props();
  const preferences = $derived(videoPreferences(media.mediaGuid));
  const tags = $derived(effectiveTags(media));
  let open = $state(false);
  let tagInput = $state('');
  let customDate = $state('');
  let busy = $state(false);
  let error = $state('');
  let notice = $state('');

  function presetDate(preset: 'today' | 'tonight' | 'tomorrow' | 'weekend') {
    const date = new Date();
    if (preset === 'tonight') {
      date.setHours(19, 0, 0, 0);
      if (date.getTime() < Date.now()) date.setTime(Date.now());
    } else if (preset === 'tomorrow') {
      date.setDate(date.getDate() + 1);
      date.setHours(9, 0, 0, 0);
    } else if (preset === 'weekend') {
      const day = date.getDay();
      if (day !== 0 && day !== 6) {
        date.setDate(date.getDate() + 6 - day);
        date.setHours(9, 0, 0, 0);
      }
    }
    return date.toISOString();
  }

  function show() {
    tagInput = safeTags(preferences?.tags).join(', ');
    customDate = '';
    error = '';
    notice = '';
    open = true;
  }

  async function apply(work: () => Promise<void>, message: string, close = false) {
    if (busy) return;
    busy = true;
    error = '';
    notice = '';
    try {
      await work();
      notice = message;
      if (close) open = false;
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not update this video.';
    } finally {
      busy = false;
    }
  }

  function schedule(value: string | null) {
    void apply(() => updateVideo(media.mediaGuid, { scheduledAt: value }),
      value ? 'Schedule updated.' : 'Schedule cleared.');
  }
</script>

<button type="button" class="btn btn-sm btn-neutral" aria-label="Organize video" title="Organize video"
  disabled={!personalLibrary.ready} onclick={show}>
  <FolderCog class="size-4" />
  {#if !compact}Organize{/if}
</button>

{#if open}
  <Modal bind:open title={`Organize · ${media.title}`}>
    <div class="space-y-5">
      <div class="flex flex-wrap gap-2">
        <button type="button" class="btn btn-sm" disabled={busy}
          onclick={() => apply(() => updateVideo(media.mediaGuid, { pinned: !preferences?.pinned }),
            preferences?.pinned ? 'Video unpinned.' : 'Video pinned.')}>
          {preferences?.pinned ? 'Unpin' : 'Pin'}
        </button>
        <button type="button" class="btn btn-sm" disabled={busy}
          onclick={() => apply(() => updateVideo(media.mediaGuid, { dismissed: !preferences?.dismissed }),
            preferences?.dismissed ? 'Video restored.' : 'Video dismissed.', true)}>
          {preferences?.dismissed ? 'Restore' : 'Dismiss'}
        </button>
        <a class="btn btn-ghost btn-sm" href="/library/organize">Personal library</a>
      </div>

      <form class="space-y-2" onsubmit={(event) => {
        event.preventDefault();
        void apply(() => updateTags('video', media.mediaGuid, mergeTags(tagInput.split(',')), 'replace'), 'Tags saved.');
      }}>
        <label class="block text-sm font-medium">Personal tags
          <input class="input w-full" bind:value={tagInput} placeholder="Separate tags with commas" maxlength="3100" />
        </label>
        {#if tags.inherited.length}<p class="text-sm">Channel tags: {tags.inherited.join(', ')}</p>{/if}
        {#if tags.automatic.length}<p class="text-sm">Automatic tags: {tags.automatic.join(', ')}</p>{/if}
        <button type="submit" class="btn btn-sm" disabled={busy}>Save tags</button>
      </form>

      <section class="space-y-2" aria-label="Viewing schedule">
        <h3 class="font-medium">Schedule viewing</h3>
        {#if preferences?.scheduledAt}
          <p class="text-sm">Scheduled for {new Date(preferences.scheduledAt).toLocaleString()}</p>
        {/if}
        <div class="flex flex-wrap gap-2">
          <button type="button" class="btn btn-sm" disabled={busy} onclick={() => schedule(presetDate('today'))}>Today</button>
          <button type="button" class="btn btn-sm" disabled={busy} onclick={() => schedule(presetDate('tonight'))}>Tonight</button>
          <button type="button" class="btn btn-sm" disabled={busy} onclick={() => schedule(presetDate('tomorrow'))}>Tomorrow</button>
          <button type="button" class="btn btn-sm" disabled={busy} onclick={() => schedule(presetDate('weekend'))}>Weekend</button>
          {#if preferences?.scheduledAt}
            <button type="button" class="btn btn-sm btn-ghost" disabled={busy} onclick={() => schedule(null)}>Clear</button>
          {/if}
        </div>
        <form class="flex flex-wrap items-end gap-2" onsubmit={(event) => {
          event.preventDefault();
          const date = new Date(customDate);
          if (Number.isFinite(date.getTime())) schedule(date.toISOString());
        }}>
          <label class="block text-sm">Custom date and time
            <input class="input input-sm block" type="datetime-local" bind:value={customDate} required />
          </label>
          <button type="submit" class="btn btn-sm" disabled={busy}>Schedule</button>
        </form>
      </section>
      {#if error}<p class="text-sm text-error" role="alert">{error}</p>{/if}
      <p class="text-sm" role="status">{notice}</p>
    </div>
  </Modal>
{/if}
