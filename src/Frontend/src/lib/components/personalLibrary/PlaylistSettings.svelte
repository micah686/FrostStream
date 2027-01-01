<script lang="ts">
  import { onMount } from 'svelte';
  import RuleInput from './RuleInput.svelte';
  import { libraryEntry, personalLibrary, playlistIcons, type PlaylistIcon, type RuleField } from '#lib/personalLibrary.svelte.js';

  let { playlistId }: { playlistId: string } = $props();
  let icon = $state<PlaylistIcon>('list');
  let color = $state('#6366f1');
  let smart = $state(false);
  let field = $state<RuleField>('title');
  let pattern = $state('');
  let ready = $state(false);
  let busy = $state(false);
  let status = $state('');
  let error = $state('');

  onMount(() => {
    personalLibrary.load().then(() => {
      const settings = libraryEntry('playlist', playlistId);
      icon = settings?.icon ?? 'list';
      color = settings?.color ?? '#6366f1';
      field = settings?.field ?? 'title';
      pattern = settings?.pattern ?? '';
      smart = Boolean(settings?.field);
      ready = true;
    }).catch((err) => { error = err.message; });
  });

  async function save(event: SubmitEvent) {
    event.preventDefault();
    busy = true;
    error = '';
    status = '';
    try {
      await personalLibrary.change([{
        entry: { kind: 'playlist', id: playlistId, icon, color, field: smart ? field : null, pattern: smart ? pattern : null }
      }]);
      status = 'Playlist settings saved.';
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not save playlist settings.';
    } finally {
      busy = false;
    }
  }
</script>

<form class="my-4 space-y-3 rounded-box border border-base-300 p-4" onsubmit={save}>
  <h2 class="font-semibold">Appearance and smart rules</h2>
  <fieldset class="space-y-3" disabled={!ready || busy}>
    <div class="flex flex-wrap items-end gap-3">
      <label class="grid gap-1 text-xs">
        Icon
        <select class="select select-sm" bind:value={icon}>
          {#each Object.entries(playlistIcons) as [value, label]}<option {value}>{label}</option>{/each}
        </select>
      </label>
      <label class="grid gap-1 text-xs">
        Icon color
        <input type="color" class="h-8 w-12 cursor-pointer" bind:value={color} />
      </label>
    </div>
    <label class="flex items-center gap-2 text-sm">
      <input type="checkbox" class="checkbox checkbox-sm" bind:checked={smart} />
      Automatically include matching videos
    </label>
    {#if smart}
      <div class="flex flex-wrap items-end gap-3"><RuleInput bind:field bind:pattern required /></div>
      <p class="text-sm text-base-content/60">Matching videos play after the videos you added manually.</p>
    {/if}
    <button class="btn btn-sm btn-primary" disabled={smart && !pattern.trim()}>Save playlist settings</button>
  </fieldset>
  {#if status}<p role="status" class="text-sm">{status}</p>{/if}
  {#if error}<p role="alert" class="text-sm text-error">{error}</p>{/if}
</form>
