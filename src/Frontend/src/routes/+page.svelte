<script lang="ts">
  import { translate } from '#lib/household.js';
  import { page } from '$app/state';
  const t = (key:string)=>translate(page.data.preferences?.language,key);
  import MediaCardFrame from '#lib/components/MediaCardFrame.svelte';
  import { gridClasses, viewing } from '#lib/viewing.svelte.js';
  import { onMount } from 'svelte';
  import {
    Camera,
    ChevronRight,
    Clock,
    Globe
  } from '@lucide/svelte';
  import { formatBytes, formatDuration, formatRelativeDate } from '#lib/media.js';
  import { getGlobalStatistics, type StatisticsOverview } from '#lib/api/statistics.js';
  import { listInProgress } from '#lib/api/watchState.js';

  interface ContinueCard {
    mediaGuid: string;
    positionSeconds: number;
    durationSeconds: number | null;
    lastPlayedAt: string;
    title: string;
    creator: string;
    creatorId?: number;
    platform?: string;
    description?: string | null;
    audioOnly?: boolean;
    videoWidth?: number | null;
    videoHeight?: number | null;
    wasLive?: boolean;
    hasThumbnail: boolean;
  }

  interface MediaSummary {
    title: string;
    thumbnailStoragePath?: string | null;
    durationSeconds?: number | null;
    description?: string | null;
    audioOnly?: boolean;
    videoWidth?: number | null;
    videoHeight?: number | null;
    wasLive?: boolean;
    account: { accountName: string; accountId?: number; platform?: string };
  }

  let continueCards = $state<ContinueCard[]>([]);
  let continueLoading = $state(true);
  let overview = $state<StatisticsOverview | null>(null);

  onMount(() => {
    void loadContinueWatching();
    void loadOverview();
  });

  async function loadOverview() {
    try {
      overview = await getGlobalStatistics();
    } catch {
      // The overview cards are secondary; continue watching remains the primary page content.
      overview = null;
    }
  }

  async function loadContinueWatching() {
    try {
      const states = await listInProgress(12);
      const cards = await Promise.all(
        states.map(async (state): Promise<ContinueCard | null> => {
          let summary: MediaSummary | null = null;
          try {
            const response = await fetch(`/api/metadata/${state.mediaGuid}`);
            summary = response.ok ? ((await response.json()) as MediaSummary) : null;
          } catch {
            summary = null;
          }
          if (!summary) {
            return null;
          }

          const duration = state.durationSeconds ?? summary.durationSeconds ?? null;
          const position = state.positionSeconds ?? 0;
          return {
            mediaGuid: state.mediaGuid,
            positionSeconds: position,
            durationSeconds: duration,
            lastPlayedAt: state.lastPlayedAt,
            title: summary.title,
            creator: summary.account.accountName,
            creatorId: summary.account.accountId,
            platform: summary.account.platform,
            description: summary.description,
            audioOnly: summary.audioOnly,
            videoWidth: summary.videoWidth,
            videoHeight: summary.videoHeight,
            wasLive: summary.wasLive,
            hasThumbnail: Boolean(summary.thumbnailStoragePath)
          };
        })
      );
      continueCards = cards.filter((card): card is ContinueCard => card !== null);
    } catch {
      // The section quietly disappears when the list can't be loaded (e.g. logged out).
      continueCards = [];
    } finally {
      continueLoading = false;
    }
  }

  function resumeHref(card: ContinueCard): string {
    return `/watch/${card.mediaGuid}?t=${Math.floor(card.positionSeconds)}`;
  }

  const libraryTabHref = (tab: 'History' | 'Liked') => `/library?tab=${encodeURIComponent(tab)}`;
  const guideKey = $derived("froststream:guide:" + page.data.user?.subject);
  let dismissed = $state(false);
  onMount(() => { dismissed = localStorage.getItem(guideKey) === "hidden"; });
