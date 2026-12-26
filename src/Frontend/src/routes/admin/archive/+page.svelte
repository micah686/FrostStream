<script lang="ts">
  import { onMount } from 'svelte';

  type Item = { title: string; url: string; seconds: number | null };
  type Result = { files: string[]; records: Record<string,string>; sources: string[]; used: number; sample: number; matches: Item[] };
  const gib = 1024 ** 3;
  const defaults = () => ({
    required: '', excluded: '', kind: '', minimum: undefined as number | undefined,
    maximum: undefined as number | undefined, from: '', until: '', days: [] as number[], adaptive: false
  });
  let rule = $state(defaults());
  let time = $state('12:00');
  let source = $state('');
  let records = $state<Record<string,string>>({});
  let sources = $state<string[]>([]);
  let busy = $state(false);
  let message = $state('');
  let preview = $state<Result>();
  let used = $state(0);
  let limit = $state(0);
  let pause = $state(true);
  let media = $state('');
  let language = $state('en');
  let days = $state(30);
  const keys = (prefix: string) => Object.keys(records).filter(key => key.startsWith(prefix)).map(key => key.slice(prefix.length));
  const guid = $derived((media.trim().split('/').pop()?.split('?')[0] ?? '').toLowerCase()
    .replace(/^([a-f0-9]{8})([a-f0-9]{4})([a-f0-9]{4})([a-f0-9]{4})([a-f0-9]{12})$/, '$1-$2-$3-$4-$5'));
  const policy = $derived(JSON.parse(records['media:' + guid] ?? '{}'));

  function select(value: string) {
    source = value;
    const saved = JSON.parse(records['rule:' + value.trim()] ?? '{}');
    rule = { ...defaults(), ...saved, days: saved.days ?? [] };
    time = new Date((saved.minute ?? 720) * 60000).toISOString().slice(11,16);
    preview = undefined;
  }

  async function call(action: string, key = ''): Promise<Result> {
    const [h,m] = time.split(':').map(Number);
    const response = await fetch('/api/archive', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ action, key, language, days: action === 'retain' ? days : 0,
        limitBytes: Math.round(limit * gib), pause,
        rule: ['save','preview','fetch'].includes(action) ? { ...rule, minute: h*60+m,
          from: rule.from || null, until: rule.until || null } : null })
    });
    const data = await response.json().catch(() => null);
    if (!response.ok) throw new Error(data?.error ?? 'Request failed (' + response.status + ')');
    return data;
  }

  async function run(action: string, key = '') {
    busy = true;
    message = '';
    preview = undefined;
    try {
      if (action === 'preview' || action === 'fetch') {
        preview = await call(action, key);
        return;
      }
      if (action === 'retain' && days > 0) {
        const { files } = await call('files', key);
        if (!confirm('Schedule permanent deletion of all copies of ' + key + ' in ' + days +
          ' days? Current files (' + files.length + ')\n' + files.join('\n'))) return;
      }
      if (action !== 'list') await call(action, key);
      const result = await call('list');
      records = result.records;
      sources = result.sources;
      used = result.used;
      const quota = JSON.parse(records.quota ?? '{}');
      limit = (quota.limitBytes ?? 0) / gib;
      pause = quota.pause ?? true;
      if (action !== 'list') message = action === 'subtitles' ? 'Subtitle added.' : 'Changes saved.';
    } catch (e) {
      message = e instanceof Error ? e.message : 'Request failed.';
    } finally { busy = false; }
  }
  onMount(() => { void run('list'); });
</script>

