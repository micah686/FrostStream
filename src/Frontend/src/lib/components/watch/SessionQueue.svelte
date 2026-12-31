<script lang="ts">
  import { dequeue, guidKey, setQueue, viewing } from '#lib/viewing.svelte.js';
  import { playbackPreferences } from '#lib/playbackPreferences.svelte.js';
  import { ChevronUp, ChevronDown, X } from '@lucide/svelte';

  let { currentMediaGuid, onChange }: { currentMediaGuid?: string; onChange?: () => void } = $props();
  const upcoming = $derived.by(() => {
    const items = viewing.queue.map((item, index) => ({ item, index })).filter(({ item }) =>
      !currentMediaGuid || guidKey(currentMediaGuid) !== guidKey(item.mediaGuid));
    return playbackPreferences.direction === 'reverse' ? items.reverse() : items;
  });

  function move(from: number, offset: number) {
    const destination = upcoming[from + offset];
    if (!destination) return;
    const index = upcoming[from].index;
    const queue = [...viewing.queue];
    [queue[index], queue[destination.index]] = [queue[destination.index], queue[index]];
    setQueue(queue);
    onChange?.();
  }
</script>

<section class="mb-5 space-y-2" aria-label="Playback queue">
  <div class="flex items-center justify-between">
    <h2 class="font-semibold">Playback queue</h2>
    {#if upcoming.length}
      <button type="button" class="btn btn-ghost btn-xs" onclick={() => { setQueue([]); onChange?.(); }}>Clear queue</button>
    {/if}
  </div>
  {#if upcoming.length}
    <ol class="divide-y divide-base-300 rounded-box border border-base-300">
      {#each upcoming as { item }, index (item.mediaGuid)}
        <li class="flex items-center gap-1 p-2">
          <a class="link-hover min-w-0 flex-1 truncate text-sm" href={`/watch/${item.mediaGuid}?queue=1`}>
            {item.title}
          </a>
          <button type="button" class="btn btn-ghost btn-xs" aria-label={`Move ${item.title} up`} disabled={index === 0}
            onclick={() => move(index, -1)}><ChevronUp class="h-4 w-4" /></button>
          <button type="button" class="btn btn-ghost btn-xs" aria-label={`Move ${item.title} down`}
            disabled={index === upcoming.length - 1} onclick={() => move(index, 1)}><ChevronDown class="h-4 w-4" /></button>
          <button type="button" class="btn btn-ghost btn-xs" aria-label={`Remove ${item.title}`}
            onclick={() => { dequeue(item.mediaGuid); onChange?.(); }}><X class="h-4 w-4" /></button>
        </li>
      {/each}
    </ol>
  {:else}
    <p class="text-sm text-base-content/60">The queue is empty.</p>
  {/if}
</section>
