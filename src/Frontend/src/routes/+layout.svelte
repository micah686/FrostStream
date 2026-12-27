<script lang="ts">
  import { groups, moveEntry, normalizeSidebar, originalGroup, readSidebar, sidebarKey, type Group } from '#lib/sidebar.js';
  import { onWatchStateChange } from '#lib/api/watchState.js';
  import Inbox from "#lib/components/Inbox.svelte";
  import '../app.css';
  import ChildHome from '#lib/components/ChildHome.svelte';
  import { translate, social } from '#lib/household.js';
  import { browsingHidden, discovery, loadBrowsingHistory, setDiscoveryAccount } from '#lib/discovery.svelte.js';
  import { listAccounts, type AccountSummary } from '#lib/api/accounts.js';
  import { favoriteChannels, loadPersonalLibrary } from '#lib/personalLibrary.svelte.js';
  import { togglePrivateViewing, viewing } from '#lib/viewing.svelte.js';
  import { onMount, untrack } from 'svelte';
  import { goto } from '$app/navigation';
  import { page } from '$app/state';
  import { Drawer } from '#lib/components/ui/index.js';
  import { switchProfile } from '#lib/authentication.js';
  import { getJson, installApiFetch } from '#lib/api/http.js';
  import { initTheme } from '#lib/stores/theme.js';
  import { searchMedia, type SearchHit } from '#lib/api/search.js';
  import { accentFor, formatDuration, initialsFor } from '#lib/media.js';
  import {
    Bookmark, Check, ChevronDown, ChevronUp, GripVertical, SlidersHorizontal, Eye,
    ChartColumn,
    Clock,
    ListMusic,
    EyeOff,
    ClipboardList,
    Cog,
    Download,
    Heart,
    History,
    House,
    LayoutList,
    LogIn,
    Menu,
    Search,
    Server,
    Users,
    X
  } from '@lucide/svelte';

  type IconComponent = typeof House;

  interface NavItem {
    label: string;
    icon: IconComponent;
  }

  let { children, data } = $props();

  const t = (key:string) => translate(data.preferences?.language,key);
  $effect(() => { document.documentElement.lang = data.preferences?.language ?? 'en'; });

  // Report actual player activity, including the regular watch page and rooms.
  onMount(() => {
    const code = crypto.getRandomValues(new Uint32Array(4)).join('-');
    let active = '';
    function report() {
      if (data.preferences?.self?.child) return;
      const media = page.params.mediaGuid ?? (page.url.pathname === '/together' ? page.url.searchParams.get('media') : null);
      const playing = media && !viewing.privateMode && [...document.querySelectorAll('video,audio')].some(el =>
        el instanceof HTMLMediaElement && !el.paused && !el.ended && el.readyState >= 2);
      if (active && (!playing || active !== media)) void social('pulse',{code,media:active,playing:false}).catch(()=>{});
      active = playing ? media! : '';
      if (active) void social('pulse',{code,media:active,playing:true}).catch(()=>{});
    }
    const timer = setInterval(report, 6000);
    document.addEventListener('playing',report,true);
    document.addEventListener('pause',report,true);
    return () => {
      clearInterval(timer);
      document.removeEventListener('playing',report,true);
      document.removeEventListener('pause',report,true);
    };
  });

  const destinations = new Map<string, NavItem>([
    ['/', { label: 'Home', icon: House }],
    ['/library', { label: 'Library', icon: LayoutList }],
    ['/library/creators', { label: 'Channels', icon: Users }],
    ['/library?tab=Playlists', { label: 'Playlists', icon: ClipboardList }],
    ['/library/organize', { label: 'Personal library', icon: LayoutList }],
    ['/library/inbox', { label: 'Inbox', icon: LayoutList }],
    ['/library/shorts', { label: 'Shorts', icon: LayoutList }],
    ['/library/recommended', { label: 'Recommended', icon: LayoutList }],
    ['/watch-later', { label: 'Watch Later', icon: Clock }],
    ['/bookmarks', { label: 'Bookmarks', icon: Bookmark }],
    ['/queue', { label: 'Queue', icon: ListMusic }],
    ['/library?tab=History', { label: 'History', icon: History }],
    ['/insights', { label: 'Viewing insights', icon: ChartColumn }],
    ['/library?tab=Liked', { label: 'Liked', icon: Heart }],
    ['/download', { label: 'Download', icon: Download }],
    ['/jobs', { label: 'Jobs', icon: Server }],
    ['/creators', { label: 'Creators', icon: Users }],
    ['/household', { label: 'Sharing & household', icon: Users }],
    ['/settings', { label: 'Settings', icon: Cog }],
  ]);

  let sidebar = $state(normalizeSidebar());
  let editing = $state(false);
  let dragging = $state('');
  let over = $state('');
  let favorites = $state<(AccountSummary & { unreadCount: number })[]>([]);
  const favoriteIds = $derived(favoriteChannels().join(','));
  let revision = $state(0);

  $effect(() => {
    favorites = [];
    sidebar = readSidebar(data.user?.subject ?? '');
    editing = false;
  });

  function persist() {
    try { localStorage.setItem(sidebarKey(data.user?.subject ?? ''), JSON.stringify(sidebar)); }
    catch { /* Keep the current session usable without storage. */ }
  }

  function toggle(group: string) {
    sidebar.collapsed = sidebar.collapsed.includes(group)
      ? sidebar.collapsed.filter(name => name !== group) : [...sidebar.collapsed, group];
    persist();
  }

  function move(url: string, group: Group, index: number) {
    moveEntry(sidebar, url, group, index);
    dragging = over = '';
    persist();
  }

  onMount(() => {
    const unsubscribe = onWatchStateChange(state => {
      if (state.completed || !state.positionSeconds) revision++;
    });
    const refresh = () => { revision++; };
    window.addEventListener('focus', refresh);
    return () => { unsubscribe(); window.removeEventListener('focus', refresh); };
  });

  $effect(() => {
    const ids = favoriteIds;
    const subject = data.user?.subject;
    revision;
    let active = true;
    if (!subject || !ids || data.preferences?.self?.child) {
      favorites = [];
      return;
    }
    const requests = ids.split(',').map(id =>
      getJson<AccountSummary & { unreadCount: number }>(`/api/metadata/accounts/${id}`));
    void Promise.allSettled(requests).then(results => {
      if (active) favorites = results.flatMap(result =>
        result.status === 'fulfilled' && result.value?.accountName ? [result.value] : []);
    });
    return () => { active = false; };
  });

  let drawerOpen = $state(false);

  onMount(() => {
    installApiFetch();
    initTheme();
  });

  $effect(() => {
    const subject = data.user?.subject ?? '';
    setDiscoveryAccount(subject);
    if (subject && !data.preferences?.self?.child) void loadPersonalLibrary(subject);
  });

  $effect(() => {
    const subject = data.user?.subject;
    if (subject && (discovery.hideWatched || discovery.inProgress === 'continue')) {
      untrack(() => void loadBrowsingHistory());
    }
  });

  const closeDrawer = () => {
    drawerOpen = false;
  };

  const isActive = (href: string) => {
    if (href === '/settings') {
      return /^\/(settings|profile|admin)(\/|$)/.test(page.url.pathname);
    }

    const target = new URL(href, page.url.href);
    if (page.url.pathname === target.pathname && page.url.search === target.search) {
      return true;
    }

    return target.search === '' &&
      target.pathname !== '/' &&
      target.pathname !== '/library' &&
      page.url.pathname.startsWith(`${target.pathname}/`);
  };

  // Global search
  const SUGGESTION_DEBOUNCE_MS = 250;
  const SUGGESTION_COUNT = 6;

  let searchQuery = $state('');
  let suggestions = $state<SearchHit[]>([]);
  let channelSuggestions = $state<AccountSummary[]>([]);
  const visibleSuggestions = $derived(suggestions.filter((hit) => !browsingHidden(hit.media)));
  let suggestionsOpen = $state(false);
  let suggestionsLoading = $state(false);
  let suggestionTimer: ReturnType<typeof setTimeout> | null = null;
  let suggestionRequestId = 0;

  $effect(() => {
    // Keep the box in sync with the query while on the results page.
    if (page.url.pathname === '/search') {
      searchQuery = page.url.searchParams.get('q') ?? '';
    }
  });

  function submitSearch(event: SubmitEvent) {
    event.preventDefault();
    const q = searchQuery.trim();
    if (!q) {
      return;
    }
    closeSuggestions();
    void goto(`/search?q=${encodeURIComponent(q)}`);
  }

  function onSearchInput() {
    if (suggestionTimer !== null) {
      clearTimeout(suggestionTimer);
    }
    const q = searchQuery.trim();
    if (q.length < 2) {
      closeSuggestions();
      return;
    }
    suggestionTimer = setTimeout(() => void loadSuggestions(q), SUGGESTION_DEBOUNCE_MS);
  }

  async function loadSuggestions(q: string) {
    const id = ++suggestionRequestId;
    suggestionsLoading = true;
    suggestionsOpen = true;
    const [videos, channels] = await Promise.allSettled([
      searchMedia(q, { pageSize: SUGGESTION_COUNT }),
      listAccounts({ query: q, pageSize: 4 })
    ]);
    if (id === suggestionRequestId) {
      suggestions = videos.status === 'fulfilled' ? videos.value.items : [];
      channelSuggestions = channels.status === 'fulfilled' ? channels.value.items : [];
      suggestionsLoading = false;
    }
  }

  function closeSuggestions() {
    if (suggestionTimer !== null) {
      clearTimeout(suggestionTimer);
      suggestionTimer = null;
    }
    suggestionRequestId += 1;
    suggestionsOpen = false;
    suggestionsLoading = false;
    suggestions = [];
    channelSuggestions = [];
  }

  function onSearchKeydown(event: KeyboardEvent) {
    if (event.key === 'Escape') {
      closeSuggestions();
      (event.currentTarget as HTMLInputElement).blur();
    }
  }

  function onSearchFocusOut(event: FocusEvent) {
    const container = event.currentTarget as HTMLElement;
    if (!(event.relatedTarget instanceof Node) || !container.contains(event.relatedTarget)) {
      closeSuggestions();
    }
  }

  function onGlobalKeydown(event: KeyboardEvent) {
    if (event.key !== '/' || event.ctrlKey || event.metaKey || event.altKey) {
      return;
    }
    const target = event.target;
    if (
      target instanceof HTMLInputElement ||
      target instanceof HTMLTextAreaElement ||
      (target instanceof HTMLElement && target.isContentEditable)
    ) {
      return;
    }
    event.preventDefault();
    document.getElementById('global-search')?.focus();
  }

  function suggestionThumbnail(hit: SearchHit): string | null {
    return hit.media.thumbnailStoragePath ? `/api/media/watch/${hit.media.mediaGuid}/thumbnail` : null;
  }

  function hideBrokenImage(event: Event) {
    if (event.currentTarget instanceof HTMLImageElement) {
      event.currentTarget.hidden = true;
    }
  }
