<script lang="ts">
  import type { CaptionTrack } from '#lib/api/captions.js';
  import { formatDuration } from '#lib/media.js';

  let { tracks, seek }: { tracks: CaptionTrack[]; seek: (seconds: number) => void } = $props();
  let selection = $state('');
  let cues = $state<{ start: number; text: string }[]>([]);
  let loading = $state(false);
  let status = $state('');
  const track = $derived(tracks.find((item) => item.url === selection) ?? tracks[0]);
  const transcript = $derived(cues.map((cue) => `[${formatDuration(Math.floor(cue.start)) ?? '0:00'}] ${cue.text}`).join('\n'));

  $effect(() => {
    const current = track;
    if (!current) return;
    const request = new AbortController();
    cues = [];
    status = '';
    loading = true;
    void load(current.url, request.signal);
    return () => request.abort();
  });

  async function load(url: string, signal: AbortSignal) {
    try {
      const response = await fetch(url, { signal });
      if (!response.ok) throw new Error();
      const vtt = await response.text();
      if (signal.aborted) return;
      const parser = new DOMParser();
      cues = vtt.replace(/\r\n?/g, '\n').split(/\n[\t ]*\n/).flatMap((block) => {
        const lines = block.split('\n');
        if (/^(NOTE|STYLE|REGION)(\s|$)/.test(lines[0])) return [];
        const index = lines.findIndex((line) => /^\s*(?:\d+:)?\d{2}:\d{2}\.\d{3}\s+-->/.test(line));
        if (index < 0) return [];
        const timestamp = lines[index].trim().split(/\s+/)[0];
        const start = timestamp.split(':').reduce((seconds, part) => seconds * 60 + Number(part), 0);
        const markup = lines.slice(index + 1).join('\n').replace(/<[^>]*>/g, '');
        const text = parser.parseFromString(markup, 'text/html').body.textContent?.trim();
        return text ? [{ start, text }] : [];
      });
      if (!cues.length) status = 'This caption track has no transcript cues.';
    } catch {
      if (!signal.aborted) status = 'Could not load the transcript.';
    } finally {
      if (!signal.aborted) loading = false;
    }
  }

  async function copy() {
    try {
      await navigator.clipboard.writeText(transcript);
      status = 'Transcript copied.';
    } catch {
      status = 'Could not copy the transcript.';
    }
  }

  function download() {
    const url = URL.createObjectURL(new Blob([transcript], { type: 'text/plain;charset=utf-8' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = `transcript-${track.languageCode.replace(/[^a-z0-9-]/gi, '_')}.txt`;
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }
</script>

<section class="mt-3 rounded-box border border-base-300 p-4" aria-label="Transcript">
  <div class="flex flex-wrap items-center gap-2">
    <select class="select select-sm" aria-label="Transcript track" value={track.url}
      onchange={(event) => selection = event.currentTarget.value}>
      {#each tracks as item (item.url)}
        <option value={item.url}>
          {item.name || item.languageCode}{item.captionType === 'automatic_captions' ? ' (auto)' : ''}
        </option>
      {/each}
    </select>
    <button class="btn btn-sm" onclick={copy} disabled={!cues.length}>Copy transcript</button>
    <button class="btn btn-sm" onclick={download} disabled={!cues.length}>Download transcript</button>
  </div>
  {#if loading}<p class="mt-3 text-sm" role="status">Loading transcript…</p>{/if}
  {#if status}<p class="mt-3 text-sm" role="status">{status}</p>{/if}
  {#if cues.length}
    <ol class="mt-3 max-h-80 space-y-2 overflow-auto">
      {#each cues as cue}
        <li class="flex items-start gap-3 text-sm">
          <button class="btn btn-xs tabular-nums" onclick={() => seek(cue.start)}>{formatDuration(Math.floor(cue.start)) ?? '0:00'}</button>
          <span class="whitespace-pre-line">{cue.text}</span>
        </li>
      {/each}
    </ol>
  {/if}
</section>
