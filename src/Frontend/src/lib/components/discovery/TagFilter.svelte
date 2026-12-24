<script lang="ts">
  import { personalTags } from '#lib/personalLibrary.svelte.js';

  let { selected = $bindable([]) }: { selected: string[] } = $props();
  const tags = $derived(personalTags());
</script>

{#if tags.length}
  <fieldset class="flex flex-wrap items-center gap-2">
    <legend class="mb-2 text-sm font-semibold">Filter by personal tags</legend>
    {#each tags as tag (tag)}
      <button type="button" class={['btn btn-xs', selected.includes(tag) && 'btn-primary']}
        aria-pressed={selected.includes(tag)}
        onclick={() => selected = selected.includes(tag) ? selected.filter((value) => value !== tag) : [...selected, tag]}>
        {tag}
      </button>
    {/each}
    {#if selected.length}
      <button type="button" class="btn btn-ghost btn-xs" onclick={() => selected = []}>Clear tags</button>
    {/if}
  </fieldset>
{/if}
