<script lang="ts">
  import { dequeue, setQueue, viewing } from '#lib/viewing.svelte.js';
  import { ChevronUp, ChevronDown, X } from '@lucide/svelte';

  function move(index: number, offset: number) {
    const queue = [...viewing.queue];
    const destination = index + offset;
    if (destination < 0 || destination >= queue.length) return;
    [queue[index], queue[destination]] = [queue[destination], queue[index]];
    setQueue(queue);
  }
</script>

<section class="mb-5 space-y-2" aria-label="Playback queue">
  <div class="flex items-center justify-between">
    <h2 class="font-semibold">Playback queue</h2>
    {#if viewing.queue.length}
      <button type="button" class="btn btn-ghost btn-xs" onclick={() => setQueue([])}>Clear queue</button>
    {/if}
  </div>
  {#if viewing.queue.length}
    <ol class="divide-y divide-base-300 rounded-box border border-base-300">
      {#each viewing.queue as item, index (item.mediaGuid)}
        <li class="flex items-center gap-1 p-2">
          <a class="link-hover min-w-0 flex-1 truncate text-sm" href={`/watch/${item.mediaGuid}?queue=1`}>
            {item.title}
          </a>
          <button type="button" class="btn btn-ghost btn-xs" aria-label={`Move ${item.title} up`} disabled={index === 0}
            onclick={() => move(index, -1)}><ChevronUp class="h-4 w-4" /></button>
          <button type="button" class="btn btn-ghost btn-xs" aria-label={`Move ${item.title} down`}
            disabled={index === viewing.queue.length - 1} onclick={() => move(index, 1)}><ChevronDown class="h-4 w-4" /></button>
          <button type="button" class="btn btn-ghost btn-xs" aria-label={`Remove ${item.title}`}
            onclick={() => dequeue(item.mediaGuid)}><X class="h-4 w-4" /></button>
        </li>
      {/each}
    </ol>
  {:else}
    <p class="text-sm text-base-content/60">The queue is empty.</p>
  {/if}
</section>
