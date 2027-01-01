<script lang="ts">
  import { untrack } from 'svelte';
  import BookmarkLibrary from './personalLibrary/BookmarkLibrary.svelte';
  import ChannelList from './personalLibrary/FollowingChannels.svelte';
  import LibraryCleanup from './personalLibrary/LibraryCleanup.svelte';
  import LibraryRules from './personalLibrary/LibraryRules.svelte';
  import PlaylistAppearance from './personalLibrary/PlaylistAppearance.svelte';
  import VideoActions from './personalLibrary/VideoActions.svelte';
  import {
    channelDisplayName, libraryEntry, matchingCatalog, mediaDetails, personalFilter, personalLibrary
  } from '#lib/personalLibrary.svelte.js';
  import BulkTags from '#lib/components/tags/BulkTags.svelte';
  import SearchStatusBanner from '#lib/components/SearchStatusBanner.svelte';
  import { requiresLogin } from '#lib/frontendAccess.js';
  import { page } from '$app/state';
  import { goto } from '$app/navigation';
  import { onMount } from 'svelte';
  import { Select } from '#lib/components/ui/index.js';
  import {
    ChevronLeft,
    ChevronRight,
    CircleAlert,
    LayoutList,
    ListMusic,
    Pen,
    Play,
    Plus
  } from '@lucide/svelte';
  import { getUserPlaylist, listUserPlaylists, resolveUserPlaylist, type UserPlaylist } from '#lib/api/userPlaylists.js';
  import {
    listProviderPlaylistLibrary,
    type ProviderPlaylistLibraryItem
  } from '#lib/api/playlists.js';
  import {
    accentFor,
    formatBytes,
    formatDuration,
    formatRelativeDate,
    formatViews,
    initialsFor
  } from '#lib/media.js';
  import { listWatchHistory, type WatchState } from '#lib/api/watchState.js';
  import { listLikedMedia } from '#lib/api/mediaLikes.js';

  let { personal = false }: { personal?: boolean } = $props();

  interface MediaCard {
    mediaGuid: string;
    title: string;
    thumbnailStoragePath?: string | null;
    durationSeconds?: number | null;
    releaseDate?: string | null;
    viewCount?: number | null;
    wasLive: boolean;
    account: {
      accountId: number;
      platform: string;
      accountName: string;
      accountHandle: string;
    };
  }

  interface PagedResponse {
    items: MediaCard[];
    page: number;
    totalCount: number;
    hasMore: boolean;
  }

  interface Overview {
    inventory: {
      totalMedia: number;
      totalChannels: number;
      totalPlaylists: number;
      totalDownloads: number;
      totalBytes: number;
      totalDurationSeconds: number;
    };
    watchProgress: {
      watchedCount: number;
      watchedPercent: number;
    };
  }

  const pageSize = 24;
  const tabs = ['Videos', 'Playlists', 'History', 'Liked', 'Pinned', 'Dismissed', 'Bookmarks', 'Following', 'Visibility', 'Cleanup'] as const;
  type Tab = (typeof tabs)[number];

  const sortOptions = [
    { value: 'added_at:desc', name: 'Recently added' },
    { value: 'added_at:asc', name: 'Oldest added' },
    { value: 'release_date:desc', name: 'Release date (newest)' },
    { value: 'release_date:asc', name: 'Release date (oldest)' },
    { value: 'title:asc', name: 'Title A–Z' },
    { value: 'view_count:desc', name: 'Most viewed' },
    { value: 'duration:desc', name: 'Longest first' }
  ];

  interface UserPlaylistCard {
    playlist: UserPlaylist;
    firstGuid: string | null;
  }

  interface PlatformPlaylistCard {
    playlist: ProviderPlaylistLibraryItem;
  }

  let preferencesReady = $state(false);
  let preferencesError = $state('');
  let requestId = 0;
  let playlistRequestId = 0;
  let tagging = $state(false);
  let selectedVideos = $state<string[]>([]);
  let sort = $state('added_at:desc');
  let playlistsRequested = $state(false);
  let userPlaylistCards = $state<UserPlaylistCard[]>([]);
  let userPlaylistsLoading = $state(false);
  let userPlaylistsError = $state<string | null>(null);
  let platformPlaylistCards = $state<PlatformPlaylistCard[]>([]);
  let platformPlaylistsLoading = $state(false);
  let platformPlaylistsError = $state<string | null>(null);
  let currentPage = $state(1);
  let items = $state<MediaCard[]>([]);
  let totalCount = $state(0);
  let hasMore = $state(false);
  let loading = $state(true);
  let loadError = $state<string | null>(null);
  let needsLogin = $state(false);
  let overview = $state<Overview | null>(null);
  let historyStates = $state<Record<string, WatchState>>({});
  let likedAtByGuid = $state<Record<string, string>>({});

  const totalPages = $derived(Math.max(1, Math.ceil(totalCount / pageSize)));
  const activeTab = $derived(personal
    ? (tabs.find((tab) => tab === page.url.searchParams.get('tab')) ?? 'Videos')
    : 'Videos');
  const videoTab = $derived(activeTab === 'Videos' || activeTab === 'History' || activeTab === 'Liked' ||
    activeTab === 'Pinned' || activeTab === 'Dismissed' || activeTab === 'Following');
  const browsingEntries = $derived(personalLibrary.entries
    .filter((entry) => ['pin', 'dismiss', 'visibility', 'follow'].includes(entry.kind))
    .map((entry) => JSON.stringify(entry)).join('|'));
  const playlistSettings = $derived(personalLibrary.entries.filter((entry) => entry.kind === 'playlist')
    .map((entry) => JSON.stringify(entry)).join('|'));

  onMount(() => {
    void loadOverview();
    if (personal) void loadPreferences();
  });

  async function loadPreferences() {
    preferencesError = '';
    try {
      await personalLibrary.load();
      preferencesReady = true;
    } catch (err) {
      preferencesError = err instanceof Error ? err.message : 'Could not load personal preferences.';
    }
  }

  $effect(() => {
    if (personal && !preferencesReady) return;
    if (activeTab === 'Playlists') {
      void playlistSettings;
      void browsingEntries;
      untrack(() => { void loadUserPlaylistCards(); });
      if (!untrack(() => playlistsRequested)) {
        playlistsRequested = true;
        void loadPlatformPlaylistCards();
      }
    }
    if (videoTab) {
      if (personal) void browsingEntries;
      untrack(() => { void loadPage(1); });
    }
  });

  async function loadOverview() {
    try {
      const response = await fetch('/api/global/statistics/overview');
      if (response.ok) {
        overview = (await response.json()) as Overview;
      }
    } catch {
      // Stat cards are decorative; the grid is the page's real content.
    }
  }

  async function loadPage(target: number) {
    const request = ++requestId;
    const tab = activeTab;
    const isCurrent = () => request === requestId && tab === activeTab;
    loading = true;
    loadError = null;
    needsLogin = false;

    function showLocalPage(cards: MediaCard[]) {
      const lastPage = Math.max(1, Math.ceil(cards.length / pageSize));
      currentPage = Math.min(target, lastPage);
      items = cards.slice((currentPage - 1) * pageSize, currentPage * pageSize);
      totalCount = cards.length;
      hasMore = currentPage < lastPage;
    }

    try {
      const visible = personalFilter();
      const filtering = personal && personalLibrary.entries.some((entry) => entry.kind === 'dismiss' || entry.kind === 'visibility');
      if (tab === 'History' || tab === 'Liked') {
        const firstPage = filtering ? 1 : target;
        const batchSize = filtering ? 100 : pageSize;
        const cards: MediaCard[] = [];
        const history: Record<string, WatchState> = {};
        const likes: Record<string, string> = {};
        for (let index = firstPage; ; index++) {
          const data = tab === 'History'
            ? await listWatchHistory(index, batchSize)
            : await listLikedMedia(index, batchSize);
          if (!isCurrent()) return;
          for (const item of data.items) {
            if (filtering && !visible(item.media)) continue;
            cards.push(item.media);
            if ('watchState' in item) history[item.media.mediaGuid] = item.watchState;
            if ('like' in item && item.like.likedAt) likes[item.media.mediaGuid] = item.like.likedAt;
          }
          if (!filtering) {
            items = cards;
            currentPage = data.page;
            totalCount = data.totalCount;
            hasMore = data.hasMore;
            break;
          }
          if (!data.hasMore || !data.items.length) {
            showLocalPage(cards);
            break;
          }
        }
        historyStates = history;
        likedAtByGuid = likes;
        return;
      }

      if (tab === 'Pinned' || tab === 'Dismissed') {
        const kind = tab === 'Pinned' ? 'pin' : 'dismiss';
        const ids = personalLibrary.entries.filter((entry) => entry.kind === kind).map((entry) => entry.id);
        const details = await mediaDetails(ids);
        if (!isCurrent()) return;
        showLocalPage(ids.flatMap((id) => {
          const card = details.get(id);
          return card && (tab === 'Dismissed' || visible(card)) ? [card] : [];
        }));
        return;
      }

      if (tab === 'Following' || filtering) {
        const followed = new Set(personalLibrary.entries.filter((entry) => entry.kind === 'follow').map((entry) => entry.id));
        const cards = tab === 'Following' && followed.size === 0 ? [] : await matchingCatalog(
          (card) => visible(card) && (tab !== 'Following' || followed.has(String(card.account.accountId))), sort
        );
        if (isCurrent()) showLocalPage(cards);
        return;
      }

      const [sortBy, sortOrder] = sort.split(':');
      const query = new URLSearchParams({ page: String(target), pageSize: String(pageSize), sortBy, sortOrder });
      const response = await fetch(`/api/metadata?${query}`);
      if (!isCurrent()) return;
      if (requiresLogin(response.status)) {
        needsLogin = true;
        loadError = 'Your session has expired.';
        return;
      }
      if (!response.ok) {
        loadError = `Could not load your library (status ${response.status}).`;
        return;
      }
      const data = (await response.json()) as PagedResponse;
      if (!isCurrent()) return;
      items = data.items;
      currentPage = data.page;
      totalCount = data.totalCount;
      hasMore = data.hasMore;
    } catch (err) {
      if (isCurrent()) loadError = err instanceof Error ? err.message : 'Could not load your library.';
    } finally {
      if (isCurrent()) loading = false;
    }
  }

  function changeSort() {
    void loadPage(1);
  }

  function selectTab(tab: Tab) {
    const url = new URL(page.url.href);
    if (tab === 'Videos') {
      url.searchParams.delete('tab');
    } else {
      url.searchParams.set('tab', tab);
    }
    void goto(`${url.pathname}${url.search}`, { replace: true, reset: false });
  }

  async function loadUserPlaylistCards() {
    const request = ++playlistRequestId;
    userPlaylistsLoading = true;
    userPlaylistsError = null;
    try {
      const list = await listUserPlaylists();
      // Resolve smart playlists against the same catalog scan.
      let catalog: ReturnType<typeof matchingCatalog> | undefined;
      const getCatalog = () => catalog ??= matchingCatalog(() => true);
      const details = await Promise.all(list.map(async (playlist) => {
        try {
          const detail = await getUserPlaylist(playlist.playlistId);
          return await resolveUserPlaylist(detail, getCatalog);
        } catch (err) {
          if (libraryEntry('playlist', playlist.playlistId)?.field) throw err;
          return playlist;
        }
      }));
      if (request !== playlistRequestId) return;
      userPlaylistCards = details.map((playlist) => ({
        playlist,
        firstGuid: playlist.items?.[0]?.mediaGuid ?? null
      }));
    } catch (err) {
      if (request === playlistRequestId)
        userPlaylistsError = err instanceof Error ? err.message : 'Could not load your playlists.';
    } finally {
      if (request === playlistRequestId) userPlaylistsLoading = false;
    }
  }

  async function loadPlatformPlaylistCards() {
    platformPlaylistsLoading = true;
    platformPlaylistsError = null;
    try {
      const list = await listProviderPlaylistLibrary();
      platformPlaylistCards = list.map((playlist) => ({ playlist }));
    } catch (err) {
      platformPlaylistsError = err instanceof Error ? err.message : 'Could not load downloaded playlists.';
    } finally {
      platformPlaylistsLoading = false;
    }
  }

  function userPlaylistMeta(card: UserPlaylistCard): string {
    const count = card.playlist.itemCount;
    return [
      `${count} ${count === 1 ? 'video' : 'videos'}`,
      libraryEntry('playlist', card.playlist.playlistId)?.field ? 'Smart playlist' : null,
      formatRelativeDate(card.playlist.updatedAt) ? `updated ${formatRelativeDate(card.playlist.updatedAt)}` : null
    ]
      .filter(Boolean)
      .join(' · ');
  }

  function platformPlaylistMeta(card: PlatformPlaylistCard): string {
    const playlist = card.playlist;
    return [
      `${playlist.itemCount} ${playlist.itemCount === 1 ? 'video' : 'videos'}`
    ]
      .filter(Boolean)
      .join(' · ');
  }

  function metaLine(card: MediaCard): string {
    return [formatViews(card.viewCount), card.wasLive ? 'was live' : null]
      .filter(Boolean)
      .join(' · ');
  }

  function cardHref(card: MediaCard): string {
    if (activeTab === 'History') {
      const state = historyStates[card.mediaGuid];
      const position = state?.positionSeconds ?? 0;
      if (position > 0 && !state?.completed) {
        return `/watch/${card.mediaGuid}?t=${Math.floor(position)}`;
      }
    }
    return `/watch/${card.mediaGuid}`;
  }

  function cardMetaLine(card: MediaCard): string {
    if (activeTab === 'History') {
      const state = historyStates[card.mediaGuid];
      return [
        state?.positionSeconds ? `at ${formatDuration(state.positionSeconds)}` : null,
        state?.completed ? 'watched' : null,
        state?.lastPlayedAt ? formatRelativeDate(state.lastPlayedAt) : null
      ]
        .filter(Boolean)
        .join(' · ');
    }

    if (activeTab === 'Liked') {
      return [likedAtByGuid[card.mediaGuid] ? `liked ${formatRelativeDate(likedAtByGuid[card.mediaGuid])}` : null]
        .filter(Boolean)
        .join(' · ');
    }

    return [metaLine(card), formatRelativeDate(card.releaseDate)].filter(Boolean).join(' · ');
  }

  function gridSummary(): string {
    if (loading) {
      return 'Loading...';
    }
    if (activeTab === 'History') {
      return `${totalCount} ${totalCount === 1 ? 'history item' : 'history items'}`;
    }
    if (activeTab === 'Liked') {
      return `${totalCount} liked ${totalCount === 1 ? 'title' : 'titles'}`;
    }
    return `${totalCount} ${totalCount === 1 ? 'title' : 'titles'} on the server`;
  }

  function emptyTitle(): string {
    if (activeTab === 'Pinned') return 'No visible pinned videos';
    if (activeTab === 'Dismissed') return 'No dismissed videos';
    if (activeTab === 'Following') return 'No visible videos from followed channels';
    if (activeTab === 'History') {
      return 'No watch history yet';
    }
    if (activeTab === 'Liked') {
      return 'No liked videos yet';
    }
    return 'No titles yet';
  }

  function emptyDescription(): string {
    if (activeTab === 'History') {
      return 'Start a video and it will appear here.';
    }
    if (activeTab === 'Liked') {
      return 'Like videos from the watch page and they will show up here.';
    }
    return activeTab === 'Videos' && !personal ? 'Queue something from the Download page and it will show up here once processed.' : '';
  }

  function thumbnailUrl(card: MediaCard): string | null {
    return card.thumbnailStoragePath ? `/api/media/watch/${card.mediaGuid}/thumbnail` : null;
  }

  function hideBrokenImage(event: Event) {
    if (event.currentTarget instanceof HTMLImageElement) {
      event.currentTarget.hidden = true;
    }
  }
