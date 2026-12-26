<script lang="ts">
  import { page } from '$app/state';
  import { getBackupHealth, type BackupHealth } from '#lib/api/backups.js';
  import { listSchedules } from '#lib/api/schedules.js';
  import { formatBytes } from '#lib/media.js';
  import { onMount } from 'svelte';
  import { getJson } from '#lib/api/http.js';
  import { listWorkers, type WorkerInfo } from '#lib/api/workers.js';
  import { listStorage } from '#lib/api/storage.js';
  import { getGlobalStatistics } from '#lib/api/statistics.js';

  type Line = {time:string; level:string; category:string; message:string};
  type Snapshot = {status:string; checks:{name:string;status:string}[]; logs:Line[]};
  type Updates = {installed:string; comparable:boolean; releases:{tag:string; notes:string; newer:boolean}[]};
  let snapshot = $state<Snapshot>();
  let workers = $state<WorkerInfo[]>();
  let storage = $state('');
  let backup = $state<BackupHealth>();
  let schedules = $state('');
  let inventory = $state('');
  let checked = $state(0);
  let refreshing = $state(false);
  let paused = $state(false);
  let lines = $state<Line[]>([]);
  let level = $state('');
  let query = $state('');
  let updates = $state<Updates>();
  let checking = $state(false);
  let error = $state('');
  const filtered = $derived(lines.filter(l => (!level || level === l.level) &&
    (l.category+' '+l.message).toLowerCase().includes(query.toLowerCase())));

  async function refresh(manual = false) {
    if (refreshing) return;
    refreshing = true;
    if (!page.data.lite && (manual || !checked)) {
      void getBackupHealth().then(result => { backup = result; }).catch(() => { backup = undefined; });
    }
    const [system, pool, stores, stats, tasks] = await Promise.allSettled([
      getJson<Snapshot>('/api/admin/system/diagnostics'), listWorkers(), listStorage(), getGlobalStatistics(), listSchedules()
    ]);
    snapshot = system.status === 'fulfilled' ? system.value : undefined;
    if (!paused && snapshot) lines = snapshot.logs;
    workers = pool.status === 'fulfilled' ? pool.value : undefined;
    storage = stores.status === 'fulfilled' ? stores.value.length+' configured' : 'Unavailable';
    inventory = stats.status === 'fulfilled' ? stats.value.inventory.totalMedia+' videos' : 'Unavailable';
    schedules = tasks.status === 'fulfilled' ? tasks.value.filter(t => t.enabled).length+' enabled' : 'Unavailable';
    checked = Date.now();
    refreshing = false;
  }

  async function check() {
    checking = true;
    error = '';
    try { updates = await getJson<Updates>('/api/admin/system/releases'); }
    catch { error = 'Release check failed. Check GitHub connectivity and access limits.'; }
    finally { checking = false; }
  }

  onMount(() => {
    void refresh();
    const timer = setInterval(() => { if (!document.hidden) void refresh(); }, 15000);
    return () => clearInterval(timer);
  });
</script>

<h1 class="text-2xl font-bold">System overview</h1>
<section class="my-6">
  <div class="flex items-center gap-3">
    <h2 class="text-lg font-semibold">Cluster health</h2>
    <button class="btn btn-sm" disabled={refreshing} onclick={() => refresh(true)}>Refresh</button>
    {#if checked}<small>{new Date(checked).toLocaleTimeString()}</small>{/if}
  </div>
  {#if checked}
    <div class="grid gap-3 sm:grid-cols-2 mt-3">
      <div class="rounded-box bg-base-200 p-4 space-y-1">
        <strong>Application · {snapshot?.status ?? 'Unavailable'}</strong>
        {#each snapshot?.checks ?? [] as check}<p>{check.name} · {check.status}</p>{/each}
        <p><a class="link" href="/admin/schedules">Schedules</a> · {schedules}</p>
        {#if !page.data.lite}
          <p><a class="link" href="/admin/backups">Backup repository</a> · {backup ? backup.healthy ? 'Healthy' : 'Degraded' : 'Unavailable'}</p>
          {#if backup}
            <p class="text-sm">{formatBytes(backup.repositoryFreeBytes)} free · {new Date(backup.observedAt).toLocaleString()}</p>
            {#each backup.problems as problem}<p class="text-warning">{problem}</p>{/each}
          {/if}
        {/if}
        <p>Inventory · {inventory}</p>
        <p><a class="link" href="/admin/storage">Storage profiles</a> · {storage}</p>
      </div>
      <div class="rounded-box bg-base-200 p-4 space-y-1">
        <a class="link font-semibold" href="/admin/workers">Workers</a>
        {#each workers ?? [] as worker}
          <p>{worker.name} · {checked - Date.parse(worker.lastOnline) <= 45000 ? 'Online' : 'Offline'} · {worker.activeJobs}/{worker.maxActiveJobs} jobs</p>
        {:else}<p>{workers ? 'None registered' : 'Unavailable'}</p>{/each}
      </div>
    </div>
  {/if}
</section>
<section class="border-y border-base-300 py-5 space-y-3">
  <h2 class="text-lg font-semibold">FrostStream releases</h2>
  <button class="btn btn-primary btn-sm" disabled={checking} onclick={check}>{checking ? 'Checking…' : 'Check GitHub for updates'}</button>
  {#if error}<p role="alert">{error}</p>{/if}
  {#if updates}
    {@const newer = updates.releases.filter(r => r.newer)}
    <p>Installed {updates.installed ?? 'unknown'} · { !updates.comparable ? 'Version comparison unavailable' :
      !updates.releases.length ? 'No stable releases found' : newer.length ? newer.length+' newer releases' : 'Up to date'}</p>
    {#each updates.releases as release}
      <details open={release.newer}>
        <summary class="cursor-pointer font-semibold">{release.tag}{release.newer ? ' · New' : ''}</summary>
        <p class="whitespace-pre-wrap text-sm wrap-anywhere py-2">{release.notes || 'No release notes.'}</p>
      </details>
    {/each}
  {/if}
</section>
<section class="my-6 space-y-3">
  <h2 class="text-lg font-semibold">Application logs</h2>
  <p class="text-sm">Latest 300 entries from this API process. Structured arguments are omitted.</p>
  <div class="flex flex-wrap gap-2">
    <input class="input input-sm" aria-label="Filter logs" placeholder="Filter by category or message" bind:value={query}/>
    <select class="select select-sm w-auto" aria-label="Log level" bind:value={level}>
      <option value="">All levels</option>
      {#each ['Information','Warning','Error','Critical'] as name}<option>{name}</option>{/each}
    </select>
    <button class="btn btn-sm" onclick={() => { paused = !paused; if (!paused) void refresh(); }}>{paused ? 'Resume' : 'Pause'}</button>
  </div>
  <div class="max-h-96 overflow-auto rounded-box bg-neutral text-neutral-content p-3 font-mono text-xs">
    {#each filtered as line}
      <p class="wrap-anywhere py-1">{new Date(line.time).toLocaleString()} [{line.level}] {line.category} · {line.message}</p>
    {:else}No matching entries.{/each}
  </div>
</section>
