<script lang="ts">
  import { page } from '$app/state';
  import { Activity, CalendarClock, Clock3, Radio, SkipForward, Target } from '@lucide/svelte';
  import type { ChartConfiguration } from 'chart.js';
  import { getPulse, type PulseRanking, type PulseStatistics } from '#lib/api/statistics.js';
  import ArchiveStatistics from '#lib/components/admin/ArchiveStatistics.svelte';
  import StatisticsChart from '#lib/components/admin/StatisticsChart.svelte';
  import { readChartTheme } from '#lib/charts/theme.js';
  import { theme } from '#lib/stores/theme.js';
  import { personalLibrary, type LibraryEntry } from '#lib/personalLibrary.svelte.js';
  import { formatDuration } from '#lib/media.js';

  let days = $state(30);
  let scope = $state('personal');
  let data = $state<PulseStatistics | null>(null);
  let pending = $state(true);
  let failed = $state(false);
  let reload = $state(0);
  let archiveOpen = $state(false);
  let scheduleFailed = $state(false);
  let removing = $state<string | null>(null);
  let chartTheme = $state(readChartTheme());
  const administrator = $derived(page.data.canManageAuthentication === true);
  const weekdays = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
  const hours = Array.from({ length: 24 }, (_, hour) => hour);
  const durationLabels = ['Under 5 min', '5–15 min', '15–30 min', '30–60 min', '1 hr or more'];
  const dateLabel = new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', timeZone: 'UTC' });
  const planned = $derived.by(() => {
    const now = Date.now() / 1000;
    const schedules = personalLibrary.entries
      .filter((entry): entry is LibraryEntry & { scheduledFor: number } =>
        entry.kind === 'schedule' && entry.scheduledFor !== undefined)
      .sort((a, b) => a.scheduledFor - b.scheduledFor);
    const past = schedules.filter((entry) => entry.scheduledFor <= now);
    const upcoming = schedules.filter((entry) => entry.scheduledFor > now);
    return [...upcoming, ...past.slice(-3).reverse()];
  });

  $effect(() => {
    let frame = 0;
    const unsubscribe = theme.subscribe(() => {
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(() => { chartTheme = readChartTheme(); });
    });
    return () => {
      cancelAnimationFrame(frame);
      unsubscribe();
    };
  });

  $effect(() => {
    const selection = scope;
    const range = days;
    const controller = new AbortController();
    void load(range, selection, controller.signal, reload);
    return () => controller.abort();
  });

  async function load(range: number, selection: string, signal: AbortSignal, _refresh: number) {
    pending = true;
    failed = false;
    data = null;
    try {
      const result = await getPulse(range, selection, signal);
      if (!signal.aborted) data = result;
    } catch {
      if (!signal.aborted) failed = true;
    } finally {
      if (!signal.aborted) pending = false;
    }
  }

  $effect(() => {
    void personalLibrary.load().catch(() => { scheduleFailed = true; });
  });

  async function removeSchedule(entry: LibraryEntry) {
    removing = entry.id;
    scheduleFailed = false;
    try {
      await personalLibrary.change([{ entry, remove: true }]);
    } catch {
      scheduleFailed = true;
    } finally {
      removing = null;
    }
  }

  const profiles = $derived(data?.profiles.filter((profile) => profile.subject !== page.data.user?.subject) ?? []);
  // Keep profile choices stable across loading and error states.
  let knownProfiles = $state<PulseStatistics['profiles']>([]);
  $effect(() => { if (data) knownProfiles = profiles; });
  const peak = $derived(Math.max(1, ...(data?.heatmap ?? [])));
  const longestDistribution = $derived(Math.max(1, ...(data?.sessionDurations ?? [])));

  function duration(seconds: number) {
    return formatDuration(Math.round(seconds)) ?? (seconds > 0 ? '<1 sec' : '0 sec');
  }

  function rate(numerator: number, denominator: number) {
    return denominator ? `${Math.round(100 * numerator / denominator)}%` : '—';
  }

  const trendChart = $derived.by((): ChartConfiguration => ({
    type: 'line',
    data: {
      labels: data?.trend.map((point) => dateLabel.format(point.start * 1000)) ?? [],
      datasets: [{
        label: 'Minutes watched',
        data: data?.trend.map((point) => Math.round(point.seconds / 6) / 10) ?? [],
        borderColor: chartTheme.primary,
        fill: false,
        pointRadius: 0,
        pointHitRadius: 9
      }]
    },
    options: {
      responsive: true,
      maintainAspectRatio: false,
      plugins: { legend: { display: false } },
      scales: {
        x: { ticks: { maxTicksLimit: 8, color: chartTheme.baseContent } },
        y: { beginAtZero: true, ticks: { color: chartTheme.baseContent }, title: { display: true, text: 'Minutes' } }
      }
    }
  }));
