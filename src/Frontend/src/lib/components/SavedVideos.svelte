<script lang="ts">
  import { listSavedVideos, removeSavedVideo, timestamp, viewing, type SavedVideo } from '#lib/viewing.svelte.js';
  import BookmarkEditor from './watch/BookmarkEditor.svelte';

  let { type, mediaGuid, onSeek, duration }: {
    type: 'bookmark' | 'watch-later';
    mediaGuid?: string;
    onSeek?: (seconds: number) => void;
    duration?: number | null;
  } = $props();
  let items = $state<SavedVideo[]>([]);
  let loading = $state(true);
  let error = $state('');
  let busy = $state('');
  let edit = $state<SavedVideo | null>(null);
  let editorOpen = $state(false);
  let groupBy = $state('video');

  const title = $derived(type === 'bookmark' ? 'Bookmarks' : 'Watch Later');
  const date = (value: string | null) => value ? new Date(value) : null;

  const groups = $derived.by(() => {
    const groups = new Map<string, { label: string; entries: SavedVideo[] }>();
    for (const item of items) {
      const created = date(item.createdAt);
      const label = type === 'watch-later' || mediaGuid ? '' : groupBy === 'channel' ? item.creator
        : groupBy === 'day' ? created?.toLocaleDateString() ?? 'Unknown date'
        : groupBy === 'month' ? created?.toLocaleDateString(undefined, { month: 'long', year: 'numeric' }) ?? 'Unknown date'
        : item.title;
      const key = type === 'bookmark' && groupBy === 'video' ? item.mediaGuid : label;
      const group = groups.get(key) ?? { label, entries: [] as SavedVideo[] };
      group.entries.push(item);
      groups.set(key, group);
    }
    return [...groups.values()];
  });

  $effect(() => {
    const currentType = type;
    void viewing.savedRevision;
    let active = true;
    loading = true;
    error = '';
    void listSavedVideos(currentType, mediaGuid).then((result) => {
      if (active) items = result;
    }).catch(() => {
      if (active) error = 'Could not load your saved videos.';
    }).finally(() => {
      if (active) loading = false;
    });
    return () => { active = false; };
  });

  async function remove(item: SavedVideo) {
    busy = item.id;
    error = '';
    try {
      await removeSavedVideo(type, item.id);
      items = items.filter((entry) => entry.id !== item.id);
    } catch {
      error = 'Could not remove the saved item.';
    } finally {
      busy = '';
    }
  }
</script>

<section class="mx-auto max-w-4xl space-y-5">
  <header class="flex flex-wrap items-center justify-between gap-3">
    {#if mediaGuid}
      <h2 class="font-semibold">{title}</h2>
      <a href="/bookmarks" class="link link-hover text-xs">All bookmarks</a>
    {:else}
      <h1 class="text-2xl font-bold">{title}</h1>
    {/if}
    {#if type === 'bookmark' && !mediaGuid}
      <label class="flex items-center gap-2 text-sm">Group by
        <select class="select select-sm" bind:value={groupBy}>
          <option value="video">Video</option>
          <option value="channel">Channel</option>
          <option value="day">Day</option>
          <option value="month">Month</option>
        </select>
      </label>
    {/if}
  </header>
  {#if error}<p role="alert" class="alert alert-error">{error}</p>{/if}
  {#if loading && !items.length}
    <span class="loading loading-spinner" aria-label="Loading"></span>
  {:else if !items.length && !error}
    <p class="text-base-content/60">{type === 'bookmark' ? 'No bookmarks yet.' : 'No videos saved for later.'}</p>
  {/if}

  {#each groups as group}
    {#if group.label}<h2 class="font-semibold">{group.label}</h2>{/if}
    <ul class="divide-y divide-base-300 rounded-box border border-base-300">
      {#each group.entries as item (item.id)}
        <li class="flex flex-wrap items-center gap-3 p-3">
          {#if onSeek}
            <button type="button" class="link-hover min-w-0 flex-1 text-left text-sm" onclick={() => onSeek?.(item.seconds)}>
              {item.name} · {timestamp(item.seconds)}
            </button>
          {:else}
            <a class="link-hover min-w-0 flex-1" href={`/watch/${item.mediaGuid}${type === 'bookmark' ? `?t=${item.seconds}` : ''}`}>
              <span class="block font-medium">{type === 'bookmark' ? `${item.name} · ${timestamp(item.seconds)}` : item.title}</span>
              <span class="text-xs text-base-content/60">
                {type === 'bookmark' ? `${item.title} · ` : ''}{item.creator}
              </span>
            </a>
          {/if}
          {#if type === 'bookmark'}
            <button type="button" class="btn btn-sm btn-ghost"
              onclick={() => { edit = item; editorOpen = true; }}>Edit</button>
          {/if}
          <button type="button" class="btn btn-sm btn-ghost" disabled={busy !== ''}
            onclick={() => remove(item)}>Remove</button>
        </li>
      {/each}
    </ul>
  {/each}
</section>

{#if edit}
  <BookmarkEditor bind:open={editorOpen} item={edit} seconds={edit.seconds} id={edit.id} initialName={edit.name} {duration} />
{/if}
