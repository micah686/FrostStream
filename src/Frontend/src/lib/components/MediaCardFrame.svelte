<script lang="ts">
  import type { Snippet } from 'svelte';
  import { Check, Play } from '@lucide/svelte';
  import { getWatchState, type WatchState } from '#lib/api/watchState.js';
  import { accentFor, formatDuration, initialsFor } from '#lib/media.js';
  import { viewing } from '#lib/viewing.svelte.js';
  import { effectiveTags, videoPreferences } from '#lib/personalLibrary.svelte.js';
  import { browsingHidden, discovery, loadBranding, type Branding } from '#lib/discovery.svelte.js';
  import OrganizeVideo from './library/OrganizeVideo.svelte';
  import MediaActions from './MediaActions.svelte';

  let {
    mediaGuid, title, creator, accountId, description, videoWidth, videoHeight, wasLive, explicitShorts = false, continueWatching = false, duration = null, thumbnail = null, platform,
    href = `/watch/${mediaGuid}`, initialWatchState, children
  }: {
    mediaGuid: string;
    title: string;
    creator: string;
    accountId?: number;
    description?: string | null;
    videoWidth?: number | null;
    videoHeight?: number | null;
    wasLive?: boolean;
    explicitShorts?: boolean;
    continueWatching?: boolean;
    duration?: number | null;
    thumbnail?: string | null;
    platform?: string;
    href?: string;
    initialWatchState?: Pick<WatchState, 'completed' | 'positionSeconds' | 'durationSeconds'>;
    children?: Snippet<[string]>;
  } = $props();

  const media = $derived({ mediaGuid, title, description, videoWidth, videoHeight, wasLive, durationSeconds: duration,
    account: { accountId, accountName: creator, platform } });
  const tags = $derived(effectiveTags(media).all);
  const hidden = $derived(browsingHidden(media, explicitShorts ? 'shorts' : continueWatching ? 'continue' : 'browse'));
  let branding = $state<Branding | null>(null);
  let cardElement = $state<HTMLElement | null>(null);
  const displayTitle = $derived(branding?.title || title);
  const displayThumbnail = $derived(branding?.thumbnail || thumbnail);

  $effect(() => {
    const guid = mediaGuid;
    const element = cardElement;
    branding = null;
    if (!element || !discovery.alternativeBranding || hidden) return;
    let active = true;
    const observer = new IntersectionObserver((entries) => {
      if (!entries.some((entry) => entry.isIntersecting)) return;
      observer.disconnect();
      void loadBranding(guid).then((result) => { if (active) branding = result; });
    }, { rootMargin: '160px' });
    observer.observe(element);
    return () => { active = false; observer.disconnect(); };
  });

  let fetchedState = $state<WatchState | null>(null);
  const watchState = $derived(initialWatchState ?? fetchedState);
  const watched = $derived(watchState?.completed === true);
  const appearance = $derived(viewing.appearance.watched);
  const total = $derived(watchState?.durationSeconds ?? duration ?? 0);
  const progress = $derived(total > 0 ? Math.max(0, Math.min(100, (watchState?.positionSeconds ?? 0) / total * 100)) : 0);

  $effect(() => {
    const guid = mediaGuid;
    if (initialWatchState || hidden) return;
    let active = true;
    void getWatchState(guid).then((result) => {
      if (active) fetchedState = result;
    }).catch(() => {});
    return () => { active = false; };
  });
</script>

{#if !hidden && !(watched && appearance === 'hide')}
  <article class="group min-w-0" bind:this={cardElement}>
    <div class="relative">
      <a {href} aria-label={`Play ${displayTitle}`}
        class={`relative block ${explicitShorts ? 'aspect-[9/16]' : 'aspect-video'} w-full overflow-hidden rounded-box bg-gradient-to-br ${accentFor(mediaGuid)} shadow-lg shadow-black/20`}>
        <span class="absolute inset-0 grid place-items-center text-3xl font-black text-base-content/30">
          {initialsFor(creator)}
        </span>
        {#if displayThumbnail}
          {#key displayThumbnail}<img src={displayThumbnail} alt="" loading="lazy" decoding="async" class={["absolute inset-0 h-full w-full", explicitShorts ? "object-contain bg-black" : "object-cover"]}
            onerror={(event) => { if (event.currentTarget instanceof HTMLImageElement) {
              if (branding?.thumbnail && thumbnail) branding = { ...branding, thumbnail: null };
              else event.currentTarget.hidden = true;
            } }} />{/key}
        {/if}
        {#if watched && appearance === 'dim'}
          <span class="absolute inset-0 bg-black/55"></span>
        {/if}
        {#if platform}
          <span class="absolute left-2 top-2 rounded bg-neutral px-2 py-0.5 text-[10px] font-semibold uppercase text-neutral-content">{platform}</span>
        {/if}
        {#if watched && appearance === 'check'}
          <span class="absolute bottom-2 left-2 rounded bg-neutral p-1 text-neutral-content" title="Watched">
            <Check class="h-4 w-4" aria-label="Watched" />
          </span>
        {/if}
        {#if formatDuration(duration)}
          <span class="absolute bottom-2 right-2 rounded bg-neutral px-1.5 py-0.5 text-[10px] font-semibold text-neutral-content">
            {formatDuration(duration)}
          </span>
        {/if}
        {#if !watched && progress > 0}
          <span class="absolute inset-x-0 bottom-0 h-1 bg-base-300" role="progressbar"
            aria-label="Playback progress" aria-valuenow={Math.round(progress)}>
            <span class="block h-full bg-primary" style:width={`${progress}%`}></span>
          </span>
        {/if}
        <span class="absolute inset-0 grid place-items-center opacity-0 transition-opacity group-hover:opacity-100">
          <span class="grid h-10 w-10 place-items-center rounded-full bg-neutral text-neutral-content"><Play class="h-5 w-5" /></span>
        </span>
      </a>
      <div class="absolute inset-x-1 top-1 flex justify-end opacity-100 transition-opacity
        [@media(hover:hover)]:opacity-0 group-hover:opacity-100 group-focus-within:opacity-100">
        <OrganizeVideo {media} compact />
        <MediaActions {mediaGuid} {title} {creator} {duration} seconds={watchState?.positionSeconds ?? 0} compact />
      </div>
    </div>
    {@render children?.(displayTitle)}
    {#if videoPreferences(mediaGuid)?.pinned || tags.length}
      <div class="mt-1 flex flex-wrap gap-1 px-1">
        {#if videoPreferences(mediaGuid)?.pinned}<span class="badge badge-sm badge-primary">Pinned</span>{/if}
        {#each tags as tag}
          <a class="badge badge-sm link-hover" href={`/library/organize?tab=tags&tag=${encodeURIComponent(tag)}`}>{tag}</a>
        {/each}
      </div>
    {/if}
  </article>
{/if}
