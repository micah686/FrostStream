<script lang="ts">
  import { translate } from '#lib/household.js';
  const t = (key:string)=>translate(page.data.preferences?.language,key);
  import TagFilter from '#lib/components/discovery/TagFilter.svelte';
  import { browsingHidden, browsingWatchState, discoveryHistory, includesTags, loadBrowsingHistory } from '#lib/discovery.svelte.js';
  import BatchMediaToolbar from '#lib/components/library/BatchMediaToolbar.svelte';
  import { contentType, contentTypes, groupByDate, watchedState, watchedStates } from '#lib/libraryFilters.js';
  import { getJson } from '#lib/api/http.js';
  import type { AccountSummary } from '#lib/api/accounts.js';
  import PlaylistBadge from '#lib/components/library/PlaylistBadge.svelte';
  import { favoriteChannels, followedChannels, playlistPreferences } from '#lib/personalLibrary.svelte.js';
  import MediaCardFrame from '#lib/components/MediaCardFrame.svelte';
  import { gridClasses, viewing } from '#lib/viewing.svelte.js';
  import SearchStatusBanner from '#lib/components/SearchStatusBanner.svelte';
  import { requiresLogin } from '#lib/frontendAccess.js';
  import { page } from '$app/state';
  import { goto } from '$app/navigation';
  import { onMount, untrack } from 'svelte';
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
  import { getUserPlaylist, listUserPlaylists, type UserPlaylist } from '#lib/api/userPlaylists.js';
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
  import { listWatchHistory, type MediaCard, type WatchState } from '#lib/api/watchState.js';
  import { listLikedMedia } from '#lib/api/mediaLikes.js';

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
  const tabs = ['Videos', 'Playlists', 'History', 'Liked'] as const;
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
  let selectedTags = $state<string[]>([]);
  let selectedWatch = $state<keyof typeof watchedStates>('all');
  let selectedType = $state<keyof typeof contentTypes>('all');
  let selectedChannel = $state<AccountSummary | null>(null);
  let channels = $state<AccountSummary[]>([]);
  let batch = $state(false);
  let selectedMedia = $state<MediaCard[]>([]);
  let groupDates = $state(true);
  let totalCount = $state(0);
  let hasMore = $state(false);
  let pageRequest: AbortController | undefined;
  let loading = $state(true);
  let loadError = $state<string | null>(null);
  let needsLogin = $state(false);
  let overview = $state<Overview | null>(null);
  let historyStates = $state<Record<string, WatchState>>({});
  let likedAtByGuid = $state<Record<string, string>>({});


  const channelIds = $derived([...new Set([...favoriteChannels(), ...followedChannels()])].sort((a, b) => a - b).join(','));
  const hasFilters = $derived(!!(selectedTags.length || selectedWatch !== 'all' || selectedType !== 'all' || selectedChannel));
  const matchingItems = $derived(items.filter((item) =>
    !browsingHidden(item, selectedType === 'short' ? 'shorts' : 'browse', selectedWatch !== 'all')
    && includesTags(item, selectedTags)
    && (selectedType === 'all' || contentType(item) === selectedType)
    && (selectedChannel === null || item.account.accountId === selectedChannel.accountId)
    && (selectedWatch === 'all' || watchedState(browsingWatchState(item.mediaGuid) ?? historyStates[item.mediaGuid]) === selectedWatch)
  ));

  const totalPages = $derived(Math.max(1, Math.ceil((hasFilters ? matchingItems.length : totalCount) / pageSize)));
  const displayPage = $derived(Math.min(currentPage, totalPages));
  const nextPage = $derived(hasFilters ? displayPage < totalPages : hasMore);
  const tabFromQuery = $derived.by(() => {
    const value = page.url.searchParams.get('tab');
    return value === 'Videos' || value === 'Playlists' || value === 'History' || value === 'Liked'
      ? value
      : null;
  });
  // The URL is the single source of truth for which tab is active — selectTab() only ever
  // navigates, it never mutates a separate local copy. That was the bug: a local `activeTab`
  // $state was set on click, but a reactive effect kept snapping it back to whatever the URL
  // still said, since nothing told the URL about the click (most visibly, clicking back to the
  // default "Videos" tab never cleared the leftover ?tab=History from a previous click).
  const activeTab = $derived(tabFromQuery ?? 'Videos');
  const visibleItems = $derived(hasFilters ? matchingItems.slice((displayPage - 1) * pageSize, displayPage * pageSize) : matchingItems);
  const canGroupByDate = $derived(activeTab !== 'Videos' || sort === 'added_at:desc');
  const dateSections = $derived(groupDates && canGroupByDate
    ? groupByDate(visibleItems, (card) => activeTab === 'History'
      ? historyStates[card.mediaGuid]?.lastPlayedAt : activeTab === 'Liked' ? likedAtByGuid[card.mediaGuid] : card.archivedAt)
    : [['', visibleItems]] as [string, MediaCard[]][]);

  $effect(() => {
    const ids = channelIds;
    if (!ids) {
      channels = [];
      return;
    }
    const controller = new AbortController();
    void Promise.allSettled(ids.split(',').map((id) => getJson<AccountSummary>(`/api/metadata/accounts/${id}`,
      (url, init) => fetch(url, { ...init, signal: controller.signal })))).then((results) => {
      if (!controller.signal.aborted) channels = results.flatMap((result) => result.status === 'fulfilled' ? [result.value] : []);
    });
    return () => controller.abort();
  });

  function clearFilters() {
    selectedTags = [];
    selectedWatch = 'all';
    selectedType = 'all';
    selectedChannel = null;
  }

  $effect(() => {
    const watch = selectedWatch;
    if (watch !== 'all' && page.data.user?.subject) untrack(() => void loadBrowsingHistory());
  });

  $effect(() => {
    void selectedWatch;
    void selectedType;
    void selectedTags;
    void selectedChannel;
    void activeTab;
    currentPage = 1;
    selectedMedia = [];
  });

  onMount(() => {
    void loadOverview();
  });

  $effect(() => {
    const tab = activeTab;
    const filtered = hasFilters;
    const order = sort;
    if (tab === 'Playlists' && !playlistsRequested) {
      playlistsRequested = true;
      void loadUserPlaylistCards();
      void loadPlatformPlaylistCards();
      return;
    }
    if (tab === 'Videos' || tab === 'History' || tab === 'Liked') {
      void untrack(() => loadPage(1, tab, filtered, order));
      return () => pageRequest?.abort();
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

  async function loadPage(target: number, tab = activeTab, filtered = hasFilters, order = sort) {
    pageRequest?.abort();
    const controller = new AbortController();
    pageRequest = controller;
    const request: typeof fetch = (url, init) => fetch(url, { ...init, signal: controller.signal });
    loading = true;
    loadError = null;
    needsLogin = false;

    const found = new Map<string, MediaCard>();
    const history: Record<string, WatchState> = {};
    const likes: Record<string, string> = {};
    const limit = filtered ? 100 : pageSize;
    const [sortBy, sortOrder] = order.split(':');
    let more = false;
    let count = 0;
    try {
      for (let index = target; ; index++) {
        let result: PagedResponse;
        if (tab === 'History') {
          const data = await listWatchHistory(index, limit, request);
          for (const { media, watchState } of data.items) history[media.mediaGuid] = watchState;
          result = { ...data, items: data.items.map(({ media }) => media) };
        } else if (tab === 'Liked') {
          const data = await listLikedMedia(index, limit, request);
          for (const { media, like } of data.items) if (like.likedAt) likes[media.mediaGuid] = like.likedAt;
          result = { ...data, items: data.items.map(({ media }) => media) };
        } else {
          const query = new URLSearchParams({ page: String(index), pageSize: String(limit), sortBy, sortOrder });
          const response = await request(`/api/metadata?${query}`);
          if (requiresLogin(response.status)) {
            if (!controller.signal.aborted) {
              needsLogin = true;
              loadError = 'Your session has expired.';
            }
            return;
          }
          if (!response.ok) throw new Error(`Could not load your library (status ${response.status}).`);
          result = await response.json() as PagedResponse;
        }
        if (controller.signal.aborted) return;
        for (const item of result.items) found.set(item.mediaGuid, item);
        more = result.hasMore;
        count = result.totalCount;
        if (!filtered || !more || !result.items.length) break;
      }
      items = [...found.values()];
      historyStates = history;
      likedAtByGuid = likes;
      currentPage = target;
      totalCount = count;
      hasMore = more;
    } catch (err) {
      if (!controller.signal.aborted) loadError = err instanceof Error ? err.message : 'Could not load your library.';
    } finally {
      if (!controller.signal.aborted) loading = false;
    }
  }

  function goToPage(target: number) {
    if (hasFilters) currentPage = target;
    else void loadPage(target);
  }

  function selectMedia(card: MediaCard, checked: boolean) {
    selectedMedia = checked ? [...selectedMedia, card] : selectedMedia.filter((item) => item.mediaGuid !== card.mediaGuid);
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
    userPlaylistsLoading = true;
    userPlaylistsError = null;
    try {
      const list = await listUserPlaylists();
      // The list endpoint omits items; each detail supplies the first video for the
      // card thumbnail and the ?ulist= entry point.
      const details = await Promise.all(
        list.map((playlist) => getUserPlaylist(playlist.playlistId).catch(() => playlist))
      );
      userPlaylistCards = details.map((playlist) => ({
        playlist,
        firstGuid: playlist.items?.[0]?.mediaGuid ?? null
      }));
    } catch (err) {
      userPlaylistsError = err instanceof Error ? err.message : 'Could not load your playlists.';
    } finally {
      userPlaylistsLoading = false;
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
    if (hasFilters) return `${matchingItems.length} matching titles`;
    if (activeTab === 'History') {
      return `${totalCount} ${totalCount === 1 ? 'history item' : 'history items'}`;
    }
    if (activeTab === 'Liked') {
      return `${totalCount} liked ${totalCount === 1 ? 'title' : 'titles'}`;
    }
    return `${totalCount} ${totalCount === 1 ? 'title' : 'titles'} on the server`;
  }

  function emptyTitle(): string {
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
    return 'Queue something from the Download page and it will show up here once processed.';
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
  <title>Library · FrostStream</title>
</svelte:head>

<SearchStatusBanner />

<section aria-labelledby="library-title">
  <div class="flex flex-wrap items-start justify-between gap-4">
    <div>
      <h1 id="library-title" class="text-2xl font-bold tracking-tight text-base-content">{t('Library')}</h1>
      <p class="mt-1 text-sm text-base-content/50">{t('Your playlists, saved videos, and files on this server.')}</p>
    </div>
  </div>

  <div class="mt-6 grid gap-4 sm:grid-cols-2 xl:grid-cols-4" aria-label="Library overview">
    <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
      <p class="text-[10px] font-bold uppercase tracking-[0.08em] text-base-content/40">{t('Videos')}</p>
      <p class="mt-3 text-3xl font-bold text-base-content">{overview?.inventory.totalMedia ?? totalCount}</p>
      <p class="mt-1 text-xs text-base-content/50">
        {overview ? `across ${overview.inventory.totalChannels} channels` : 'in your library'}
      </p>
    </div>
    <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
      <p class="text-[10px] font-bold uppercase tracking-[0.08em] text-base-content/40">{t('Downloaded')}</p>
      <p class="mt-3 text-3xl font-bold text-base-content">{overview?.inventory.totalDownloads ?? '—'}</p>
      <p class="mt-1 text-xs text-base-content/50">
        {overview ? `${formatBytes(overview.inventory.totalBytes)} on disk` : 'download jobs'}
      </p>
    </div>
    <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
      <p class="text-[10px] font-bold uppercase tracking-[0.08em] text-base-content/40">{t('Playlists')}</p>
      <p class="mt-3 text-3xl font-bold text-base-content">{overview?.inventory.totalPlaylists ?? '—'}</p>
      <p class="mt-1 text-xs text-base-content/50">on this server</p>
    </div>
    <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
      <p class="text-[10px] font-bold uppercase tracking-[0.08em] text-base-content/40">{t('Watched')}</p>
      <p class="mt-3 text-3xl font-bold text-base-content">{overview?.watchProgress.watchedCount ?? '—'}</p>
      <p class="mt-1 text-xs text-base-content/50">
        {overview ? `${Math.round(overview.watchProgress.watchedPercent)}% of the library` : 'watch progress'}
      </p>
    </div>
  </div>

  <nav class="mt-7 flex gap-6 border-b border-base-300/70" aria-label="Library sections">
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
        {t(tab)}
      </button>
    {/each}
  </nav>

  {#if activeTab === 'Videos' || activeTab === 'History' || activeTab === 'Liked'}
    <div class="mt-5 flex flex-wrap items-center justify-between gap-3">
      <p class="text-sm text-base-content/50">
        {gridSummary()}
      </p>
      {#if activeTab === 'Videos'}
        <div class="w-48 max-w-full">
          <Select items={sortOptions} bind:value={sort} aria-label="Sort library" class="text-sm" />
        </div>
      {/if}
    </div>

    <div class="mt-4 space-y-3" aria-label="Library filters">
      <TagFilter bind:selected={selectedTags} />
      {#if channels.length}
        <div class="flex gap-2 overflow-x-auto pb-1" role="group" aria-label="Favorite and followed channels">
          {#each channels as channel (channel.accountId)}
            <button type="button" class={['btn btn-sm shrink-0', selectedChannel?.accountId === channel.accountId && 'btn-primary']}
              aria-pressed={selectedChannel?.accountId === channel.accountId}
              onclick={() => selectedChannel = selectedChannel?.accountId === channel.accountId ? null : channel}>
              <span class="relative grid size-6 place-items-center overflow-hidden rounded-full bg-base-300 text-xs text-base-content">
                {initialsFor(channel.accountName)}
                <img src={`/api/media/watch/accounts/${channel.accountId}/avatar`} alt="" loading="lazy"
                  class="absolute inset-0 size-full object-cover" onerror={hideBrokenImage} />
              </span>
              {channel.accountName}
            </button>
          {/each}
        </div>
      {/if}
      <div class="flex flex-wrap items-center gap-2">
        <label class="text-sm">Watched state
          <select class="select select-sm w-auto" bind:value={selectedWatch}>
            {#each Object.entries(watchedStates) as [value, label]}<option {value}>{label}</option>{/each}
          </select>
        </label>
        <label class="text-sm">Format
          <select class="select select-sm w-auto" bind:value={selectedType}>
            {#each Object.entries(contentTypes) as [value, label]}<option {value}>{label}</option>{/each}
          </select>
        </label>
        {#if canGroupByDate}
          <label class="flex items-center gap-1 text-sm">
            <input class="checkbox checkbox-xs" type="checkbox" bind:checked={groupDates} /> Group by date
          </label>
        {/if}
        {#if page.data.user && !page.data.preferences?.self?.child}
          <button class="btn btn-sm ml-auto" type="button" aria-pressed={batch} onclick={() => {
            batch = !batch;
            if (!batch) selectedMedia = [];
          }}>{batch ? 'Exit selection' : 'Select videos'}</button>
        {/if}
      </div>
      {#if hasFilters}
        <div class="flex flex-wrap gap-2" aria-label="Active filters">
          {#each selectedTags as tag}
            <button class="btn btn-xs" type="button" aria-label={`Remove tag filter ${tag}`}
              onclick={() => selectedTags = selectedTags.filter((value) => value !== tag)}>{tag} ×</button>
          {/each}
          {#if selectedWatch !== 'all'}
            <button class="btn btn-xs" type="button" onclick={() => selectedWatch = 'all'}>{watchedStates[selectedWatch]} ×</button>
          {/if}
          {#if selectedType !== 'all'}
            <button class="btn btn-xs" type="button" onclick={() => selectedType = 'all'}>{contentTypes[selectedType]} ×</button>
          {/if}
          {#if selectedChannel}
            <button class="btn btn-xs" type="button" onclick={() => selectedChannel = null}>{selectedChannel.accountName} ×</button>
          {/if}
          <button class="btn btn-xs btn-ghost" type="button" onclick={clearFilters}>Clear all</button>
        </div>
      {/if}
    </div>
    {#if batch}
      <BatchMediaToolbar selected={selectedMedia} onclear={() => selectedMedia = []}
        oncomplete={(ids) => selectedMedia = selectedMedia.filter((item) => !ids.includes(item.mediaGuid))} />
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
    {:else if selectedWatch !== 'all' && discoveryHistory.error}
      <p class="mt-4 text-sm text-error" role="alert">{discoveryHistory.error}</p>
      <button class="btn btn-sm mt-2" type="button" onclick={loadBrowsingHistory}>Retry</button>
    {:else if loading || selectedWatch !== 'all' && discoveryHistory.loading}
      <div class="mt-16 flex justify-center">
        <span class="loading loading-spinner loading-md"></span>
      </div>
    {:else if hasFilters && !visibleItems.length}
      <div class="mt-8 rounded-box border border-base-300 p-8 text-center">
        <p>No titles match these filters.</p>
        <button class="btn btn-sm mt-3" type="button" onclick={clearFilters}>Clear all filters</button>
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
        {:else}
          <button class="btn btn-sm mt-5" type="button" onclick={() => selectTab('Videos')}>Browse videos</button>
        {/if}
      </div>
    {:else}
      {#if !visibleItems.length}
        <p class="mt-5 text-sm text-base-content/65">No visible videos on this page.</p>
      {/if}
      {#each dateSections as [label, cards] (label)}
        <section class="mt-5" aria-label={label || 'Media'}>
          {#if label}<h2 class="mb-3 text-base font-semibold">{label}</h2>{/if}
          <div class={gridClasses[viewing.appearance.density]}>
            {#each cards as card (card.mediaGuid)}
              <MediaCardFrame mediaGuid={card.mediaGuid} title={card.title} creator={card.account.accountName} accountId={card.account.accountId} description={card.description}
                audioOnly={card.audioOnly} videoWidth={card.videoWidth} videoHeight={card.videoHeight} wasLive={card.wasLive} duration={card.durationSeconds} thumbnail={thumbnailUrl(card)} href={cardHref(card)} platform={card.account.platform} initialWatchState={historyStates[card.mediaGuid]}
                explicitShorts={selectedType === 'short'} showWatchState={selectedWatch !== 'all'}
                selected={selectedMedia.some((item) => item.mediaGuid === card.mediaGuid)}
                onselect={batch ? (checked) => selectMedia(card, checked) : undefined}>
              {#snippet children(displayTitle)}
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
                      {displayTitle}
                    </h3>
                    <p class="mt-1 truncate text-xs text-base-content/50">
                      <a href={`/channel/${card.account.accountId}`} class="hover:text-base-content/80">
                        {card.account.accountName}
                      </a>
                    </p>
                    <p class="mt-0.5 truncate text-xs text-base-content/40">
                      {cardMetaLine(card)}
                    </p>
                  </div>
                </div>
              {/snippet}
              </MediaCardFrame>
            {/each}
          </div>
        </section>
      {/each}

      <div class="mt-8 flex items-center justify-between border-t border-base-300/70 pt-5">
        <p class="text-xs text-base-content/40">
          Page {displayPage} of {totalPages}
        </p>
        <div class="flex gap-2">
          <button class="btn btn-sm btn-neutral text-xs" disabled={displayPage <= 1 || loading} onclick={() => goToPage(displayPage - 1)}>
            <ChevronLeft class="mr-1 h-3.5 w-3.5" />
            {t('Previous')}
          </button>
          <button class="btn btn-sm btn-neutral text-xs" disabled={!nextPage || loading} onclick={() => goToPage(displayPage + 1)}>
            {t('Next')}
            <ChevronRight class="ml-1 h-3.5 w-3.5" />
          </button>
        </div>
      </div>
    {/if}
  {:else if activeTab === 'Playlists'}
    <section class="mt-6" aria-labelledby="your-playlists-title">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <h2 id="your-playlists-title" class="text-lg font-bold text-base-content">{t('Your playlists')}</h2>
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
          <p class="mt-4 text-sm font-semibold text-base-content/80">{t('No playlists yet')}</p>
          <p class="mt-1 text-sm text-base-content/50">
            Create one from your profile, or save a video to a playlist from the watch page.
          </p>
        </div>
      {:else}
        <div class={["mt-4", gridClasses[viewing.appearance.density]]}>
          {#each userPlaylistCards as card (card.playlist.playlistId)}
            {@const isSmart = Boolean(playlistPreferences(card.playlist.playlistId)?.smart)}
            <article class="group min-w-0">
              <a
                href={card.firstGuid && !isSmart
                  ? `/watch/${card.firstGuid}?ulist=${encodeURIComponent(card.playlist.playlistId)}`
                  : `/profile/playlists/${encodeURIComponent(card.playlist.playlistId)}`}
                class={`relative block aspect-video w-full overflow-hidden rounded-box bg-gradient-to-br ${accentFor(card.playlist.playlistId)} text-left shadow-lg shadow-black/20 transition duration-300 group-hover:-translate-y-1 group-hover:shadow-xl group-hover:shadow-black/30`}
                aria-label={card.firstGuid && !isSmart ? `Play playlist ${card.playlist.name}` : `Edit playlist ${card.playlist.name}`}
              >
                <ListMusic
                  class="absolute left-1/2 top-1/2 h-10 w-10 -translate-x-1/2 -translate-y-1/2 text-base-content/30"
                />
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
                    <ListMusic class="h-3.5 w-3.5" />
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
                    <PlaylistBadge id={card.playlist.playlistId} />
                    {card.playlist.name}
                  </h3>
                  <p class="mt-1 truncate text-xs text-base-content/40">{isSmart ? 'Smart playlist' : userPlaylistMeta(card)}</p>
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
      <h2 id="downloaded-playlists-title" class="text-lg font-bold text-base-content">{t('Downloaded playlists')}</h2>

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
          <p class="mt-4 text-sm font-semibold text-base-content/80">{t('No downloaded playlists')}</p>
          <p class="mt-1 text-sm text-base-content/50">
            Download a provider playlist to see it here.
          </p>
          <a href="/download" class="btn btn-sm mt-4">Go to Download</a>
        </div>
      {:else}
        <div class={["mt-4", gridClasses[viewing.appearance.density]]}>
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
  {:else}
    <div class="mt-10 rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-10 text-center">
      <p class="text-sm font-semibold text-base-content/80">{activeTab} is not wired up yet</p>
      <p class="mt-1 text-sm text-base-content/50">This section will arrive with a later iteration.</p>
    </div>
  {/if}
</section>
