<script lang="ts">
  import { newLibraryEntryId, personalLibrary } from '#lib/personalLibrary.svelte.js';

  let { mediaGuid, title }: { mediaGuid: string; title: string } = $props();
  let open = $state(false);
  let when = $state('');
  let busy = $state(false);
  let message = $state('');
  let failed = $state(false);

  async function save(event: SubmitEvent) {
    event.preventDefault();
    const scheduledFor = Math.floor(new Date(when).getTime() / 1000);
    if (!Number.isFinite(scheduledFor) || scheduledFor * 1000 <= Date.now()) {
      failed = true;
      message = 'Choose a future date and time.';
      return;
    }

    busy = true;
    message = '';
    try {
      await personalLibrary.change([{
        entry: { kind: 'schedule', id: newLibraryEntryId(), mediaGuid, name: title.slice(0, 120), scheduledFor }
      }]);
      failed = false;
      message = 'Added to your Pulse viewing schedule.';
      open = false;
      when = '';
    } catch {
      failed = true;
      message = 'Could not schedule this video. Try again.';
    } finally {
      busy = false;
    }
  }
</script>

<div>
  <button type="button" class="btn btn-sm btn-neutral" aria-expanded={open} onclick={() => open = !open}>
    Schedule viewing
  </button>
  {#if open}
    <form onsubmit={save} class="mt-2 flex flex-wrap items-end gap-2">
      <label class="flex flex-col gap-1 text-sm">
        Local date and time
        <input type="datetime-local" class="input input-sm" bind:value={when} required />
      </label>
      <button type="submit" class="btn btn-sm btn-primary" disabled={busy}>Schedule</button>
    </form>
  {/if}
  {#if message}<p class={failed ? 'mt-2 text-sm text-error' : 'mt-2 text-sm'} role="status">{message}</p>{/if}
</div>
