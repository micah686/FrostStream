<script lang="ts">
  import { formatDuration } from '#lib/media.js';
  import type { MediaCard } from '#lib/api/watchState.js';
  import { channelDisplayName, mediaDetails, personalLibrary } from '#lib/personalLibrary.svelte.js';

  let groupBy = $state<'video' | 'channel' | 'day' | 'month'>('video');
  let details = $state(new Map<string, MediaCard>());
  let error = $state('');
  let loading = $state(true);
  const bookmarks = $derived(personalLibrary.entries.filter((entry) => entry.kind === 'bookmark'));
  const mediaIds = $derived(bookmarks.map((entry) => entry.mediaGuid!).sort().join(','));

  $effect(() => {
    const ids = mediaIds ? mediaIds.split(',') : [];
    let active = true;
    loading = true;
    error = '';
    void mediaDetails(ids).then((data) => { if (active) details = data; })
      .catch((err) => { if (active) error = err.message; })
      .finally(() => { if (active) loading = false; });
    return () => { active = false; };
  });

  const groups = $derived.by(() => {
    const groups = new Map<string, { title: string; entries: typeof bookmarks }>();
    const ordered = [...bookmarks].sort((a, b) => (b.createdAt ?? '').localeCompare(a.createdAt ?? ''));
    for (const entry of ordered) {
      const card = details.get(entry.mediaGuid!);
      const date = new Date(entry.createdAt ?? 0);
      let key: string;
      let title: string;
      if (groupBy === 'day' || groupBy === 'month') {
        const options: Intl.DateTimeFormatOptions = { year: 'numeric', month: 'long' };
        if (groupBy === 'day') options.day = 'numeric';
        key = title = date.toLocaleDateString(undefined, options);
      } else if (groupBy === 'channel') {
        key = String(card?.account.accountId ?? '');
        title = card ? channelDisplayName(card.account) : 'Unknown channel';
      } else {
        key = entry.mediaGuid!;
        title = card?.title ?? 'Video unavailable';
      }
      if (!groups.has(key)) groups.set(key, { title, entries: [] });
      groups.get(key)!.entries.push(entry);
    }
    return [...groups.values()];
  });
</script>

<section class="mt-6 space-y-4" aria-label="Bookmark library">
  <label class="grid w-fit gap-1 text-xs">
    Group by
    <select class="select select-sm" bind:value={groupBy}>
      <option value="video">Video</option>
      <option value="channel">Channel</option>
      <option value="day">Day</option>
      <option value="month">Month</option>
    </select>
  </label>
  {#if error}<p role="alert" class="text-sm text-error">{error}</p>{/if}
  {#if loading}
    <span class="loading loading-spinner" aria-label="Loading bookmarks"></span>
  {:else}
    {#each groups as group}
      <div class="rounded-box border border-base-300 p-4">
        <h2 class="font-semibold">{group.title}</h2>
        <ul class="mt-2 space-y-2 text-sm">
          {#each group.entries as entry (entry.id)}
            <li>
              <a class="link link-hover" href={`/watch/${entry.mediaGuid}?t=${Math.floor(entry.seconds ?? 0)}`}>
                {entry.name} · {formatDuration(entry.seconds ?? 0) || '0:00'}
              </a>
              {#if groupBy !== 'video' && details.has(entry.mediaGuid!)}
                <span class="text-base-content/60"> · {details.get(entry.mediaGuid!)?.title}</span>
              {/if}
            </li>
          {/each}
        </ul>
      </div>
    {:else}
      <p class="text-sm text-base-content/60">Save a bookmark from a video to see it here.</p>
    {/each}
  {/if}
</section>
