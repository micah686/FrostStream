<script lang="ts">
  import { untrack } from 'svelte';
  import { guidKey } from '#lib/viewing.svelte.js';
  import { personalLibrary, playlistPreferences, smartPlaylistItems, type SmartPlaylistRule } from '#lib/personalLibrary.svelte.js';
  import PlaylistBadge from './library/PlaylistBadge.svelte';
  import { CircleAlert, ListMusic, Play } from '@lucide/svelte';
  import { accentFor, formatDuration } from '#lib/media.js';
  import { getUserPlaylist } from '#lib/api/userPlaylists.js';
  import { getPlatformPlaylist } from '#lib/api/playlists.js';

  interface PanelEntry {
    /** Null when the entry is not playable (platform item not downloaded yet). */
    mediaGuid: string | null;
    title: string;
    subtitle: string | null;
    durationSeconds: number | null;
  }

  interface MediaSummary {
    title: string;
    durationSeconds?: number | null;
    account: { accountName: string };
  }

  interface Props {
    mediaGuid: string;
    playlistId: string;
    kind: 'user' | 'platform';
    /** Reports the ordered media guids after each load (null = entry not playable yet). */
    onEntriesChange?: (mediaGuids: (string | null)[]) => void;
  }

  let { mediaGuid, playlistId, kind, onEntriesChange }: Props = $props();

  let loading = $state(true);
  let loadError = $state<string | null>(null);
  let title = $state('Playlist');
  let subtitle = $state<string | null>(null);
  let entries = $state<PanelEntry[]>([]);
  let listElement = $state<HTMLOListElement | null>(null);

  const queryParam = $derived(kind === 'user' ? 'ulist' : 'list');
  const currentIndex = $derived(entries.findIndex((entry) => entry.mediaGuid !== null && guidKey(entry.mediaGuid) === guidKey(mediaGuid)));
  const playableCount = $derived(entries.filter((entry) => entry.mediaGuid !== null).length);

  $effect(() => {
    const id = playlistId;
    const source = kind;
    const matcher = source === 'user' ? playlistPreferences(id)?.smart : null;
    if (source === 'user') {
      void personalLibrary.ready;
      if (matcher) void personalLibrary.revision;
    }
    const controller = new AbortController();
    untrack(() => void load(id, source, matcher, controller.signal));
    return () => controller.abort();
  });

  // Keep the active row visible when the panel loads or the video changes.
  $effect(() => {
    if (loading || currentIndex < 0 || !listElement) {
      return;
    }
    const row = listElement.querySelector('[data-current="true"]');
    row?.scrollIntoView({ block: 'nearest' });
  });

  async function load(id: string, source: Props['kind'], matcher: SmartPlaylistRule | null | undefined, signal: AbortSignal) {
    loading = true;
    loadError = null;
    entries = [];
    onEntriesChange?.([]);
    try {
      const result = source === 'user' ? await loadUserPlaylist(id, matcher, signal) : await loadPlatformPlaylist(id);
      if (!signal.aborted) {
        title = result.title;
        subtitle = result.subtitle;
        entries = result.entries;
        onEntriesChange?.(entries.map((entry) => entry.mediaGuid));
      }
    } catch (err) {
      if (!signal.aborted) loadError = err instanceof Error ? err.message : 'Could not load the playlist.';
    } finally {
      if (!signal.aborted) loading = false;
    }
  }

  async function loadUserPlaylist(id: string, matcher: SmartPlaylistRule | null | undefined, signal: AbortSignal) {
    const playlist = await getUserPlaylist(id);
    if (matcher) {
      const media = await smartPlaylistItems(matcher, signal);
      return {
        title: playlist.name,
        subtitle: 'Smart playlist',
        entries: media.map((item) => ({
          mediaGuid: item.mediaGuid, title: item.title, subtitle: item.account.accountName,
          durationSeconds: item.durationSeconds ?? null
        }))
      };
    }
    const items = playlist.items ?? [];
    const summaries = await Promise.all(
      items.map(async (item): Promise<MediaSummary | null> => {
        try {
          const response = await fetch(`/api/metadata/${item.mediaGuid}`, { signal });
          return response.ok ? ((await response.json()) as MediaSummary) : null;
        } catch {
          return null;
        }
      })
    );
    return {
      title: playlist.name,
      subtitle: 'Your playlist',
      entries: items.map((item, index) => ({
        mediaGuid: item.mediaGuid,
        title: summaries[index]?.title ?? 'Media unavailable',
        subtitle: summaries[index]?.account.accountName ?? null,
        durationSeconds: summaries[index]?.durationSeconds ?? null
      }))
    };
  }

  async function loadPlatformPlaylist(id: string) {
    const playlist = await getPlatformPlaylist(id);
    return {
      title: playlist.title || playlist.sourceUrl,
      subtitle: 'Downloaded playlist',
      entries: (playlist.items ?? [])
        .slice()
        .sort((a, b) => a.playlistIndex - b.playlistIndex)
        .map((item) => ({
          mediaGuid: item.mediaGuid,
          title: item.entryTitle || item.entryUrl,
          subtitle: item.mediaGuid ? null : statusLabel(item.jobStatus),
          durationSeconds: null
        }))
    };
  }

  function statusLabel(jobStatus: string): string {
    const normalized = jobStatus.replace(/_/g, ' ').toLowerCase();
    return `Not available — ${normalized}`;
  }

  function thumbnailUrl(guid: string): string {
    return `/api/media/watch/${guid}/thumbnail`;
  }

  function hideBrokenImage(event: Event) {
    if (event.currentTarget instanceof HTMLImageElement) {
      event.currentTarget.hidden = true;
    }
  }