</script>

<svelte:window onkeydown={onGlobalKeydown} />

{#snippet heading(name: string)}
  <button class="flex w-full items-center gap-2 rounded-field px-3 py-2 text-xs font-semibold text-base-content/65 hover:bg-base-200"
    aria-expanded={!sidebar.collapsed.includes(name)} onclick={() => toggle(name)}>
    {t(name)}
    {#if name === 'More' && sidebar.order.More.some(isActive)}
      <span class="size-1.5 rounded-full bg-primary"></span>
    {/if}
    <ChevronDown class={['ml-auto size-4 transition-transform', sidebar.collapsed.includes(name) && '-rotate-90']} />
  </button>
{/snippet}

{#snippet sidebarContent()}
  <nav class="space-y-2 p-2">
    <div class="flex items-center justify-between px-1">
      <button class="btn btn-ghost btn-xs gap-2" aria-pressed={editing} onclick={() => editing = !editing}>
        {#if editing}<Check class="size-4" />Done{:else}<SlidersHorizontal class="size-4" />Customize{/if}
      </button>
      {#if editing}
        <button class="btn btn-xs btn-ghost" onclick={() => { sidebar = normalizeSidebar(); persist(); }}>Reset</button>
      {/if}
    </div>
    {#if editing}<p class="px-2 text-xs text-base-content/65">Drag to reorder or use the arrows. Move links to More to tuck them away.</p>{/if}
    {#each groups as group}
      {@const entries = sidebar.order[group]}
      {#if entries.length || editing}
        <section class:border-t={group !== 'Home'} class="border-base-300/70 pt-1">
          {#if editing}
            <button class={['w-full rounded-field p-2 text-left text-xs font-semibold', over === group && 'bg-primary/20']}
              title={`Drop links here to move to ${group}`}
              ondragover={event => { event.preventDefault(); over = group; }}
              ondrop={event => { event.preventDefault(); move(dragging, group, entries.length); }}>
              {t(group)}
            </button>
          {:else if group !== 'Home'}
            {@render heading(group)}
          {/if}
          {#if editing || !sidebar.collapsed.includes(group)}
            <ul>
              {#each entries as href, i (href)}
                {@const item = destinations.get(href)!}
                {@const Icon = item.icon}
                {@const label = t(item.label)}
                <li>
                  {#if editing}
                    <div class={['flex items-center rounded-field py-1 text-xs', over === href && 'bg-primary/20']}>
                      <button draggable="true" class="flex min-h-9 min-w-0 flex-1 cursor-grab items-center gap-1 text-left"
                        aria-label={`Drag ${label}`} ondragstart={event => { dragging = href; event.dataTransfer?.setData('text/plain', href); }}
                        ondragend={() => { dragging = over = ''; }}
                        ondragover={event => { event.preventDefault(); over = href; }}
                        ondrop={event => { event.preventDefault(); move(dragging, group, i); }}>
                        <GripVertical class="size-4 shrink-0 opacity-60"/>{label}
                      </button>
                      <button class="btn btn-ghost btn-xs btn-square" disabled={!i} aria-label={`Move ${label} up`} onclick={() => move(href,group,i-1)}><ChevronUp class="size-4"/></button>
                      <button class="btn btn-ghost btn-xs btn-square" disabled={i === entries.length-1} aria-label={`Move ${label} down`} onclick={() => move(href,group,i+1)}><ChevronDown class="size-4"/></button>
                      {#if group === 'More'}
                        <button class="btn btn-ghost btn-xs btn-square" aria-label={`Restore ${label}`} title="Restore" onclick={() => move(href,originalGroup(href),Infinity)}><Eye class="size-4"/></button>
                      {:else}
                        <button class="btn btn-ghost btn-xs btn-square" aria-label={`Move ${label} to More`} title="Move to More" onclick={() => move(href,'More',Infinity)}><EyeOff class="size-4"/></button>
                      {/if}
                    </div>
                  {:else}
                    {@const active = isActive(href)}
                    <a {href} onclick={closeDrawer} aria-current={active ? 'page' : undefined}
                      class={['flex min-h-10 items-center gap-3 rounded-field px-3 text-sm font-medium',
                        active ? 'bg-primary text-primary-content' : 'text-base-content/75 hover:bg-base-200']}>
                      <Icon class="size-5 shrink-0"/>{label}
                    </a>
                  {/if}
                </li>
              {/each}
            </ul>
          {/if}
        </section>
      {/if}
      {#if group === 'Home' && favorites.length && !editing}
        <section class="border-t border-base-300/70 pt-1">
          {@render heading('Favorites')}
          {#if !sidebar.collapsed.includes('Favorites')}
            {#each favorites as account (account.accountId)}
              {@const href = '/channel/'+account.accountId}
              <a {href} onclick={closeDrawer} aria-current={page.url.pathname === href ? 'page' : undefined}
                class="flex items-center gap-2 rounded-field px-3 py-2 text-sm hover:bg-base-200 aria-[current=page]:bg-primary/15">
                <span class="relative grid size-6 shrink-0 place-items-center overflow-hidden rounded-full bg-base-300 text-xs">
                  {initialsFor(account.accountName)}
                  {#if account.avatarStoragePath}
                    <img alt="" class="absolute inset-0 size-full object-cover" src={`/api/media/watch/accounts/${account.accountId}/avatar`} onerror={hideBrokenImage}/>
                  {/if}
                </span>
                <span class="truncate">{account.accountName}</span>
                <span class="badge badge-sm ml-auto" title="Unwatched videos">{account.unreadCount}</span>
              </a>
            {/each}
          {/if}
        </section>
      {/if}
    {/each}
  </nav>
{/snippet}

{#if data.signingIn}
  {@render children()}
{:else if data.preferences?.self?.child}
  <ChildHome initial={data.preferences} />
{:else}
<header
  class="fixed inset-x-0 top-0 z-40 flex h-14 items-center border-b border-base-300/70 bg-base-100/95 px-3 backdrop-blur-xl sm:px-5"
>
  <button
    class="btn btn-square btn-sm btn-ghost mr-2 lg:hidden"
    aria-label="Open navigation"
    onclick={() => (drawerOpen = true)}
  >
    <Menu class="h-5 w-5 shrink-0" />
  </button>

  <a href="/" class="flex shrink-0 items-center rounded-field focus-visible:outline-offset-4">
    <img
      src="/froststream-banner.svg"
      alt="FrostStream"
      class="h-8 w-auto max-w-[11.5rem] sm:max-w-[13.5rem]"
      decoding="async"
    />
  </a>

  <div class="relative ml-3 w-full max-w-[39rem] sm:ml-4" onfocusout={onSearchFocusOut}>
    <form role="search" onsubmit={submitSearch}>
      <Search
        class="pointer-events-none absolute left-4 top-1/2 z-10 h-4 w-4 -translate-y-1/2 text-base-content/50"
      />
      <input class="input w-full pl-11 pr-11 text-sm sm:pr-20" id="global-search" type="search" autocomplete="off" aria-label="Search your library" placeholder={t('Search your library, channels, comments...')} bind:value={searchQuery} oninput={onSearchInput} onkeydown={onSearchKeydown} />
      <kbd
        class="pointer-events-none absolute right-11 top-1/2 hidden -translate-y-1/2 rounded-field border-[length:var(--border)] border-base-content/20 bg-base-300/80 px-2 py-0.5 text-[10px] text-base-content/50 sm:block"
      >
        /
      </kbd>
      <a
        href="/search/advanced"
        aria-label="Advanced search"
        title="Advanced search"
        onclick={closeSuggestions}
        class="absolute right-2 top-1/2 grid h-7 w-7 -translate-y-1/2 place-items-center rounded-field text-base-content/50 transition hover:bg-base-300/80 hover:text-base-content/80"
      >
        <Cog class="h-4 w-4" />
      </a>
    </form>

    {#if suggestionsOpen}
      <div
        class="absolute inset-x-0 top-full z-50 mt-2 overflow-hidden rounded-box border-[length:var(--border)] border-base-300 bg-base-200 shadow-2xl shadow-black/40"
        role="listbox"
        aria-label="Search suggestions"
      >
        {#if suggestionsLoading && visibleSuggestions.length === 0 && channelSuggestions.length === 0}
          <div class="flex justify-center p-5">
            <span class="loading loading-spinner loading-sm"></span>
          </div>
        {:else if visibleSuggestions.length === 0 && channelSuggestions.length === 0}
          <p class="p-4 text-sm text-base-content/50">No matches yet — press Enter for a full search.</p>
        {:else}
          <ul>
            {#each channelSuggestions as channel (channel.accountId)}
              <li>
                <a href={`/channel/${channel.accountId}`} onclick={closeSuggestions}
                  class="flex items-center gap-3 px-3 py-2 hover:bg-base-300/70">
                  <Users class="size-4 shrink-0" />
                  <span class="min-w-0">
                    <span class="block truncate text-sm font-semibold">{channel.accountName}</span>
                    <span class="block truncate text-xs text-base-content/60">Channel · {channel.accountHandle}</span>
                  </span>
                </a>
              </li>
            {/each}
            {#each visibleSuggestions as hit (hit.media.mediaGuid)}
              <li>
                <a
                  href={`/watch/${hit.media.mediaGuid}`}
                  class="flex items-center gap-3 px-3 py-2 transition hover:bg-base-300/70"
                  onclick={closeSuggestions}
                >
                  <span
                    class={`relative grid h-9 w-16 shrink-0 place-items-center overflow-hidden rounded-field bg-gradient-to-br ${accentFor(hit.media.mediaGuid)}`}
                  >
                    <span class="text-[10px] font-black text-base-content/30">
                      {initialsFor(hit.media.account.accountName)}
                    </span>
                    {#if suggestionThumbnail(hit)}
                      <img
                        src={suggestionThumbnail(hit)}
                        alt=""
                        loading="lazy"
                        decoding="async"
                        class="absolute inset-0 h-full w-full object-cover"
                        onerror={hideBrokenImage}
                      />
                    {/if}
                  </span>
                  <span class="min-w-0">
                    <span class="block truncate text-sm font-medium text-base-content/90">{hit.media.title}</span>
                    <span class="mt-0.5 block truncate text-xs text-base-content/50">
                      {[hit.media.account.accountName, formatDuration(hit.media.durationSeconds)]
                        .filter(Boolean)
                        .join(' · ')}
                    </span>
                  </span>
                </a>
              </li>
            {/each}
          </ul>
          <button
            type="button"
            class="flex w-full items-center gap-2 border-t border-base-300/70 px-4 py-2.5 text-left text-xs font-semibold text-primary transition hover:bg-base-300/70"
            onclick={() => {
              closeSuggestions();
              void goto(`/search?q=${encodeURIComponent(searchQuery.trim())}`);
            }}
          >
            <Search class="h-3.5 w-3.5" />
            See all results for "{searchQuery.trim()}"
          </button>
        {/if}
      </div>
    {/if}
  </div>

  <div class="ml-auto flex shrink-0 items-center gap-1.5 pl-3 sm:gap-2">
    <a class="btn btn-sm btn-primary hidden text-xs sm:flex" href="/download">
      <Download class="mr-1.5 h-4 w-4" />
      {t('Download')}
    </a>
    <button type="button" class={['btn btn-sm', viewing.privateMode ? 'btn-primary' : 'btn-ghost']}
      aria-pressed={viewing.privateMode} aria-label="Private viewing"
      title="Private viewing in this tab" onclick={togglePrivateViewing}>
      <EyeOff class="h-4 w-4" />
      {#if viewing.privateMode}<span class="hidden sm:inline">{t('Private viewing')}</span>{/if}
    </button>
    {#if data.user}
      {#if data.canSwitch && !page.url.pathname.startsWith('/settings') && !page.url.pathname.startsWith('/admin/')}
        <button class="btn btn-square btn-sm btn-ghost" title="Switch profile" aria-label="Switch profile"
          onclick={() => switchProfile(data.loginMode)}><Users class="size-4" /></button>
      {/if}
      {#key data.user.subject}<Inbox />{/key}
      <a
        href="/settings"
        aria-label={`Open settings for ${data.user.name}`}
        title={data.user.name}
        class="btn btn-square btn-sm btn-primary text-xs font-bold"
      >
        {data.user.initials}
      </a>
    {:else if !data.lite}
      <a class="btn btn-sm btn-primary text-xs" href="/auth/login">
        <LogIn class="mr-1.5 h-4 w-4" />
        Login
      </a>
    {/if}
  </div>
</header>

<aside
  class="fixed bottom-0 left-0 top-14 z-30 hidden w-[232px] overflow-y-auto border-r border-base-300/70 bg-base-100 lg:block"
  aria-label="Primary navigation"
>
  {@render sidebarContent()}
</aside>

<Drawer bind:open={drawerOpen} placement="left" class="w-[min(19rem,88vw)] bg-base-100" label="Mobile navigation">
  <div class="flex h-14 shrink-0 items-center justify-between border-b border-base-300/70 px-4">
    <span class="font-bold text-base-content">Navigation</span>
    <button
      class="btn btn-square btn-sm btn-ghost"
      aria-label="Close navigation"
      onclick={closeDrawer}
    >
      <X class="h-5 w-5 shrink-0" />
    </button>
  </div>
  <div class="flex-1 overflow-y-auto">
    {@render sidebarContent()}
  </div>
</Drawer>

<main class="min-h-screen pt-14 lg:pl-[232px]">
  <div class="mx-auto max-w-[1560px] px-4 pb-12 pt-5 sm:px-6 sm:pt-7 xl:px-10">
    {@render children()}
  </div>
</main>
{/if}
