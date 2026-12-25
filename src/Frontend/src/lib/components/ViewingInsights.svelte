<script lang="ts">
  import { ApiRequestError } from '#lib/api/http.js';
  import { getViewingInsights, type Ranking, type ViewingInsights } from '#lib/api/viewingInsights.js';

  let { administrative = false }: { administrative?: boolean } = $props();
  let days = $state(30);
  let subject = $state('');
  let users = $state<ViewingInsights['users']>([]);
  let data = $state<ViewingInsights>();
  let error = $state('');
  let denied = $state(false);
  let attempt = $state(0);
  let selectedDay = $state('');
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
  const weekdays = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
  const hours = Array.from({ length: 24 }, (_, i) => i);
  const durationLabels = ['Under 1 minute', '1–5 minutes', '5–15 minutes', '15–30 minutes', '30 minutes or more'];
  const peakDay = $derived(Math.max(1, ...(data?.trend.map(day => day.watchedMs) ?? [])));
  const peakHour = $derived(Math.max(1, ...(data?.heatmap.flat() ?? [])));
  const activeDay = $derived(data?.trend.find(day => day.date === selectedDay) ?? data?.trend.at(-1));

  $effect(() => {
    const controller = new AbortController();
    void load(days, administrative ? subject : undefined, controller.signal, attempt);
    return () => controller.abort();
  });

  async function load(range: number, owner: string | undefined, signal: AbortSignal, _attempt: number) {
    data = undefined;
    error = '';
    denied = false;
    selectedDay = '';
    try {
      const result = await getViewingInsights(range, zone, owner, signal);
      if (!signal.aborted) {
        data = result;
        users = result.users;
      }
    } catch (cause) {
      if (signal.aborted) return;
      denied = cause instanceof ApiRequestError && cause.status === 403;
      error = denied ? 'Your account does not have access to these viewing insights.' : 'Could not load viewing insights.';
    }
  }

  function time(ms: number) {
    if (!ms) return '0 min';
    if (ms < 1000) return '<1 sec';
    if (ms < 60_000) return `${Math.floor(ms / 1000)} sec`;
    const minutes = Math.floor(ms / 60_000);
    return minutes < 60 ? `${minutes} min` : `${Math.floor(minutes / 60)} hr ${minutes % 60} min`;
  }

  function percentage(part: number, total: number) {
    return total ? `${Math.round(part * 100 / total)}%` : '—';
  }

  function labelDate(date: string) {
    return new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', timeZone: 'UTC' })
      .format(new Date(`${date}T00:00:00Z`));
  }
</script>

<svelte:head><title>{administrative ? 'User viewing insights' : 'Viewing insights'} · FrostStream</title></svelte:head>

