<script lang="ts">
  import { page } from '$app/state';
  import LibraryRules from '#lib/components/library/LibraryRules.svelte';
  import { loadPersonalLibrary, personalLibrary } from '#lib/personalLibrary.svelte.js';
</script>

<svelte:head><title>Library rules · FrostStream</title></svelte:head>

<div class="space-y-4">
  <h2 class="text-2xl font-bold">Library rules</h2>
  {#if personalLibrary.error}
    <p class="text-error" role="alert">{personalLibrary.error}</p>
    <button type="button" class="btn btn-sm" onclick={() => loadPersonalLibrary(page.data.user.subject)}>Retry</button>
  {:else if personalLibrary.ready}
    <LibraryRules />
  {:else}
    <p role="status" class="text-sm">Loading rules…</p>
  {/if}
</div>
