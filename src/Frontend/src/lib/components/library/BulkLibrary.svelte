<script lang="ts">
  import { listAccounts } from '#lib/api/accounts.js';
  import { markWatched } from '#lib/api/watchState.js';
  import {
    channelTags, effectiveTags, matches, mergeTags, scanLibrary, updateTags, updateVideo, videoPreferences,
    type Matcher
  } from '#lib/personalLibrary.svelte.js';
  import RuleFields from './RuleFields.svelte';

  type Action = 'watched' | 'dismiss' | 'restore' | 'add-tag' | 'remove-tag';
  interface Entry { id: string; name: string; tags: string[] }

  let kind = $state<'video' | 'channel'>('video');
  let action = $state<Action>('watched');
  let field = $state<Matcher['field']>('title');
  let query = $state('');
  let tags = $state('');
  let entries = $state<Entry[]>([]);
  let selected = $state<string[]>([]);
  let signature = $state('');
  let busy = $state(false);
  let message = $state('');
  let error = $state('');
  const criteria = $derived(JSON.stringify({ kind, action, field, query }));
  const previewReady = $derived(signature === criteria);
  const tagging = $derived(action === 'add-tag' || action === 'remove-tag');

  async function preview(event: SubmitEvent) {
    event.preventDefault();
    busy = true;
    signature = '';
    error = '';
    message = '';
    const snapshot = criteria;
    try {
      if (kind === 'channel') {
        const found: Entry[] = [];
        const needle = query.trim().toLowerCase();
        let after: string | null = null;
        do {
          const page = await listAccounts({ pageSize: 100, after });
          found.push(...page.items.filter((account) => [account.accountName, account.accountHandle]
            .some((name) => name?.toLowerCase().includes(needle)))
            .map((account) => ({ id: String(account.accountId), name: account.accountName, tags: channelTags(account.accountId) })));
          after = page.hasMore ? page.nextCursor : null;
        } while (after);
        entries = found;
      } else {
        const found = await scanLibrary((media) => {
          const dismissed = videoPreferences(media.mediaGuid)?.dismissed === true;
          if (action === 'restore' && !dismissed || action === 'dismiss' && dismissed) return false;
          return !query.trim() || matches(media, { field, text: query }, field === 'tag' ? effectiveTags(media).all : []);
        });
        entries = found.map((media) => ({
          id: media.mediaGuid, name: media.title, tags: effectiveTags(media).all
        }));
      }
      selected = [];
      signature = snapshot;
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not preview matching items.';
    } finally {
      busy = false;
    }
  }

  async function apply() {
    if (!previewReady || !selected.length || busy) return;
    busy = true;
    error = '';
    message = '';
    const targets = [...selected];
    const failed = new Set<string>();
    const values = mergeTags(tags.split(','));
    try {
      for (let offset = 0; offset < targets.length; offset += 8) {
        await Promise.all(targets.slice(offset, offset + 8).map(async (id) => {
          try {
            if (action === 'watched') await markWatched(id);
            else if (action === 'dismiss' || action === 'restore') await updateVideo(id, { dismissed: action === 'dismiss' });
            else await updateTags(kind, id, values, action === 'add-tag' ? 'add' : 'remove');
          } catch {
            failed.add(id);
          }
        }));
      }
      message = `Updated ${targets.length - failed.size} of ${targets.length} selected items.`;
      if (failed.size) error = 'Some items could not be updated. They are still selected for retry.';
      const completed = new Set(targets.filter((id) => !failed.has(id)));
      entries = entries.filter((entry) => !completed.has(entry.id));
      selected = targets.filter((id) => failed.has(id));
    } finally {
      busy = false;
    }
  }
</script>

<section class="space-y-4" aria-label="Bulk library changes">
  <form class="space-y-3 rounded-box border border-base-300 p-4" onsubmit={preview}>
    <fieldset class="flex flex-wrap items-end gap-3" disabled={busy}>
      <label class="block text-sm">Items
        <select class="select block" value={kind} onchange={(event) => {
          kind = event.currentTarget.value === 'channel' ? 'channel' : 'video';
          if (kind === 'channel' && !tagging) action = 'add-tag';
        }}>
          <option value="video">Videos</option><option value="channel">Channels</option>
        </select>
      </label>
      <label class="block text-sm">Action
        <select class="select block" bind:value={action}>
          {#if kind === 'video'}
            <option value="watched">Mark watched</option>
            <option value="dismiss">Dismiss</option>
            <option value="restore">Restore dismissed</option>
          {/if}
          <option value="add-tag">Add tags</option><option value="remove-tag">Remove tags</option>
        </select>
      </label>
      {#if kind === 'video'}
        <RuleFields bind:field bind:text={query} />
      {:else}
        <label class="block text-sm">Channel name or handle
          <input class="input block" bind:value={query} />
        </label>
      {/if}
    </fieldset>
    <button class="btn btn-sm btn-primary" disabled={busy}>Preview matches</button>
  </form>

  {#if previewReady && !entries.length}
    <p role="status" class="text-sm">No items match these cleanup criteria.</p>
  {:else if previewReady}
    <div class="flex flex-wrap items-center gap-2">
      <h2 class="flex-1 font-semibold">{entries.length} matching · {selected.length} selected</h2>
      {#if entries.length}
        <button type="button" class="btn btn-sm" disabled={busy} onclick={() => selected = entries.map((item) => item.id)}>Select all</button>
        <button type="button" class="btn btn-ghost btn-sm" disabled={busy} onclick={() => selected = []}>Clear selection</button>
      {/if}
    </div>
    <ul class="max-h-96 overflow-y-auto divide-y divide-base-300">
      {#each entries as entry (entry.id)}
        <li>
          <label class="flex items-center gap-3 p-2">
            <input type="checkbox" class="checkbox checkbox-sm" value={entry.id} bind:group={selected} disabled={busy} />
            <span>{entry.name}{#if entry.tags.length}<span class="block text-xs text-base-content/65">{entry.tags.join(', ')}</span>{/if}</span>
          </label>
        </li>
      {/each}
    </ul>
    {#if entries.length}
      <div class="flex flex-wrap items-end gap-2">
        {#if tagging}
          <label class="block text-sm">Tags
            <input class="input block" bind:value={tags} placeholder="Separate tags with commas" maxlength="3100" disabled={busy} />
          </label>
        {/if}
        <button type="button" class="btn btn-primary btn-sm"
          disabled={busy || !selected.length || (tagging && !mergeTags(tags.split(',')).length)} onclick={apply}>Apply to selected</button>
      </div>
    {/if}
  {/if}
  {#if busy}<p role="status" class="text-sm">Working…</p>{/if}
  {#if error}<p role="alert" class="text-sm text-error">{error}</p>{/if}
  <p role="status" class="text-sm">{message}</p>
</section>