</script>

<section
  class="overflow-hidden rounded-box border-[length:var(--border)] border-base-300 bg-base-100 shadow-xl shadow-black/20"
  aria-label="Playlist"
>
  <header class="border-b border-base-300 px-4 py-3">
    <p class="flex items-center gap-1.5 text-[10px] font-bold uppercase tracking-[0.08em] text-base-content/50">
      {#if kind === 'user'}<PlaylistBadge id={playlistId} />{:else}<ListMusic class="h-3.5 w-3.5" />{/if}
      {subtitle ?? 'Playlist'}
    </p>
    <h2 class="mt-1 truncate text-sm font-bold text-base-content" {title}>{title}</h2>
    {#if !loading && !loadError}
      <p class="mt-0.5 text-xs text-base-content/50">
        {currentIndex >= 0 ? `${currentIndex + 1} / ${entries.length}` : `${entries.length} ${entries.length === 1 ? 'video' : 'videos'}`}
        {#if playableCount < entries.length}
          · {playableCount} available
        {/if}
      </p>
    {/if}
  </header>

  {#if loading}
    <div class="flex justify-center py-8">
      <span class="loading loading-spinner loading-sm"></span>
    </div>
  {:else if loadError}
    <div class="flex items-start gap-2 p-4 text-sm text-error" role="alert">
      <CircleAlert class="mt-0.5 h-4 w-4 shrink-0" />
      <span>{loadError}</span>
    </div>
  {:else if entries.length === 0}
    <p class="p-4 text-sm text-base-content/50">This playlist is empty.</p>
  {:else}
    <ol bind:this={listElement} class="max-h-[26rem] overflow-y-auto py-1.5">
      {#each entries as entry, index (index)}
        {@const isCurrent = entry.mediaGuid !== null && entry.mediaGuid === mediaGuid}
        <li data-current={isCurrent}>
          {#if entry.mediaGuid}
            <a
              href={`/watch/${entry.mediaGuid}?${queryParam}=${encodeURIComponent(playlistId)}`}
              aria-current={isCurrent ? 'page' : undefined}
              class={[
                'flex items-center gap-2.5 px-3 py-2 transition',
                isCurrent ? 'bg-primary/10' : 'hover:bg-base-300/60'
              ]}
            >
              <span class="grid w-5 shrink-0 place-items-center font-mono text-[11px] text-base-content/40">
                {#if isCurrent}
                  <Play class="h-3 w-3 text-primary" />
                {:else}
                  {index + 1}
                {/if}
              </span>
              <span
                class={`relative block aspect-video w-20 shrink-0 overflow-hidden rounded-field bg-gradient-to-br ${accentFor(entry.mediaGuid)}`}
              >
                <img
                  src={thumbnailUrl(entry.mediaGuid)}
                  alt=""
                  loading="lazy"
                  decoding="async"
                  class="absolute inset-0 h-full w-full object-cover"
                  onerror={hideBrokenImage}
                />
                {#if formatDuration(entry.durationSeconds)}
                  <span class="absolute bottom-1 right-1 rounded bg-neutral px-1 py-0.5 text-[9px] font-semibold text-neutral-content">
                    {formatDuration(entry.durationSeconds)}
                  </span>
                {/if}
              </span>
              <span class="min-w-0">
                <span
                  class={[
                    'line-clamp-2 text-xs font-semibold leading-snug',
                    isCurrent ? 'text-primary' : 'text-base-content/90'
                  ]}
                >
                  {entry.title}
                </span>
                {#if entry.subtitle}
                  <span class="mt-0.5 block truncate text-[11px] text-base-content/50">{entry.subtitle}</span>
                {/if}
              </span>
            </a>
          {:else}
            <div class="flex items-center gap-2.5 px-3 py-2 opacity-50">
              <span class="grid w-5 shrink-0 place-items-center font-mono text-[11px] text-base-content/40">
                {index + 1}
              </span>
              <span class="relative block aspect-video w-20 shrink-0 overflow-hidden rounded-field bg-base-300/70"></span>
              <span class="min-w-0">
                <span class="line-clamp-2 text-xs font-semibold leading-snug text-base-content/60">{entry.title}</span>
                {#if entry.subtitle}
                  <span class="mt-0.5 block truncate text-[11px] text-base-content/40">{entry.subtitle}</span>
                {/if}
              </span>
            </div>
          {/if}
        </li>
      {/each}
    </ol>
  {/if}
</section>
