<script lang="ts">
  import { matchFields, type Matcher } from '#lib/personalLibrary.svelte.js';

  let { field = $bindable(), text = $bindable(), allowTags = true }: {
    field: Matcher['field']; text: string; allowTags?: boolean;
  } = $props();
</script>

<label class="block text-sm">Match field
  <select class="select block" bind:value={field}>
    {#each Object.entries(matchFields) as [key, label]}
      {#if key !== 'tag' || allowTags}<option value={key}>{label}</option>{/if}
    {/each}
  </select>
</label>
<label class="block flex-1 text-sm">{field === 'tag' ? 'Tag equals' : 'Contains'}
  <input class="input w-full" bind:value={text} maxlength="200" />
</label>
