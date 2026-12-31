<script lang="ts">
  import { untrack } from 'svelte';
  import MediaCardFrame from '#lib/components/MediaCardFrame.svelte';
  import TagFilter from './TagFilter.svelte';
  import {
    browsingHidden, discovery, includesTags, isShort, loadRecommendations, saveDiscovery, type Recommendation
  } from '#lib/discovery.svelte.js';
  import { followedChannels, personalLibrary, scanLibrary, type MediaIdentity } from '#lib/personalLibrary.svelte.js';
  import { rememberShorts, shortsWatchUrl } from '#lib/shortsSession.js';
  import { groupByDate } from '#lib/libraryFilters.js';
  import { gridClasses, viewing } from '#lib/viewing.svelte.js';

  let { mode }: { mode: 'inbox' | 'shorts' | 'recommended' } = $props();
  let items = $state<MediaIdentity[]>([]);
  let recommendations = $state<Recommendation[]>([]);
  let tags = $state<string[]>([]);
  let loading = $state(true);
  let error = $state('');
  let visibleCount = $state(24);
  let refresh = $state(0);
  const title = $derived(mode === 'inbox' ? 'Inbox' : mode === 'shorts' ? 'Shorts' : 'Recommended');
  const ageOptions = [1, 7, 30];
  const age = $derived(ageOptions.includes(discovery.inboxDays) ? String(discovery.inboxDays) : 'custom');
  let customAge = $state(false);
  let days = $state<number | undefined>(undefined);
  const followed = $derived(followedChannels());
  const matching = $derived(items.filter((item) => !browsingHidden(item, mode === 'shorts' ? 'shorts' : 'browse')
    && includesTags(item, tags)));
  const visible = $derived(matching.slice(0, visibleCount));
  const sections = $derived(mode === 'inbox' ? groupByDate(visible, (item) => item.archivedAt)
    : [['', visible]] as [string, MediaIdentity[]][]);
  const allVisible = $derived(matching.length);

  $effect(() => {
    if (mode === 'shorts' && !loading) rememberShorts(matching.map(item => item.mediaGuid));
  });

  $effect(() => {
    const view = mode;
    const ready = personalLibrary.ready;
    void refresh;
    if (!ready) return;

    const channels = view === 'inbox' ? new Set(followed) : null;
    const cutoff = view === 'inbox' ? Date.now() - discovery.inboxDays * 86_400_000 : 0;
    const factors = view === 'recommended' ? {
      history: discovery.history, likes: discovery.likes, tags: discovery.tags, following: discovery.following
    } : null;
    if (factors) void personalLibrary.revision;
    const controller = new AbortController();
    loading = true;
    error = '';
    visibleCount = 24;

    async function load() {
      if (factors) {
        const result = await loadRecommendations(factors, controller.signal);
        if (!controller.signal.aborted) {
          recommendations = result;
          items = result.map(({ media }) => media);
        }
      } else {
        const result = channels?.size === 0 ? [] : await scanLibrary(
          (item) => channels ? channels.has(item.account.accountId ?? -1)
            && Date.parse(item.archivedAt ?? '') >= cutoff : isShort(item),
          controller.signal,
          channels ? (item) => Boolean(item.archivedAt && Date.parse(item.archivedAt) < cutoff) : undefined
        );
        if (!controller.signal.aborted) items = result;
      }
    }
    void untrack(load).catch(() => {
      if (!controller.signal.aborted) error = `Could not load ${title.toLowerCase()}.`;
    }).finally(() => {
      if (!controller.signal.aborted) loading = false;
    });
    return () => controller.abort();
  });

  function selectAge(value: string) {
    customAge = value === 'custom';
    if (customAge) days = discovery.inboxDays;
    else {
      discovery.inboxDays = Number(value);
      saveDiscovery();
    }
  }

  function applyAge(event: SubmitEvent) {
    event.preventDefault();
    if (days === undefined || !Number.isInteger(days) || days < 1 || days > 3650) return;
    discovery.inboxDays = days;
    saveDiscovery();
    customAge = !ageOptions.includes(days);
  }
</script>

