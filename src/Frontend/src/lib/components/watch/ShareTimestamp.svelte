<script lang="ts">
  import Modal from '#lib/components/ui/Modal.svelte';
  import { parseTimestamp, timestamp } from '#lib/viewing.svelte.js';

  let { mediaGuid, position, duration }: { mediaGuid: string; position: number; duration?: number | null } = $props();
  let open = $state(false);
  let startAt = $state(true);
  let time = $state('0:00');
  let origin = $state('');
  let message = $state('');
  const seconds = $derived(parseTimestamp(time));
  const valid = $derived(!startAt || seconds !== null && (duration == null || seconds <= duration));
  const link = $derived(`${origin}/watch/${encodeURIComponent(mediaGuid)}${startAt && valid ? `?t=${seconds}` : ''}`);

  function show() {
    origin = location.origin;
    startAt = true;
    time = timestamp(position);
    message = '';
    open = true;
  }

  async function copy() {
    if (!valid) return;
    try {
      await navigator.clipboard.writeText(link);
      message = 'Link copied';
    } catch {
      message = 'Select and copy the link above.';
    }
  }
</script>

<button type="button" class="btn btn-sm btn-neutral" onclick={show}>Share</button>

<Modal bind:open title="Share video">
  <div class="space-y-3">
    <div class="flex items-center gap-3">
      <label class="flex items-center gap-2 text-sm">
        <input type="checkbox" class="checkbox checkbox-sm" bind:checked={startAt} /> Start at
      </label>
      <input class="input input-sm w-28" aria-label="Start timestamp" bind:value={time} disabled={!startAt} />
    </div>
    {#if !valid}<p class="text-sm text-error">Enter a timestamp within the video.</p>{/if}
    <input class="input w-full" aria-label="Share link" value={valid ? link : ''} readonly />
    <button type="button" class="btn btn-sm btn-primary" disabled={!valid} onclick={copy}>Copy link</button>
    <p class="text-sm" role="status">{message}</p>
  </div>
</Modal>
