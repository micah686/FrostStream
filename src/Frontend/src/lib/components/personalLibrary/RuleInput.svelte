<script lang="ts">
  import { ruleFields, type RuleField } from '#lib/personalLibrary.svelte.js';

  let { field = $bindable('title'), pattern = $bindable(''), required = false }: {
    field?: RuleField;
    pattern?: string;
    required?: boolean;
  } = $props();
</script>

<label class="grid gap-1 text-xs">
  Match field
  <select class="select select-sm capitalize" bind:value={field}>
    {#each ruleFields as option}<option value={option}>{option}</option>{/each}
  </select>
</label>
<label class="grid gap-1 text-xs">
  Contains
  <input class="input input-sm" bind:value={pattern} maxlength="120" {required} />
</label>
