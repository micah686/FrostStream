<script lang="ts">
  import Modal from '#lib/components/ui/Modal.svelte';
  import { parseTimestamp, saveVideo, timestamp, type QueueItem } from '#lib/viewing.svelte.js';

  let {
    open = $bindable(false), item, seconds, duration = null, id, initialName = '', onSaved
  }: {
    open: boolean;
    item: QueueItem & { creator: string };
    seconds: number;
    duration?: number | null;
    id?: string;
    initialName?: string;
    onSaved?: () => void;
  } = $props();

  let name = $state('');
  let position = $state('');
  let error = $state('');
  let saving = $state(false);

  $effect(() => {
    if (open) {
      name = initialName;
      position = timestamp(seconds);
      error = '';
    }
  });

  async function submit(event: SubmitEvent) {
    event.preventDefault();
    const time = parseTimestamp(position);
    if (time === null || (duration != null && time > duration)) {
      error = 'Enter a timestamp within the video.';
      return;
    }
    if (!name.trim() || saving) return;
    saving = true;
    error = '';
    try {
      await saveVideo('bookmark', item, time, name.trim(), id);
      open = false;
      onSaved?.();
    } catch {
      error = 'Could not save the bookmark.';
    } finally {
      saving = false;
    }
  }
</script>

<Modal bind:open title={id ? 'Edit bookmark' : 'Add bookmark'}>
  <form class="space-y-3" onsubmit={submit}>
    <label class="block text-sm">Name
      <input class="input w-full" bind:value={name} maxlength="120" required />
    </label>
    <label class="block text-sm">Timestamp
      <input class="input w-full" bind:value={position} placeholder="0:00" required />
    </label>
    {#if error}<p role="alert" class="text-sm text-error">{error}</p>{/if}
    <button class="btn btn-primary btn-sm" disabled={saving || !name.trim()}>Save bookmark</button>
  </form>
</Modal>
