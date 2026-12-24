<script lang="ts">
  import type { CaptionTrack } from '#lib/api/captions.js';
  import { timestamp } from '#lib/viewing.svelte.js';

  let { tracks, onSeek }: { tracks: CaptionTrack[]; onSeek: (seconds: number) => void } = $props();

  interface Cue {
    start: number;
    text: string;
  }

  let selected = $state('');
  let cues = $state<Cue[]>([]);
  let loading = $state(false);
  let error = $state('');
  let feedback = $state('');
  const trackUrl = $derived(tracks.find((track) => track.url === selected)?.url ?? tracks[0]?.url ?? '');
  const transcript = $derived(cues.map((cue) => `[${timestamp(cue.start)}] ${cue.text}`).join('\n'));

  function cueSeconds(value: string): number {
    return value.split(':').reduce((total, part) => total * 60 + Number(part), 0);
  }

  function parseVtt(source: string): Cue[] {
    const entities: Record<string, string> = {
      amp: '&', lt: '<', gt: '>', nbsp: ' ', lrm: '\u200e', rlm: '\u200f'
    };
    return source.replace(/^\uFEFF/, '').replace(/\r\n?/g, '\n').split(/\n[ \t]*\n/).flatMap((block) => {
      if (/^(WEBVTT|NOTE|STYLE|REGION)(?:\s|$)/.test(block)) return [];
      const lines = block.trim().split('\n');
      const timing = lines.findIndex((line) => /^(?:\d+:)?\d{2}:\d{2}\.\d{3}\s+-->\s+/.test(line));
      if (timing < 0) return [];
      const start = cueSeconds(lines[timing].split(/\s+/)[0]);
      const text = lines.slice(timing + 1).join('\n').replace(/<[^>]*>/g, '')
        .replace(/&(amp|lt|gt|nbsp|lrm|rlm);/g, (_, entity: string) => entities[entity]).trim();
      return text ? [{ start, text }] : [];
    });
  }

  $effect(() => {
    const url = trackUrl;
    const controller = new AbortController();
    cues = [];
    error = '';
    feedback = '';
    loading = Boolean(url);
    if (url) {
      void fetch(url, { signal: controller.signal }).then(async (response) => {
        if (!response.ok) throw new Error('Caption fetch failed');
        const parsed = parseVtt(await response.text());
        if (!controller.signal.aborted) cues = parsed;
      }).catch(() => {
        if (!controller.signal.aborted) error = 'Could not load the transcript.';
      }).finally(() => {
        if (!controller.signal.aborted) loading = false;
      });
    }
    return () => controller.abort();
  });

  async function copy() {
    try {
      await navigator.clipboard.writeText(transcript);
      feedback = 'Transcript copied';
    } catch {
      feedback = 'Could not copy the transcript. You can download it below.';
    }
  }

  function download() {
    const url = URL.createObjectURL(new Blob([transcript], { type: 'text/plain;charset=utf-8' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = 'transcript.txt';
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }
</script>

<section class="space-y-3" aria-label="Transcript">
  {#if tracks.length}
    <label class="block text-sm">Caption track
      <select class="select select-sm w-full" value={trackUrl}
        onchange={(event) => selected = event.currentTarget.value}>
        {#each tracks as track}
          <option value={track.url}>
            {track.name || track.languageCode}{track.captionType === 'automatic_captions' ? ' (auto)' : ''}
          </option>
        {/each}
      </select>
    </label>
  {/if}

  {#if loading}
    <span class="loading loading-spinner loading-sm" aria-label="Loading transcript"></span>
  {:else if error}
    <p role="alert" class="text-sm text-error">{error}</p>
  {:else if cues.length}
    <div class="flex gap-2">
      <button type="button" class="btn btn-sm btn-neutral" onclick={copy}>Copy</button>
      <button type="button" class="btn btn-sm btn-neutral" onclick={download}>Download</button>
    </div>
    <p class="text-xs" role="status">{feedback}</p>
    <ol class="max-h-[65vh] divide-y divide-base-300 overflow-y-auto">
      {#each cues as cue}
        <li>
          <button type="button" class="flex w-full gap-3 p-2 text-left text-sm hover:bg-base-200"
            onclick={() => onSeek(cue.start)}>
            <span class="shrink-0 font-mono text-primary">{timestamp(cue.start)}</span>
            <span class="whitespace-pre-line">{cue.text}</span>
          </button>
        </li>
      {/each}
    </ol>
  {:else}
    <p class="text-sm text-base-content/60">No transcript available.</p>
  {/if}
</section>