<div class="mx-auto max-w-7xl space-y-5 pb-8">
  <header class="flex flex-wrap items-end justify-between gap-4">
    <div>
      <h1 class="text-2xl font-bold">{administrative ? 'User viewing insights' : 'Viewing insights'}</h1>
      <p class="mt-1 text-sm text-base-content/70">Activity recorded by the FrostStream web player · {zone}</p>
    </div>
    <div class="flex flex-wrap gap-3">
      {#if administrative && !denied}
        <label class="form-control grid gap-1 text-sm">
          User
          <select class="select select-sm" bind:value={subject}>
            <option value="">All users</option>
            {#each users as user (user.subject)}
              <option value={user.subject}>{user.name}</option>
            {/each}
          </select>
        </label>
      {/if}
      <label class="form-control grid gap-1 text-sm">
        Date range
        <select class="select select-sm" bind:value={days}>
          <option value={7}>Last 7 days</option>
          <option value={30}>Last 30 days</option>
          <option value={90}>Last 90 days</option>
        </select>
      </label>
    </div>
  </header>

  {#if error}
    <div class="alert alert-error" role="alert">
      <span>{error}</span>
      {#if !denied}<button type="button" class="btn btn-sm" onclick={() => attempt++}>Retry</button>{/if}
    </div>
  {:else if !data}
    <p role="status" class="text-sm">Loading viewing insights…</p>
  {:else}
    <dl class="grid grid-cols-2 gap-3 xl:grid-cols-5">
      {@render stat('Time watched', time(data.watchedMs), `${data.sessions} playback sessions`)}
      {@render stat('Videos viewed', String(data.videos), `${data.completedVideos} marked watched`)}
      {@render stat('Video completion', percentage(data.completedVideos, data.videos), 'Among videos viewed in this period')}
      {@render stat('Subscription engagement', percentage(data.engagedChannels, data.followedChannels), `${data.engagedChannels} of ${data.followedChannels} follows watched`)}
      {@render stat('SponsorBlock time saved', time(data.savedMs), 'From skips of marked chapters')}
    </dl>

    {#if !data.watchedMs}
      <p class="rounded-box bg-base-200 p-4 text-sm">No viewing time was recorded in this period. Activity appears after playback is recorded.</p>
    {/if}

    <section class="rounded-box bg-base-200 p-4 sm:p-5">
      <h2 class="text-lg font-semibold">Daily viewing time</h2>
      <div class="mt-4 flex h-28 items-end gap-px border-b border-base-content/20 sm:gap-0.5">
        {#each data.trend as day (day.date)}
          {@const label = `${labelDate(day.date)} · ${time(day.watchedMs)}`}
          <button type="button" title={label} aria-label={label} aria-pressed={activeDay?.date === day.date}
            class={['min-w-0 flex-1 rounded-t-sm hover:bg-primary focus-visible:outline focus-visible:outline-2',
              activeDay?.date === day.date ? 'bg-primary' : 'bg-primary/55']}
            style:height={`max(3px, ${100 * day.watchedMs / peakDay}%)`}
            onclick={() => selectedDay = day.date}
          ></button>
        {/each}
      </div>
      <div class="mt-2 flex flex-wrap justify-between gap-2 text-xs text-base-content/70">
        <span>{labelDate(data.trend[0].date)}</span>
        {#if activeDay}<output>{labelDate(activeDay.date)} · {time(activeDay.watchedMs)}</output>{/if}
        <span>{labelDate(data.trend[data.trend.length - 1].date)}</span>
      </div>
    </section>

    <section class="rounded-box bg-base-200 p-4 sm:p-5">
      <h2 class="text-lg font-semibold">Viewing activity by weekday and hour</h2>
      <div class="mt-3 overflow-x-auto">
        <table class="w-full min-w-[42rem] border-separate border-spacing-1 text-xs">
          <thead>
            <tr>
              <th scope="col" class="text-left">Day</th>
              {#each hours as hour}
                <th scope="col" class="text-center font-normal">{hour}</th>
              {/each}
            </tr>
          </thead>
          <tbody>
            {#each data.heatmap as row, day}
              <tr>
                <th scope="row" class="text-left font-medium">{weekdays[day].slice(0, 3)}</th>
                {#each row as ms, hour}
                  <td class="h-5 rounded-sm" title={`${weekdays[day]} ${hour}:00 · ${time(ms)}`}
                    style:background-color={`color-mix(in oklab, var(--color-primary) ${ms ? 20 + 80 * ms / peakHour : 0}%, var(--color-base-300))`}>
                    <span class="sr-only">{time(ms)}</span>
                  </td>
                {/each}
              </tr>
            {/each}
          </tbody>
        </table>
      </div>
    </section>

    <div class="grid gap-4 lg:grid-cols-3">
      {@render rankings('Most-watched videos', data.videosByTime, '/watch/')}
      {@render rankings('Most-watched channels', data.channelsByTime, '/channel/')}
      {@render rankings('Most-watched personal tags', data.tagsByTime)}
    </div>

    <div class="grid gap-4 lg:grid-cols-3">
      <section class="rounded-box bg-base-200 p-4 sm:p-5">
        <h2 class="text-lg font-semibold">Session lengths</h2>
        <dl class="mt-3 space-y-2 text-sm">
          {#each durationLabels as label, index}
            <div class="flex items-center justify-between gap-4">
              <dt>{label}</dt><dd class="tabular-nums">{data.sessionDurations[index]}</dd>
            </div>
          {/each}
        </dl>
      </section>
      {@render rankings('Rarely watched followed channels', data.rarelyWatchedChannels, '/channel/', 'Under 5 minutes in this period')}
      <section class="rounded-box bg-base-200 p-4 sm:p-5">
        <h2 class="text-lg font-semibold">Personal collections</h2>
        <dl class="mt-3 space-y-3 text-sm">
          <div>
            <dt>Scheduled viewing completion</dt>
            <dd>{percentage(data.scheduled.completed, data.scheduled.total)} · {data.scheduled.completed} of {data.scheduled.total} due videos</dd>
          </div>
          <div>
            <dt>Watch Later completion</dt>
            <dd>{percentage(data.watchLater.completed, data.watchLater.total)} · {data.watchLater.completed} of {data.watchLater.total} saved videos</dd>
          </div>
        </dl>
      </section>
    </div>
  {/if}
</div>

{#snippet stat(label: string, value: string, detail: string)}
  <div class="rounded-box bg-base-200 p-4">
    <dt class="text-sm text-base-content/70">{label}</dt>
    <dd class="my-1 text-xl font-bold tabular-nums">{value}</dd>
    <dd class="text-xs text-base-content/70">{detail}</dd>
  </div>
{/snippet}

{#snippet rankings(title: string, rows: Ranking[], link?: string, description?: string)}
  <section class="min-w-0 rounded-box bg-base-200 p-4 sm:p-5">
    <h2 class="text-lg font-semibold">{title}</h2>
    {#if description}<p class="text-xs text-base-content/70">{description}</p>{/if}
    {#if rows.length}
      <ol class="mt-3 divide-y divide-base-content/10 text-sm">
        {#each rows as row (row.id)}
          <li class="flex items-baseline justify-between gap-3 py-2">
            {#if link}
              <a href={link + encodeURIComponent(row.id)} class="link link-hover min-w-0 break-words">{row.name}</a>
            {:else}
              <span class="min-w-0 break-words">{row.name}</span>
            {/if}
            <span class="shrink-0 tabular-nums text-base-content/70">{time(row.watchedMs)}</span>
          </li>
        {/each}
      </ol>
    {:else}
      <p class="mt-3 text-sm text-base-content/70">No entries in this period.</p>
    {/if}
  </section>
{/snippet}
