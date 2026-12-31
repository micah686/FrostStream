<script lang="ts">
  import { markUnwatched, markWatched } from '#lib/api/watchState.js';
  import { mergeTags, updateTags, updateVideo, type MediaIdentity } from '#lib/personalLibrary.svelte.js';
  import Modal from '#lib/components/ui/Modal.svelte';

  let {
    selected, onclear, oncomplete
  }: {
    selected: MediaIdentity[];
    onclear: () => void;
    oncomplete: (ids: string[]) => void;
  } = $props();

  const actions = {
    watched: 'Mark watched', unwatched: 'Mark unwatched', 'add-tag': 'Add tags', 'remove-tag': 'Remove tags', dismiss: 'Dismiss'
  };
  let action = $state<keyof typeof actions>('watched');
  let input = $state('');
  let busy = $state(false);
  let preview = $state(false);
  let message = $state('');
  let error = $state('');
  const tagging = $derived(action === 'add-tag' || action === 'remove-tag');
  const tags = $derived(mergeTags(input.split(',')));

  async function apply() {
    if (busy || !selected.length || (tagging && !tags.length)) return;
    busy = true;
    error = '';
    message = '';
    const targets = selected.map(({ mediaGuid }) => mediaGuid);
    const completed: string[] = [];
    try {
      for (let offset = 0; offset < targets.length; offset += 8) {
        const batch = targets.slice(offset, offset + 8);
        const results = await Promise.allSettled(batch.map((id) => {
          switch (action) {
            case 'watched': return markWatched(id);
            case 'unwatched': return markUnwatched(id);
            case 'dismiss': return updateVideo(id, { dismissed: true });
            case 'add-tag': return updateTags('video', id, tags, 'add');
            case 'remove-tag': return updateTags('video', id, tags, 'remove');
          }
        }));
        results.forEach((result, index) => { if (result.status === 'fulfilled') completed.push(batch[index]); });
      }
      oncomplete(completed);
      preview = false;
      message = `Updated ${completed.length} of ${targets.length} selected items.`;
      if (completed.length < targets.length) error = 'Some updates failed. Those items are still selected.';
    } finally {
      busy = false;
    }
  }
</script>

{#if selected.length}
  <div class="sticky top-2 z-20 mt-4 flex flex-wrap items-center gap-2 rounded-box border border-base-300 bg-base-100 p-3 shadow"
    role="group" aria-label="Selected media actions">
    <strong class="mr-auto text-sm">{selected.length} selected</strong>
    <select class="select select-sm w-auto" bind:value={action} disabled={busy} aria-label="Batch action">
      {#each Object.entries(actions) as [value, label]}<option {value}>{label}</option>{/each}
    </select>
    <button type="button" class="btn btn-sm btn-primary" disabled={busy} onclick={() => { input = ''; preview = true; }}>Review selection</button>
    <button type="button" class="btn btn-sm btn-ghost" disabled={busy} onclick={onclear}>Clear selection</button>
  </div>
{/if}
{#if error}<p role="alert" class="mt-2 text-sm text-error">{error}</p>{/if}
{#if message}<p role="status" class="mt-2 text-sm">{message}</p>{/if}

{#if preview}
  <Modal bind:open={preview} title={actions[action]}>
    <p class="mb-2 text-sm">{selected.length} selected items</p>
    <ul class="mb-4 list-inside list-disc text-sm">
      {#each selected.slice(0, 5) as item}<li>{item.title}</li>{/each}
      {#if selected.length > 5}<li>And {selected.length - 5} more</li>{/if}
    </ul>
    {#if tagging}
      <label class="mb-3 block text-sm">Tags
        <input class="input block w-full" bind:value={input} placeholder="Separate tags with commas" maxlength="3100" disabled={busy} />
      </label>
    {/if}
    <button type="button" class="btn btn-primary btn-sm" disabled={busy || !selected.length || (tagging && !tags.length)}
      onclick={apply}>{busy ? 'Applying…' : 'Apply to selected'}</button>
  </Modal>
{/if}