</script>

{#snippet ranking(title: string, rows: PulseRanking[], empty: string, link?: string)}
  <section class="rounded-box border border-base-300 bg-base-200/35 p-4">
    <h2 class="font-semibold">{title}</h2>
    {#if rows.length === 0}
      <p class="mt-2 text-sm text-base-content/60">{empty}</p>
    {:else}
      <ol class="mt-2 divide-y divide-base-300">
        {#each rows as row (row.id)}
          <li class="flex items-baseline justify-between gap-3 py-2 text-sm">
            {#if link}
              <a class="truncate hover:underline" href={link + encodeURIComponent(row.id)}>{row.label}</a>
            {:else}
              <span class="truncate">{row.label}</span>
            {/if}
            <span class="shrink-0 tabular-nums text-base-content/65">{duration(row.seconds)}</span>
          </li>
        {/each}
      </ol>
    {/if}
  </section>
{/snippet}

{#snippet metric(label: string, value: string, caption: string, Icon: typeof Clock3)}
  <div class="rounded-box border border-base-300 bg-base-200/45 p-4">
    <div class="flex items-center gap-2 text-sm text-base-content/70"><Icon class="h-4 w-4 text-primary" />{label}</div>
    <p class="mt-2 text-2xl font-bold tabular-nums">{value}</p>
    <p class="mt-1 text-xs text-base-content/65">{caption}</p>
  </div>
{/snippet}

<section class="space-y-4" aria-labelledby="pulse-title">
  <div class="flex flex-wrap items-end justify-between gap-3">
    <div>
      <h1 id="pulse-title" class="flex items-center gap-2 text-xl font-bold tracking-tight">
        <Activity class="h-5 w-5 text-primary" /> Pulse
      </h1>
      <p class="mt-1 text-sm text-base-content/65">Viewing activity and archive statistics</p>
    </div>
    <div class="flex flex-wrap gap-2">
      {#if administrator && !page.data.singleUser}
        <select aria-label="Viewing profile" class="select select-sm" bind:value={scope}>
          <option value="personal">My activity</option>
          <option value="combined">All profiles</option>
          {#each knownProfiles as profile (profile.subject)}
            <option value={`profile:${profile.subject}`}>{profile.name}</option>
          {/each}
        </select>
      {/if}
      <select aria-label="Viewing activity date range" class="select select-sm" bind:value={days}>
        <option value={30}>Last 30 days</option>
        <option value={90}>Last 90 days</option>
        <option value={365}>Last 365 days</option>
      </select>
      <button type="button" class="btn btn-sm btn-neutral" disabled={pending} onclick={() => reload++}>Refresh</button>
    </div>
  </div>

  {#if pending}
    <p role="status" class="rounded-box border border-base-300 p-5 text-sm">Loading viewing activity…</p>
  {:else if failed}
    <p role="alert" class="alert alert-error">Could not load viewing statistics. Select Refresh to retry.</p>
  {:else if data}
    <div class="grid grid-cols-2 gap-3 lg:grid-cols-5">
      {@render metric('Time watched', duration(data.watchedSeconds), 'Measured playback time', Clock3)}
      {@render metric('Video completion', rate(data.completed, data.videos), `${data.completed} of ${data.videos} videos`, Target)}
      {@render metric('Subscription engagement', rate(data.engagedSubscriptions, data.subscriptions), `${data.engagedSubscriptions} of ${data.subscriptions} follows watched`, Radio)}
      {@render metric('Scheduled completion', rate(data.completedSchedules, data.scheduled), `${data.completedSchedules} of ${data.scheduled} due viewings`, CalendarClock)}
      {@render metric('SponsorBlock time saved', duration(data.sponsorSeconds), 'Skipped automatically during playback', SkipForward)}
    </div>

    {#if data.watchedSeconds === 0}
      <p class="text-sm text-base-content/65">Measured viewing activity will appear here as you watch videos.</p>
    {/if}

    <div class="grid gap-3 xl:grid-cols-2">
      <section class="min-w-0 rounded-box border border-base-300 bg-base-200/35 p-4">
        <h2 class="font-semibold">Viewing activity by hour</h2>
        <p class="mb-3 text-xs text-base-content/65">Monday through Sunday · UTC</p>
        <div class="overflow-x-auto">
          <table class="w-full min-w-120 table-fixed border-separate border-spacing-0.5 text-center text-xs">
            <thead>
              <tr>
                <th class="w-9"><span class="sr-only">Day</span></th>
                {#each hours as hour (hour)}
                  <th scope="col"><span class={hour % 4 === 0 ? '' : 'sr-only'}>{hour}</span></th>
                {/each}
              </tr>
            </thead>
            <tbody>
              {#each weekdays as weekday, day (weekday)}
                <tr>
                  <th scope="row" class="pr-1 text-left font-normal">{weekday}</th>
                  {#each hours as hour (hour)}
                    {const seconds = $derived(data.heatmap[day * 24 + hour] ?? 0)}
                    <td>
                      <span class="block h-4 rounded-sm bg-base-300" title={`${weekday} ${hour}:00 UTC · ${duration(seconds)}`}>
                        <span class="block h-full rounded-sm bg-primary" style:opacity={seconds > 0 ? 0.2 + 0.8 * seconds / peak : 0}></span>
                        <span class="sr-only">{duration(seconds)}</span>
                      </span>
                    </td>
                  {/each}
                </tr>
              {/each}
            </tbody>
          </table>
        </div>
      </section>

      <section class="min-w-0 rounded-box border border-base-300 bg-base-200/35 p-4">
        <h2 class="mb-2 font-semibold">Viewing trend</h2>
        <StatisticsChart config={trendChart} ariaLabel="Daily viewing time in minutes, UTC" height="11rem" />
      </section>
    </div>

    <div class="grid gap-3 md:grid-cols-2 xl:grid-cols-3">
      {@render ranking('Most-watched channels', data.channels, 'No measured channel activity.', '/channel/')}
      {@render ranking('Most-watched videos', data.topVideos, 'No measured video activity.', '/watch/')}
      {@render ranking('Most-watched personal tags', data.tags, 'No measured activity for tagged videos or channels.')}
      {@render ranking('Rarely watched follows', data.rareChannels, 'No follows below five minutes of measured viewing.', '/channel/')}
      <section class="rounded-box border border-base-300 bg-base-200/35 p-4">
        <h2 class="font-semibold">Viewing session duration</h2>
        <dl class="mt-2 space-y-2">
          {#each durationLabels as label, index (label)}
            {const count = $derived(data.sessionDurations[index] ?? 0)}
            <div class="flex items-center gap-2 text-sm">
              <dt class="w-25 shrink-0">{label}</dt>
              <dd class="flex flex-1 items-center justify-between gap-2">
                <progress class="progress progress-primary" aria-label={label} max={longestDistribution} value={count}></progress>
                <span class="tabular-nums">{count}</span>
              </dd>
            </div>
          {/each}
        </dl>
      </section>
      <section class="rounded-box border border-base-300 bg-base-200/35 p-4">
        <h2 class="font-semibold">My viewing schedule</h2>
        {#if scheduleFailed}
          <p role="alert" class="mt-2 text-sm text-error">Could not update or load your viewing schedule.</p>
        {/if}
        {#if planned.length === 0}
          <p class="mt-2 text-sm text-base-content/65">Schedule a viewing from a video’s watch page.</p>
        {:else}
          <ul class="mt-2 divide-y divide-base-300">
            {#each planned as entry (entry.id)}
              <li class="flex items-center justify-between gap-2 py-2 text-sm">
                <div class="min-w-0">
                  <a href={`/watch/${entry.mediaGuid}`} class="block truncate hover:underline">{entry.name || 'Scheduled video'}</a>
                  <span class="text-xs text-base-content/65">{new Date(entry.scheduledFor * 1000).toLocaleString()}</span>
                </div>
                {#if entry.scheduledFor * 1000 > Date.now()}
                  <button type="button" class="btn btn-xs btn-ghost" disabled={removing !== null}
                    aria-label={`Cancel ${entry.name || 'scheduled viewing'}`} onclick={() => removeSchedule(entry)}>Cancel</button>
                {/if}
              </li>
            {/each}
          </ul>
        {/if}
      </section>
    </div>
  {/if}

  <details class="rounded-box border border-base-300 bg-base-200/35" bind:open={archiveOpen}>
    <summary class="cursor-pointer px-4 py-3 font-semibold">Library and download statistics</summary>
    {#if archiveOpen}
      <ArchiveStatistics embedded />
    {/if}
  </details>
</section>
