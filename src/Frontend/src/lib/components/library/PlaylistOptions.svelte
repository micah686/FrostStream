<script lang="ts">
  import PlaylistBadge from './PlaylistBadge.svelte';
  import RuleFields from './RuleFields.svelte';
  import {
    personalLibrary, playlistColors, playlistIcons, playlistPreferences, updatePlaylist, type Matcher, type SmartPlaylistRule
  } from '#lib/personalLibrary.svelte.js';

  let { id }: { id: string } = $props();
  const current = $derived(playlistPreferences(id));
  let icon = $state<keyof typeof playlistIcons>('list');
  let color = $state<keyof typeof playlistColors>('default');
  let smart = $state(false);
  let mode = $state<SmartPlaylistRule['mode']>('all');
  let conditions = $state<Matcher[]>([{ field: 'title', text: '' }]);
  const valid = $derived(!smart || conditions.length > 0 && conditions.every((condition) => condition.text.trim()));
  let busy = $state(false);
  let error = $state('');
  let notice = $state('');

  $effect(() => {
    icon = current?.icon ?? 'list';
    color = current?.color ?? 'default';
    smart = Boolean(current?.smart);
    mode = current?.smart?.mode ?? 'all';
    conditions = current?.smart?.conditions.map((condition) => ({ ...condition })) ?? [{ field: 'title', text: '' }];
  });

  async function save(event: SubmitEvent) {
    event.preventDefault();
    if (busy || !valid) return;
    busy = true;
    error = '';
    notice = '';
    try {
      await updatePlaylist(id, {
        icon, color,
        smart: smart ? { mode, conditions: conditions.map(({ field, text }) => ({ field, text: text.trim() })) } : null
      });
      notice = 'Playlist options saved.';
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not save playlist options.';
    } finally {
      busy = false;
    }
  }
</script>

<form class="space-y-3" onsubmit={save}>
  <h2 class="flex items-center gap-2 font-semibold"><PlaylistBadge {id} /> Playlist options</h2>
  <fieldset class="space-y-3" disabled={busy || !personalLibrary.ready}>
    <div class="flex flex-wrap gap-3">
      <label class="block text-sm">Icon
        <select class="select block" bind:value={icon}>
          {#each Object.entries(playlistIcons) as [key, label]}<option value={key}>{label}</option>{/each}
        </select>
      </label>
      <label class="block text-sm">Color
        <select class="select block" bind:value={color}>
          {#each Object.entries(playlistColors) as [key, label]}<option value={key}>{label}</option>{/each}
        </select>
      </label>
    </div>
    <label class="flex items-center gap-2 text-sm">
      <input type="checkbox" class="checkbox checkbox-sm" bind:checked={smart} /> Populate automatically
    </label>
    {#if smart}
      <label class="block text-sm">Match
        <select class="select block" bind:value={mode}>
          <option value="all">All conditions</option>
          <option value="any">Any condition</option>
        </select>
      </label>
      {#each conditions as condition, index}
        <div class="flex flex-wrap items-end gap-2">
          <RuleFields bind:field={condition.field} bind:text={condition.text} />
          <button type="button" class="btn btn-sm" disabled={conditions.length === 1}
            onclick={() => conditions = conditions.filter((_, item) => item !== index)}>Remove condition</button>
        </div>
      {/each}
      <button type="button" class="btn btn-sm" disabled={conditions.length >= 10}
        onclick={() => conditions = [...conditions, { field: 'title', text: '' }]}>Add condition</button>
      <p class="text-sm text-base-content/65">Matching videos appear automatically. Saved manual entries are available again when you turn this off.</p>
    {/if}
    <button type="submit" class="btn btn-primary btn-sm" disabled={!valid}>Save options</button>
  </fieldset>
  {#if error || personalLibrary.error}<p class="text-sm text-error" role="alert">{error || personalLibrary.error}</p>{/if}
  <p class="text-sm" role="status">{notice}</p>
</form>
