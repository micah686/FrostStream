<script lang="ts">
  import RuleInput from './RuleInput.svelte';
  import { newLibraryEntryId, personalLibrary, type RuleField } from '#lib/personalLibrary.svelte.js';

  let field = $state<RuleField>('title');
  let pattern = $state('');
  let busy = $state(false);
  let error = $state('');

  async function save(id?: string) {
    busy = true;
    error = '';
    try {
      await personalLibrary.change([id
        ? { entry: { kind: 'visibility', id }, remove: true }
        : { entry: { kind: 'visibility', id: newLibraryEntryId(), field, pattern } }]);
      if (!id) pattern = '';
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not update visibility rules.';
    } finally {
      busy = false;
    }
  }
</script>

<section class="mt-6 space-y-4" aria-label="Personal visibility rules">
  <p class="text-sm text-base-content/60">Hide matching videos from your browsing views. Matches ignore capitalization.</p>
  <form class="flex flex-wrap items-end gap-3" onsubmit={(event) => { event.preventDefault(); void save(); }}>
    <RuleInput bind:field bind:pattern required />
    <button class="btn btn-sm btn-primary" disabled={busy || !pattern.trim()}>Add rule</button>
  </form>
  {#if error}<p role="alert" class="text-sm text-error">{error}</p>{/if}
  <ul class="space-y-2">
    {#each personalLibrary.entries.filter((entry) => entry.kind === 'visibility') as rule (rule.id)}
      <li class="flex items-center gap-3 text-sm">
        <span class="capitalize">{rule.field}</span> contains “{rule.pattern}”
        <button class="btn btn-xs btn-neutral" disabled={busy} onclick={() => save(rule.id)}>Remove</button>
      </li>
    {:else}
      <li class="text-sm text-base-content/60">No visibility rules.</li>
    {/each}
  </ul>
</section>