</script>

<svelte:head>
  <title>{personal ? 'Personal Library' : 'Library'} · FrostStream</title>
</svelte:head>

<SearchStatusBanner />

<section aria-labelledby="library-title">
  <div class="flex flex-wrap items-start justify-between gap-4">
    <div>
      <h1 id="library-title" class="text-2xl font-bold tracking-tight text-base-content">{personal ? 'Personal Library' : 'Library'}</h1>
      <p class="mt-1 text-sm text-base-content/50">{personal ? 'Your playlists, history, and liked videos.' : 'All videos on this server.'}</p>
    </div>
  </div>

  <div class="mt-6 grid gap-4 sm:grid-cols-2 xl:grid-cols-4" aria-label="Library overview">
    <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
      <p class="text-[10px] font-bold uppercase tracking-[0.08em] text-base-content/40">Videos</p>
      <p class="mt-3 text-3xl font-bold text-base-content">{overview?.inventory.totalMedia ?? totalCount}</p>
      <p class="mt-1 text-xs text-base-content/50">
        {overview ? `across ${overview.inventory.totalChannels} channels` : 'in your library'}
      </p>
    </div>
    <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
      <p class="text-[10px] font-bold uppercase tracking-[0.08em] text-base-content/40">Downloaded</p>
      <p class="mt-3 text-3xl font-bold text-base-content">{overview?.inventory.totalDownloads ?? '—'}</p>
      <p class="mt-1 text-xs text-base-content/50">
        {overview ? `${formatBytes(overview.inventory.totalBytes)} on disk` : 'download jobs'}
      </p>
    </div>
    {#if personal}
    <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
      <p class="text-[10px] font-bold uppercase tracking-[0.08em] text-base-content/40">Playlists</p>
      <p class="mt-3 text-3xl font-bold text-base-content">{overview?.inventory.totalPlaylists ?? '—'}</p>
      <p class="mt-1 text-xs text-base-content/50">on this server</p>
    </div>
    <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
      <p class="text-[10px] font-bold uppercase tracking-[0.08em] text-base-content/40">Watched</p>
      <p class="mt-3 text-3xl font-bold text-base-content">{overview?.watchProgress.watchedCount ?? '—'}</p>
      <p class="mt-1 text-xs text-base-content/50">
        {overview ? `${Math.round(overview.watchProgress.watchedPercent)}% of the library` : 'watch progress'}
      </p>
    </div>
    {/if}
  </div>

  {#if personal}
  <nav class="mt-7 flex flex-wrap gap-x-6 gap-y-2 border-b border-base-300/70" aria-label="Library sections">
    {#each tabs as tab}
      <button
        type="button"
        onclick={() => selectTab(tab)}
        class={[
          '-mb-px border-b-2 pb-2.5 text-sm font-medium transition',
          activeTab === tab
            ? 'border-primary font-semibold text-base-content'
            : 'border-transparent text-base-content/50 hover:text-base-content/80'
        ]}
        aria-current={activeTab === tab ? 'page' : undefined}
      >
        {tab}
      </button>
    {/each}
  </nav>
  {/if}

  {#if personal && !preferencesReady}
    {#if preferencesError}
      <p role="alert" class="mt-5 text-sm text-error">{preferencesError}</p>
      <button class="btn btn-sm btn-neutral mt-2" onclick={loadPreferences}>Retry</button>
    {:else}
      <span class="loading loading-spinner mt-5" aria-label="Loading personal library"></span>
    {/if}
  {:else if activeTab === 'Bookmarks'}
    <BookmarkLibrary />
  {:else if activeTab === 'Visibility'}
    <LibraryRules />
  {:else if activeTab === 'Cleanup'}
    <LibraryCleanup />
  {:else if videoTab}
    {#if activeTab === 'Following'}
      <div class="mt-5"><ChannelList /></div>
    {/if}
    <div class="mt-5 flex flex-wrap items-center justify-between gap-3">
      <p class="text-sm text-base-content/50">
        {gridSummary()}
      </p>
      {#if activeTab === 'Videos'}
        <div class="w-48 max-w-full">
          <Select items={personal ? sortOptions : sortOptions.filter((option) => option.value !== 'view_count:desc')} bind:value={sort} onchange={changeSort} aria-label="Sort library" class="text-sm" />
        </div>
      {/if}
    </div>

    {#if personal && (tagging || (!loading && !loadError && items.length > 0))}
      <button type="button" class="btn btn-sm btn-neutral mt-4" aria-expanded={tagging}
        onclick={() => { tagging = !tagging; if (!tagging) selectedVideos = []; }}>
        {tagging ? 'Done tagging' : 'Bulk tag videos'}
      </button>
      {#if tagging}
        <BulkTags target="videos" ids={selectedVideos} onClear={() => { selectedVideos = []; }} />
      {/if}
    {/if}

    {#if loadError}
      <div
        class="alert alert-error mt-6 text-sm"
        role="alert"
      >
        <CircleAlert class="h-4 w-4 shrink-0" />
        <span>{loadError}</span>
        {#if needsLogin && requiresLogin(401)}
          <a class="btn btn-sm btn-primary ml-auto text-xs" href="/auth/login">
            Log in again
          </a>
        {/if}
      </div>
    {:else if loading}
      <div class="mt-16 flex justify-center">
        <span class="loading loading-spinner loading-md"></span>
      </div>
    {:else if items.length === 0}
      <div class="mt-10 rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-10 text-center">
        <LayoutList class="mx-auto h-10 w-10 text-base-content/30" />
        <p class="mt-4 text-sm font-semibold text-base-content/80">{emptyTitle()}</p>
        <p class="mt-1 text-sm text-base-content/50">{emptyDescription()}</p>
        {#if activeTab === 'Videos'}
          <a class="btn btn-sm btn-primary mt-5 text-xs" href="/download">
            Go to Download
          </a>
        {/if}
      </div>
    {:else}
      <div class="mt-5 grid gap-5 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4 2xl:grid-cols-5">
        {#each items as card (card.mediaGuid)}
          <article class="group min-w-0">
            {#if tagging}
              <label class="mb-2 flex items-center gap-2 text-xs">
                <input type="checkbox" class="checkbox checkbox-sm" checked={selectedVideos.includes(card.mediaGuid)}
                  onchange={(event) => {
                    selectedVideos = event.currentTarget.checked
                      ? [...selectedVideos, card.mediaGuid]
                      : selectedVideos.filter((id) => id !== card.mediaGuid);
                  }} aria-label={`Select ${card.title}`} />
                Select
              </label>
            {/if}
            <a
              href={cardHref(card)}
              class={`relative block aspect-video w-full overflow-hidden rounded-box bg-gradient-to-br ${accentFor(card.mediaGuid)} text-left shadow-lg shadow-black/20 transition duration-300 group-hover:-translate-y-1 group-hover:shadow-xl group-hover:shadow-black/30`}
              aria-label={`Play ${card.title}`}
            >
              <span
                class="absolute left-1/2 top-1/2 -translate-x-1/2 -translate-y-1/2 text-3xl font-black text-base-content/30"
              >
                {initialsFor(card.account.accountName)}
              </span>
              {#if thumbnailUrl(card)}
                <img
                  src={thumbnailUrl(card)}
                  alt=""
                  loading="lazy"
                  decoding="async"
                  class="absolute inset-0 h-full w-full object-cover"
                  onerror={hideBrokenImage}
                />
              {/if}
              <span
                class="absolute left-3 top-3 rounded-field bg-neutral px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wide text-neutral-content"
              >
                {card.account.platform}
              </span>
              {#if formatDuration(card.durationSeconds)}
                <span
                  class="absolute bottom-3 right-3 rounded bg-neutral px-1.5 py-0.5 text-[10px] font-semibold text-neutral-content"
                >
                  {formatDuration(card.durationSeconds)}
                </span>
              {/if}
              <span
                class="absolute left-1/2 top-1/2 grid h-12 w-12 -translate-x-1/2 -translate-y-1/2 scale-90 place-items-center rounded-full bg-neutral text-neutral-content opacity-0 shadow-xl transition duration-200 group-hover:scale-100 group-hover:opacity-100"
              >
                <Play class="ml-0.5 h-5 w-5" />
              </span>
            </a>
            <div class="mt-3 flex min-w-0 gap-3 px-1">
              <a
                href={`/channel/${card.account.accountId}`}
                aria-label={`Open ${card.account.accountName}'s channel`}
                class={`relative mt-0.5 grid h-8 w-8 shrink-0 place-items-center overflow-hidden rounded-full bg-gradient-to-br ${accentFor(card.mediaGuid)} text-[10px] font-bold text-base-content`}
              >
                {initialsFor(card.account.accountName)}
                <img
                  src={`/api/media/watch/accounts/${card.account.accountId}/avatar`}
                  alt=""
                  loading="lazy"
                  decoding="async"
                  class="absolute inset-0 h-full w-full object-cover"
                  onerror={hideBrokenImage}
                />
              </a>
              <div class="min-w-0">
                <h3 class="line-clamp-2 text-sm font-semibold leading-snug text-base-content/90">
                  {card.title}
                </h3>
                <p class="mt-1 truncate text-xs text-base-content/50">
                  <a href={`/channel/${card.account.accountId}`} class="hover:text-base-content/80">
                    {personal ? channelDisplayName(card.account) : card.account.accountName}
                  </a>
                </p>
                <p class="mt-0.5 truncate text-xs text-base-content/40">
                  {cardMetaLine(card)}
                </p>
              </div>
            </div>
            {#if personal}
              <div class="mt-2 px-1"><VideoActions mediaGuid={card.mediaGuid} /></div>
            {/if}
          </article>
        {/each}
      </div>

      <div class="mt-8 flex items-center justify-between border-t border-base-300/70 pt-5">
        <p class="text-xs text-base-content/40">
          Page {currentPage} of {totalPages}
        </p>
        <div class="flex gap-2">
          <button class="btn btn-sm btn-neutral text-xs" disabled={currentPage <= 1 || loading} onclick={() => loadPage(currentPage - 1)}>
            <ChevronLeft class="mr-1 h-3.5 w-3.5" />
            Previous
          </button>
          <button class="btn btn-sm btn-neutral text-xs" disabled={!hasMore || loading} onclick={() => loadPage(currentPage + 1)}>
            Next
            <ChevronRight class="ml-1 h-3.5 w-3.5" />
          </button>
        </div>
      </div>
    {/if}
  {:else if activeTab === 'Playlists'}
    <section class="mt-6" aria-labelledby="your-playlists-title">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <h2 id="your-playlists-title" class="text-lg font-bold text-base-content">Your playlists</h2>
        <a class="btn btn-sm btn-neutral text-xs" href="/profile/playlists">
          <Plus class="mr-1.5 h-4 w-4" />
          New playlist
        </a>
      </div>

      {#if userPlaylistsError}
        <div
          class="alert alert-error mt-4 text-sm"
          role="alert"
        >
          <CircleAlert class="h-4 w-4 shrink-0" />
          <span>{userPlaylistsError}</span>
        </div>
      {:else if userPlaylistsLoading}
        <div class="mt-10 flex justify-center">
          <span class="loading loading-spinner loading-md"></span>
        </div>
      {:else if userPlaylistCards.length === 0}
        <div class="mt-4 rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-10 text-center">
          <ListMusic class="mx-auto h-10 w-10 text-base-content/30" />
          <p class="mt-4 text-sm font-semibold text-base-content/80">No playlists yet</p>
          <p class="mt-1 text-sm text-base-content/50">
            Create one from your profile, or save a video to a playlist from the watch page.
          </p>
        </div>
      {:else}
        <div class="mt-4 grid gap-5 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4 2xl:grid-cols-5">
          {#each userPlaylistCards as card (card.playlist.playlistId)}
            <article class="group min-w-0">
              <a
                href={card.firstGuid
                  ? `/watch/${card.firstGuid}?ulist=${encodeURIComponent(card.playlist.playlistId)}`
                  : `/profile/playlists/${encodeURIComponent(card.playlist.playlistId)}`}
                class={`relative block aspect-video w-full overflow-hidden rounded-box bg-gradient-to-br ${accentFor(card.playlist.playlistId)} text-left shadow-lg shadow-black/20 transition duration-300 group-hover:-translate-y-1 group-hover:shadow-xl group-hover:shadow-black/30`}
                aria-label={card.firstGuid ? `Play playlist ${card.playlist.name}` : `Edit playlist ${card.playlist.name}`}
              >
                <PlaylistAppearance playlistId={card.playlist.playlistId} class="absolute left-1/2 top-1/2 h-10 w-10 -translate-x-1/2 -translate-y-1/2 text-base-content/30" />
                {#if card.firstGuid}
                  <img
                    src={`/api/media/watch/${card.firstGuid}/thumbnail`}
                    alt=""
                    loading="lazy"
                    decoding="async"
                    class="absolute inset-0 h-full w-full object-cover"
                    onerror={hideBrokenImage}
                  />
                {/if}
                <span
                  class="absolute bottom-0 left-0 right-0 flex items-center justify-between bg-neutral px-3 py-1.5 text-[11px] font-semibold text-neutral-content backdrop-blur-sm"
                >
                  <span class="flex items-center gap-1.5">
                    <PlaylistAppearance playlistId={card.playlist.playlistId} class="h-3.5 w-3.5" />
                    Playlist
                  </span>
                  {card.playlist.itemCount} {card.playlist.itemCount === 1 ? 'video' : 'videos'}
                </span>
                {#if card.firstGuid}
                  <span
                    class="absolute left-1/2 top-1/2 grid h-12 w-12 -translate-x-1/2 -translate-y-1/2 scale-90 place-items-center rounded-full bg-neutral text-neutral-content opacity-0 shadow-xl transition duration-200 group-hover:scale-100 group-hover:opacity-100"
                  >
                    <Play class="ml-0.5 h-5 w-5" />
                  </span>
                {/if}
              </a>
              <div class="mt-3 flex min-w-0 items-start justify-between gap-2 px-1">
                <div class="min-w-0">
                  <h3 class="line-clamp-2 text-sm font-semibold leading-snug text-base-content/90">
                    {card.playlist.name}
                  </h3>
                  <p class="mt-1 truncate text-xs text-base-content/40">{userPlaylistMeta(card)}</p>
                </div>
                <a
                  href={`/profile/playlists/${encodeURIComponent(card.playlist.playlistId)}`}
                  class="mt-0.5 shrink-0 text-base-content/40 transition hover:text-base-content/80"
                  title="Edit playlist"
                  aria-label={`Edit playlist ${card.playlist.name}`}
                >
                  <Pen class="h-3.5 w-3.5" />
                </a>
              </div>
            </article>
          {/each}
        </div>
      {/if}
    </section>

    <section class="mt-10" aria-labelledby="downloaded-playlists-title">
      <h2 id="downloaded-playlists-title" class="text-lg font-bold text-base-content">Downloaded playlists</h2>

      {#if platformPlaylistsError}
        <div
          class="alert alert-error mt-4 text-sm"
          role="alert"
        >
          <CircleAlert class="h-4 w-4 shrink-0" />
          <span>{platformPlaylistsError}</span>
        </div>
      {:else if platformPlaylistsLoading}
        <div class="mt-10 flex justify-center">
          <span class="loading loading-spinner loading-md"></span>
        </div>
      {:else if platformPlaylistCards.length === 0}
        <div class="mt-4 rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-10 text-center">
          <ListMusic class="mx-auto h-10 w-10 text-base-content/30" />
          <p class="mt-4 text-sm font-semibold text-base-content/80">No downloaded playlists</p>
          <p class="mt-1 text-sm text-base-content/50">
            Queue a provider playlist from the Download page and it will show up here.
          </p>
        </div>
      {:else}
        <div class="mt-4 grid gap-5 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4 2xl:grid-cols-5">
          {#each platformPlaylistCards as card (card.playlist.playlistId)}
            <article class="group min-w-0">
              {#if card.playlist.firstMediaGuid}
                <a
                  href={`/watch/${card.playlist.firstMediaGuid}?list=${encodeURIComponent(card.playlist.playlistId)}`}
                  class={`relative block aspect-video w-full overflow-hidden rounded-box bg-gradient-to-br ${accentFor(card.playlist.playlistId)} text-left shadow-lg shadow-black/20 transition duration-300 group-hover:-translate-y-1 group-hover:shadow-xl group-hover:shadow-black/30`}
                  aria-label={`Play playlist ${card.playlist.title ?? 'Untitled provider playlist'}`}
                >
                  <ListMusic
                    class="absolute left-1/2 top-1/2 h-10 w-10 -translate-x-1/2 -translate-y-1/2 text-base-content/30"
                  />
                  <img
                    src={`/api/media/watch/${card.playlist.firstMediaGuid}/thumbnail`}
                    alt=""
                    loading="lazy"
                    decoding="async"
                    class="absolute inset-0 h-full w-full object-cover"
                    onerror={hideBrokenImage}
                  />
                  <span
                    class="absolute bottom-0 left-0 right-0 flex items-center justify-between bg-neutral px-3 py-1.5 text-[11px] font-semibold text-neutral-content backdrop-blur-sm"
                  >
                    <span class="flex items-center gap-1.5">
                      <ListMusic class="h-3.5 w-3.5" />
                      Playlist
                    </span>
                    {card.playlist.itemCount} {card.playlist.itemCount === 1 ? 'video' : 'videos'}
                  </span>
                  <span
                    class="absolute left-1/2 top-1/2 grid h-12 w-12 -translate-x-1/2 -translate-y-1/2 scale-90 place-items-center rounded-full bg-neutral text-neutral-content opacity-0 shadow-xl transition duration-200 group-hover:scale-100 group-hover:opacity-100"
                  >
                    <Play class="ml-0.5 h-5 w-5" />
                  </span>
                </a>
              {:else}
                <div
                  class="relative block aspect-video w-full overflow-hidden rounded-box bg-base-200/60 opacity-70"
                >
                  <ListMusic
                    class="absolute left-1/2 top-1/2 h-10 w-10 -translate-x-1/2 -translate-y-1/2 text-base-content/30"
                  />
                  <span
                    class="absolute bottom-0 left-0 right-0 bg-neutral px-3 py-1.5 text-[11px] font-semibold text-neutral-content"
                  >
                    Nothing downloaded yet
                  </span>
                </div>
              {/if}
              <div class="mt-3 min-w-0 px-1">
                <h3 class="line-clamp-2 text-sm font-semibold leading-snug text-base-content/90">
                  {card.playlist.title ?? 'Untitled provider playlist'}
                </h3>
                <p class="mt-1 truncate text-xs text-base-content/40">{platformPlaylistMeta(card)}</p>
              </div>
            </article>
          {/each}
        </div>
      {/if}
    </section>
  {/if}
</section>
