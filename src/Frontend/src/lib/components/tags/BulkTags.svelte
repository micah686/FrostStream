<script lang="ts">
  import { onMount } from 'svelte';
  import { assignTag, listTags, type PersonalTag, type TagTarget } from '#lib/api/personalTags.js';

  let { target, ids, onClear }: { target: TagTarget; ids: (string | number)[]; onClear: () => void } = $props();
  let tags = $state<PersonalTag[]>([]);
  let selected = $state('');
  let busy = $state(true);
  let error = $state('');
  let status = $state('');

  onMount(() => {
    void run(async () => { tags = (await listTags()).tags; });
  });

  async function run(action: () => Promise<void>) {
    busy = true;
    error = '';
    status = '';
    try {
      await action();
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not update tags.';
    } finally {
      busy = false;
    }
  }

  function apply(add: boolean) {
    const targets = [...ids];
    void run(async () => {
      await assignTag(selected, target, targets, add);
      const label = targets.length === 1 ? (target === 'videos' ? 'video' : 'channel') : target;
      status = `Tag ${add ? 'added to' : 'removed from'} ${targets.length} selected ${label}.`;
    });
  }
</script>

<section class="mt-4 space-y-2 rounded-box border border-base-300 bg-base-200/40 p-3" aria-label="Bulk tagging">
  <div class="flex flex-wrap items-center gap-2">
    <span class="text-sm font-semibold">{ids.length} selected</span>
    <select class="select select-sm" aria-label="Tag for selected items" bind:value={selected} disabled={busy || !tags.length}>
      <option value="">Choose a tag</option>
      {#each tags as tag (tag.id)}<option value={tag.id}>{tag.name}</option>{/each}
    </select>
    <button type="button" class="btn btn-sm btn-primary" disabled={busy || !selected || !ids.length || ids.length > 100} onclick={() => apply(true)}>Add tag</button>
    <button type="button" class="btn btn-sm" disabled={busy || !selected || !ids.length || ids.length > 100} onclick={() => apply(false)}>Remove manual tag</button>
    <button type="button" class="btn btn-sm btn-ghost" disabled={busy || !ids.length} onclick={onClear}>Clear selection</button>
  </div>
  {#if !busy && !error && !tags.length}<a class="link text-sm" href="/profile/tags">Create a tag in Profile settings</a>{/if}
  {#if ids.length > 100}<p class="text-sm">Select up to 100 items per update.</p>{/if}
  {#if error}<p class="text-sm text-error" role="alert">{error}</p>{/if}
  {#if status}<p class="text-sm" role="status">{status}</p>{/if}
</section>