</script>
{#if overview?.inventory.totalMedia === 0 && !dismissed}
  <section class="mb-8 rounded-box bg-base-200 p-5">
    <div class="flex items-center justify-between gap-3">
      <h2 class="text-xl font-bold">Start your library</h2>
      <button class="btn btn-ghost btn-sm" onclick={() => { dismissed = true; localStorage.setItem(guideKey,'hidden'); }}>Dismiss</button>
    </div>
    <p class="my-2">Choose a starting point. Follow progress in <a class="link" href="/jobs">Jobs</a>.</p>
    <div class="grid gap-3 md:grid-cols-3">
      <a class="rounded-box bg-base-100 p-4 hover:text-primary" href="/creators"><strong>Track a creator</strong><p class="text-sm mt-2">Select Track creator, paste a channel URL and choose how often to scan.</p></a>
      <a class="rounded-box bg-base-100 p-4 hover:text-primary" href="/admin/import"><strong>Import files</strong><p class="text-sm mt-2">Put videos in a worker’s incoming folder, start an import and review metadata.</p></a>
      <a class="rounded-box bg-base-100 p-4 hover:text-primary" href="/download"><strong>Download a video</strong><p class="text-sm mt-2">Paste a video URL, review the download settings and queue your first video.</p></a>
    </div>
  </section>
{/if}


<svelte:head>
  <title>FrostStream</title>
  <meta
    name="description"
    content="A dark media dashboard shell for browsing a personal FrostStream library."
  />
</svelte:head>

<section aria-labelledby="continue-watching-title">
  <div class="mb-4 flex items-end justify-between gap-4">
    <div>
      <h2 id="continue-watching-title" class="text-xl font-bold tracking-tight text-base-content">
        {t('Continue watching')}
      </h2>
      <p class="mt-1 text-sm text-base-content/50">{t('Pick up where you left off across devices')}</p>
    </div>
    <div class="hidden items-center gap-2 sm:flex">
      <a
        href={libraryTabHref('History')}
        class="rounded-field border-[length:var(--border)] border-base-300 bg-base-200/60 px-3 py-1.5 text-xs font-semibold text-base-content/80 transition hover:bg-base-300 hover:text-base-content"
      >
        {t('History')}
      </a>
      <a
        href={libraryTabHref('Liked')}
        class="rounded-field border-[length:var(--border)] border-base-300 bg-base-200/60 px-3 py-1.5 text-xs font-semibold text-base-content/80 transition hover:bg-base-300 hover:text-base-content"
      >
        {t('Liked')}
      </a>
      <a href="/library" class="flex items-center gap-1 rounded-field px-2 py-1 text-xs font-semibold text-base-content/50 transition hover:text-primary">
        {t('See all')}
        <ChevronRight class="h-3 w-3" />
      </a>
    </div>
  </div>

  {#if continueLoading}
    <div class="flex justify-center py-12">
      <span class="loading loading-spinner loading-md"></span>
    </div>
  {:else if continueCards.length === 0}
    <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-10 text-center">
      <Clock class="mx-auto h-10 w-10 text-base-content/30" />
      <p class="mt-4 text-sm font-semibold text-base-content/80">Nothing in progress</p>
      <p class="mt-1 text-sm text-base-content/50">Start a video from your library and it will show up here.</p>
    </div>
  {:else}
    <div class={["", gridClasses[viewing.appearance.density]]}>
      {#each continueCards as item (item.mediaGuid)}
        <MediaCardFrame mediaGuid={item.mediaGuid} title={item.title} creator={item.creator} accountId={item.creatorId}
            platform={item.platform} description={item.description}
            continueWatching audioOnly={item.audioOnly} videoWidth={item.videoWidth} videoHeight={item.videoHeight} wasLive={item.wasLive} duration={item.durationSeconds} thumbnail={item.hasThumbnail ? `/api/media/watch/${item.mediaGuid}/thumbnail` : null} href={resumeHref(item)} initialWatchState={{ completed: false, positionSeconds: item.positionSeconds, durationSeconds: item.durationSeconds }}>
          {#snippet children(displayTitle)}
          <div class="mt-3 min-w-0 px-1">
            <h3 class="truncate text-sm font-semibold text-base-content/90">{displayTitle}</h3>
            <p class="mt-1 truncate text-xs text-base-content/50">
              {[
                item.creator,
                formatDuration(item.positionSeconds) ? `at ${formatDuration(item.positionSeconds)}` : null,
                formatRelativeDate(item.lastPlayedAt)
              ]
                .filter(Boolean)
                .join(' · ')}
            </p>
          </div>
        {/snippet}
          </MediaCardFrame>
      {/each}
    </div>
  {/if}
</section>

<section class="mt-10 grid gap-4 md:grid-cols-3" aria-label="Library overview">
  <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
    <Camera class="h-5 w-5 text-primary" />
    <p class="mt-4 text-2xl font-bold text-base-content">{overview?.inventory.totalMedia.toLocaleString() ?? '-'}</p>
    <p class="mt-1 text-xs text-base-content/50">{t('Videos in your library')}</p>
  </div>
  <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
    <Globe class="h-5 w-5 text-secondary" />
    <p class="mt-4 text-2xl font-bold text-base-content">{overview?.inventory.totalChannels.toLocaleString() ?? '-'}</p>
    <p class="mt-1 text-xs text-base-content/50">{t('Channels followed')}</p>
  </div>
  <div class="rounded-box border-[length:var(--border)] border-base-300/80 bg-base-200/40 p-5">
    <Clock class="h-5 w-5 text-success" />
    <p class="mt-4 text-2xl font-bold text-base-content">{overview ? formatBytes(overview.inventory.totalBytes) : '-'}</p>
    <p class="mt-1 text-xs text-base-content/50">{t('Ready to watch offline')}</p>
  </div>
</section>
