<script lang="ts">
  import { Tags, X } from '@lucide/svelte';
  import {
    effectiveTags, personalLibrary, personalTags, updateTags, type MediaIdentity
  } from '#lib/personalLibrary.svelte.js';

  let { media }: { media: MediaIdentity } = $props();
  const tags = $derived(effectiveTags(media));
  const available = $derived(personalTags().filter((tag) =>
    !tags.manual.some((added) => added.toLowerCase() === tag.toLowerCase())));
  let picker = $state<HTMLDetailsElement>();
  let trigger = $state<HTMLElement>();
  let input = $state('');
  let busy = $state(false);
  let error = $state('');
  let notice = $state('');

  async function change(tag: string, operation: 'add' | 'remove') {
    if (busy || !tag.trim()) return;
    busy = true;
    error = '';
    notice = '';
    try {
      await updateTags('video', media.mediaGuid, [tag], operation);
      notice = operation === 'add' ? 'Tag added.' : 'Tag removed.';
      input = '';
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not update tags.';
    } finally {
      busy = false;
    }
  }
</script>

<svelte:window
  onclick={(event) => {
    if (picker?.open && event.target instanceof Node && !picker.contains(event.target)) picker.open = false;
  }}
  onkeydown={(event) => {
    if (event.key === 'Escape' && picker?.open && picker.contains(document.activeElement)) {
      picker.open = false;
      trigger?.focus();
    }
  }}
/>

{#if personalLibrary.ready}
  <details class="relative open:z-30" bind:this={picker}>
    <summary class="btn btn-sm btn-neutral list-none" aria-label="Edit tags" title="Edit tags"
      bind:this={trigger}>
      <Tags class="size-4" />
    </summary>
    <div class="absolute right-0 top-full z-30 mt-1 w-60 max-w-[85vw] space-y-2 rounded-box border border-base-300 bg-base-100 p-3 text-sm shadow-xl"
      role="group" aria-label="Personal tags">
      {#if tags.manual.length}
        <div class="flex flex-wrap gap-1">
          {#each tags.manual as tag}
            <button type="button" class="btn btn-xs" disabled={busy} aria-label={`Remove tag ${tag}`}
              onclick={() => change(tag, 'remove')}>{tag}<X class="size-3" /></button>
          {/each}
        </div>
      {/if}
      {#if tags.inherited.length || tags.automatic.length}
        <p class="text-xs text-base-content/65">Channel and rule tags · {[...new Set([...tags.inherited, ...tags.automatic])].join(', ')}</p>
      {/if}
      {#if available.length}
        <label class="block">Existing tags
          <select class="select select-sm w-full" value="" disabled={busy} onchange={(event) => {
            const tag = event.currentTarget.value;
            event.currentTarget.value = '';
            void change(tag, 'add');
          }}>
            <option value="">Choose a tag</option>
            {#each available as tag}<option value={tag}>{tag}</option>{/each}
          </select>
        </label>
      {/if}
      <form onsubmit={(event) => { event.preventDefault(); void change(input, 'add'); }}>
        <label class="block">New tag
          <input class="input input-sm w-full" maxlength="60" bind:value={input} disabled={busy} required />
        </label>
        <button class="btn btn-sm mt-2" disabled={busy || !input.trim()}>Add tag</button>
      </form>
      {#if error}<p class="text-error" role="alert">{error}</p>{/if}
      <p role="status">{notice}</p>
    </div>
  </details>
{/if}
