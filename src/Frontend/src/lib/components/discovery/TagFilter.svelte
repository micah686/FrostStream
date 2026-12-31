<script lang="ts">
  import { personalTags } from '#lib/personalLibrary.svelte.js';

  let { selected = $bindable([]) }: { selected: string[] } = $props();
  const tags = $derived(personalTags());
</script>

{#if tags.length}
  <fieldset class="min-w-0">
    <legend class="mb-2 text-sm font-semibold">Filter by personal tags</legend>
    <div class="flex items-center gap-2 overflow-x-auto pb-1">
      {#each tags as tag (tag)}
        <button type="button" class={['btn btn-xs shrink-0', selected.includes(tag) && 'btn-primary']}
          aria-pressed={selected.includes(tag)}
          onclick={() => selected = selected.includes(tag) ? selected.filter((value) => value !== tag) : [...selected, tag]}>
          {tag}
        </button>
      {/each}
      {#if selected.length}
        <button type="button" class="btn btn-ghost btn-xs shrink-0" onclick={() => selected = []}>Clear tags</button>
      {/if}
    </div>
  </fieldset>
{/if}