<svelte:head><title>Archive rules · FrostStream</title></svelte:head>
<h2 class="text-xl font-bold">Archive rules</h2>
<p class="my-3">These settings apply library-wide. Choose a monitored creator or enter a playlist URL. Rules filter future scans and playlist downloads. They do not start a scan.</p>
<div role="status" class="sticky top-0 z-10 bg-base-100">{busy ? 'Working…' : message}</div>
<fieldset disabled={busy} class="space-y-5 max-w-4xl">
  <section oninput={() => preview = undefined}>
    <h3>Source rule</h3>
    <label>Channel or playlist URL
      <input type="url" class="input w-full" list="sources" bind:value={source} onchange={e => { if (records['rule:'+e.currentTarget.value.trim()]) select(e.currentTarget.value); }} />
    </label>
    <datalist id="sources">{#each new Set([...sources,...keys('rule:')]) as url}<option value={url}></option>{/each}</datalist>
    {#each keys('rule:') as url}<button class="link text-left break-all" onclick={() => select(url)}>{url}</button>{/each}
    <div class="grid sm:grid-cols-2 gap-3">
      <label>Require all phrases · one per line<textarea class="textarea w-full" bind:value={rule.required}></textarea></label>
      <label>Exclude any phrase · one per line<textarea class="textarea w-full" bind:value={rule.excluded}></textarea></label>
      <label>Minimum seconds<input class="input" type="number" min="0" bind:value={rule.minimum}/></label>
      <label>Maximum seconds<input class="input" type="number" min="0" bind:value={rule.maximum}/></label>
      <label>Published from<input class="input" type="date" bind:value={rule.from}/></label>
      <label>Through<input class="input" type="date" bind:value={rule.until}/></label>
      <label>Media type<select class="select" bind:value={rule.kind}>
        <option value="">All types</option><option value="video">Video</option><option value="short">Shorts URL</option>
        <option value="live">Live or upcoming</option><option value="replay">Stream replay</option>
      </select></label>
    </div>
    <p>Items missing a required date or duration are skipped.</p>
    <h3>Additional creator checks</h3>
    <div class="flex flex-wrap gap-3 items-center">
      {#each ['Sun','Mon','Tue','Wed','Thu','Fri','Sat'] as day,i}
        <label><input type="checkbox" bind:group={rule.days} value={i}/> {day}</label>
      {/each}
      <label>UTC <input class="input w-32" type="time" bind:value={time}/></label>
    </div>
    <p>Runs at the next refresh tick. Keep monitoring enabled.</p>
    <label><input type="checkbox" bind:checked={rule.adaptive}/> Adapt interval to discoveries over seven days. Double it for none and halve it for seven or more.</label>
    <div class="flex gap-2 flex-wrap">
      <button class="btn" onclick={() => run('preview',source)}>Preview recent scans</button>
      <button class="btn" onclick={() => run('fetch',source)}>Preview from provider</button>
      <button class="btn btn-primary" disabled={!source || !time} onclick={() => run('save',source)}>Save and enable</button>
      {#if records['rule:'+source.trim()]}<button class="btn" onclick={() => run('disable',source)}>Disable rule</button>{/if}
    </div>
    {#if preview}
      <p>{preview.matches.length} matches among {preview.sample} sampled entries · {Math.round(preview.matches.reduce((n,x) => n+(x.seconds ?? 0),0)/60)} known minutes before deduplication.</p>
      <p>Recent scans sample up to 500 items. Provider previews fetch up to 100 entries without downloading media.</p>
      <ul class="max-h-60 overflow-auto">{#each preview.matches as item}<li>{item.title || item.url}</li>{/each}</ul>
    {/if}
  </section>
  <section>
    <h3>Download capacity</h3>
    <p>Estimated library usage {(used/gib).toFixed(2)} GiB from linked download sizes. Excludes untracked files and renditions.</p>
    {#if records.quota && used >= JSON.parse(records.quota).limitBytes * 0.9}<p class="alert alert-warning">{used >= JSON.parse(records.quota).limitBytes ? 'Configured threshold reached.' : 'Approaching the configured threshold (90% or more).'}</p>{/if}
    <label>Limit in GiB · warning at 90% · zero disables<input class="input" type="number" min="0" step="0.01" bind:value={limit}/></label>
    <label><input type="checkbox" bind:checked={pause}/> Pause creator and playlist downloads at threshold</label>
    <button class="btn" onclick={() => run('quota')}>Save threshold</button>
  </section>
  <section>
    <h3>Media protection and retention</h3>
    <label>Watch URL or media GUID<input class="input w-full" bind:value={media}/></label>
    {#each keys('media:') as id}
      {@const row = JSON.parse(records['media:'+id])}
      <button class="link text-left" onclick={() => media = id}>{id} {row.protected ? 'Protected' : ''} {row.expires ? new Date(row.expires*1000).toLocaleString() : ''}</button>
    {/each}
    <p>Retention deletes all copies after the selected period from today. Protected items are skipped at the hourly check. An expired item becomes eligible when unprotected.</p>
    <div class="flex gap-2 flex-wrap">
      <button class="btn" disabled={!guid} onclick={() => run(policy.protected ? 'unprotect' : 'protect',guid)}>{policy.protected ? 'Unprotect' : 'Protect'}</button>
      <label>Days · zero cancels <input class="input w-24" type="number" min="0" bind:value={days}/></label>
      <button class="btn" disabled={!guid || days == null} onclick={() => run('retain',guid)}>{days ? 'Review deletion' : 'Cancel retention'}</button>
    </div>
    <h3>Missing subtitles</h3>
    <div class="flex gap-2 flex-wrap">
      <label>Language code <input class="input w-24" bind:value={language}/></label>
      <button class="btn" disabled={!guid} onclick={() => run('subtitles',guid)}>Fetch VTT for selected media</button>
    </div>
  </section>
  <section>
    <h3>Removed media</h3>
    <p>Clearing allows future downloads. It does not restore files.</p>
    {#each keys('removed:') as id}
      <div class="flex items-center gap-2"><button class="btn btn-sm" onclick={() => run('clear',id)}>Clear</button><span class="break-all">{JSON.parse(records['removed:'+id]).join(' · ')}</span></div>
    {:else}<p>No suppressed items.</p>{/each}
    {#if keys('removed:').length}<button class="btn" onclick={() => { if(confirm('Clear all removal records?')) void run('clear','*'); }}>Clear all</button>{/if}
  </section>
</fieldset>
<style>
  section { display:flex; flex-direction:column; align-items:stretch; gap:1rem; padding:1.25rem; border:1px solid var(--color-base-300); border-radius:1rem; }
  h3 { font-weight:650; }
  label { font-size:.9rem; }
  .grid label { display:grid; gap:.35rem; }
  section > button { align-self:flex-start; }
</style>
