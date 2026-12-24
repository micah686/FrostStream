<script lang="ts">
  import Modal from '#lib/components/ui/Modal.svelte';
  import { channelTags, mergeTags, personalLibrary, updateTags } from '#lib/personalLibrary.svelte.js';

  let { accountId }: { accountId: number } = $props();
  let open = $state(false);
  let value = $state('');
  let busy = $state(false);
  let error = $state('');

  async function save(event: SubmitEvent) {
    event.preventDefault();
    busy = true;
    error = '';
    try {
      await updateTags('channel', String(accountId), mergeTags(value.split(',')), 'replace');
      open = false;
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not save channel tags.';
    } finally {
      busy = false;
    }
  }
</script>

<div class="flex flex-wrap items-center gap-2">
  {#each channelTags(accountId) as tag}
    <span class="badge badge-sm">{tag}</span>
  {/each}
  <button type="button" class="btn btn-sm btn-neutral" disabled={!personalLibrary.ready}
    onclick={() => { value = channelTags(accountId).join(', '); error = ''; open = true; }}>Channel tags</button>
</div>

{#if open}
  <Modal bind:open title="Channel tags">
    <form class="space-y-3" onsubmit={save}>
      <label class="block text-sm">Tags inherited by this channel’s videos
        <input class="input w-full" bind:value placeholder="Separate tags with commas" maxlength="3100" />
      </label>
      {#if error}<p role="alert" class="text-error text-sm">{error}</p>{/if}
      <button class="btn btn-primary btn-sm" disabled={busy}>Save tags</button>
    </form>
  </Modal>
{/if}