<section class="space-y-5">
  <header class="flex flex-wrap items-center justify-between gap-3">
    <h1 class="text-2xl font-bold">{title}</h1>
    {#if mode === 'inbox'}
      <label class="text-sm">Archive window
        <select class="select select-sm" value={customAge ? 'custom' : age} onchange={(event) => selectAge(event.currentTarget.value)}>
          <option value="1">Last day</option>
          <option value="7">Last week</option>
          <option value="30">Last month</option>
          <option value="custom">Custom</option>
        </select>
      </label>
    {:else if mode === 'shorts'}
      <a class="btn btn-sm" href="/settings#discovery">Shorts preferences</a>
    {/if}
  </header>

  {#if mode === 'inbox' && (customAge || age === 'custom')}
    <form class="flex flex-wrap items-end gap-2" onsubmit={applyAge}>
      <label class="block text-sm">Number of days
        <input type="number" min="1" max="3650" required class="input input-sm block"
          value={days ?? discovery.inboxDays} oninput={(event) => days = event.currentTarget.valueAsNumber} />
      </label>
      <button class="btn btn-sm">Apply</button>
    </form>
  {/if}

  {#if mode === 'recommended'}
    <fieldset class="flex flex-wrap gap-3 text-sm" onchange={saveDiscovery}>
      <legend class="mb-2 font-semibold">Use for recommendations</legend>
      <label class="flex items-center gap-2"><input type="checkbox" class="checkbox checkbox-sm" bind:checked={discovery.history} /> Watch history</label>
      <label class="flex items-center gap-2"><input type="checkbox" class="checkbox checkbox-sm" bind:checked={discovery.likes} /> Likes</label>
      <label class="flex items-center gap-2"><input type="checkbox" class="checkbox checkbox-sm" bind:checked={discovery.tags} /> Personal tags</label>
      <label class="flex items-center gap-2"><input type="checkbox" class="checkbox checkbox-sm" bind:checked={discovery.following} /> Followed channels</label>
    </fieldset>
    <button type="button" class="btn btn-sm" disabled={loading} onclick={() => refresh++}>Refresh recommendations</button>
  {:else}
    <TagFilter bind:selected={tags} />
  {/if}

  {#if personalLibrary.error || error}
    <p role="alert" class="text-sm text-error">{personalLibrary.error || error}</p>
  {:else if loading}
    <p role="status" class="text-sm">Loading {title.toLowerCase()}…</p>
  {:else if !visible.length}
    {#if mode === 'inbox' && !followed.length}
      <p class="text-sm text-base-content/65">Follow channels to see their newly archived videos here.</p>
      <a class="btn btn-sm" href="/library/creators">Browse channels</a>
    {:else if tags.length}
      <p class="text-sm text-base-content/65">No videos match these tags.</p>
      <button class="btn btn-sm" type="button" onclick={() => tags = []}>Clear tag filters</button>
    {:else if mode === 'inbox'}
      <p class="text-sm text-base-content/65">No visible archives from followed channels in this window.</p>
      <a class="btn btn-sm" href="/library/creators">Manage followed channels</a>
      <a class="btn btn-sm" href="/library/organize?tab=dismissed">Review dismissed videos</a>
    {:else}
      <p class="text-sm text-base-content/65">{mode === 'recommended' ? 'No matching recommendations yet.' : 'No videos match this view.'}</p>
    {/if}
  {:else}
    {#each sections as [label, cards] (label)}
      <section aria-label={label || title}>
          {#if label}<h2 class="mb-3 text-base font-semibold">{label}</h2>{/if}
        <div class={gridClasses[viewing.appearance.density]}>
          {#each cards as media (media.mediaGuid)}
            <MediaCardFrame mediaGuid={media.mediaGuid} title={media.title} creator={media.account.accountName}
              accountId={media.account.accountId} platform={media.account.platform} description={media.description}
              audioOnly={media.audioOnly} videoWidth={media.videoWidth} videoHeight={media.videoHeight} wasLive={media.wasLive} explicitShorts={mode === 'shorts'}
              href={mode === 'shorts' ? shortsWatchUrl(media.mediaGuid) : undefined}
              duration={media.durationSeconds} thumbnail={media.thumbnailStoragePath ? `/api/media/watch/${media.mediaGuid}/thumbnail` : null}>
              {#snippet children(displayTitle)}
                <div class="space-y-1 px-1 pt-2">
                  <h2 class="line-clamp-2 text-sm font-semibold">{displayTitle}</h2>
                  <a class="link-hover text-xs text-base-content/65" href={`/channel/${media.account.accountId}`}>{media.account.accountName}</a>
                  {#if mode === 'inbox' && media.archivedAt}
                    <p class="text-xs text-base-content/65">Archived {new Date(media.archivedAt).toLocaleDateString()}</p>
                  {/if}
                  {#if mode === 'recommended'}
                    <ul class="space-y-1 text-xs text-base-content/70">
                      {#each recommendations.find((item) => item.media.mediaGuid === media.mediaGuid)?.reasons ?? [] as reason}
                        <li>{reason}</li>
                      {/each}
                    </ul>
                  {/if}
                </div>
              {/snippet}
            </MediaCardFrame>
          {/each}
        </div>
      </section>
    {/each}
    {#if allVisible > visibleCount}
      <button type="button" class="btn btn-sm" onclick={() => visibleCount += 24}>Show more</button>
    {/if}
  {/if}
</section>
