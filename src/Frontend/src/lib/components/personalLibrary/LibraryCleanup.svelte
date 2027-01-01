<script lang="ts">
  import RuleInput from './RuleInput.svelte';
  import { markWatched, type MediaCard } from '#lib/api/watchState.js';
  import { matchesRule, matchingCatalog, personalFilter, personalLibrary, type RuleField } from '#lib/personalLibrary.svelte.js';

  type Action = 'watched' | 'dismiss' | 'restore';
  const actionLabels: Record<Action, string> = { watched: 'Mark watched', dismiss: 'Dismiss', restore: 'Restore' };
  let action = $state<Action>('watched');
  let field = $state<RuleField>('title');
  let pattern = $state('');
  let preview = $state<{ action: Action; cards: MediaCard[]; more: boolean } | null>(null);
  let busy = $state(false);
  let error = $state('');
  let status = $state('');

  $effect(() => {
    // Changing the criteria invalidates the previous confirmation.
    void action;
    void field;
    void pattern;
    preview = null;
  });

  function videoCount(count: number) {
    return `${count} ${count === 1 ? 'video' : 'videos'}`;
  }

  async function findMatches() {
    busy = true;
    error = '';
    status = '';
    preview = null;
    const selectedAction = action;
    const rule = { field, pattern };
    try {
      const dismissed = new Set(personalLibrary.entries.filter((entry) => entry.kind === 'dismiss').map((entry) => entry.id));
      const visible = personalFilter();
      const cards = await matchingCatalog((card) => {
        const eligible = selectedAction === 'restore' ? dismissed.has(card.mediaGuid) : visible(card);
        return eligible && (!rule.pattern.trim() || matchesRule(card, rule));
      }, 'added_at:desc', 101);
      preview = { action: selectedAction, cards: cards.slice(0, 100), more: cards.length > 100 };
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not preview matching videos.';
    } finally {
      busy = false;
    }
  }

  async function apply() {
    const selection = preview;
    if (!selection?.cards.length) return;
    busy = true;
    error = '';
    status = '';
    preview = null;
    try {
      if (selection.action === 'watched') {
        const failed: MediaCard[] = [];
        for (let index = 0; index < selection.cards.length; index += 8) {
          const batch = selection.cards.slice(index, index + 8);
          const results = await Promise.allSettled(batch.map((card) => markWatched(card.mediaGuid)));
          failed.push(...batch.filter((_, item) => results[item].status === 'rejected'));
        }
        status = `Marked ${videoCount(selection.cards.length - failed.length)} watched.`;
        if (failed.length) {
          error = `${failed.length} videos could not be marked watched. Retry the remaining selection.`;
          preview = { action: selection.action, cards: failed, more: false };
        }
      } else {
        await personalLibrary.change(selection.cards.map((card) => ({
          entry: { kind: 'dismiss', id: card.mediaGuid }, remove: selection.action === 'restore'
        })));
        status = `${selection.action === 'restore' ? 'Restored' : 'Dismissed'} ${videoCount(selection.cards.length)}.`;
      }
    } catch (err) {
      preview = selection;
      error = err instanceof Error ? err.message : 'Could not update the selected videos.';
    } finally {
      busy = false;
    }
  }
</script>

<section class="mt-6 space-y-4" aria-label="Bulk library cleanup">
  <form onsubmit={(event) => { event.preventDefault(); void findMatches(); }}>
    <fieldset class="flex flex-wrap items-end gap-3" disabled={busy}>
      <label class="grid gap-1 text-xs">
        Action
        <select class="select select-sm" bind:value={action}>
          {#each Object.entries(actionLabels) as [value, label]}<option {value}>{label}</option>{/each}
        </select>
      </label>
      <RuleInput bind:field bind:pattern />
      <button class="btn btn-sm btn-neutral">Preview matches</button>
    </fieldset>
  </form>
  <p class="text-xs text-base-content/60">Leave the match text empty to preview all eligible videos.</p>
  {#if error}<p role="alert" class="text-sm text-error">{error}</p>{/if}
  {#if status}<p role="status" class="text-sm">{status}</p>{/if}
  {#if busy}<span class="loading loading-spinner" aria-label="Working"></span>{/if}
  {#if preview}
    <p class="text-sm">
      {preview.cards.length} matching videos{preview.more ? ' shown. Refine the match to narrow the selection.' : '.'}
    </p>
    {#if preview.cards.length}
      <ul class="max-h-80 space-y-1 overflow-y-auto text-sm">
        {#each preview.cards as card (card.mediaGuid)}
          <li><a class="link link-hover" href={`/watch/${card.mediaGuid}`}>{card.title}</a> · {card.account.accountName}</li>
        {/each}
      </ul>
      <button class="btn btn-sm btn-primary" disabled={busy} onclick={apply}>
        {actionLabels[preview.action]} {videoCount(preview.cards.length)}
      </button>
    {/if}
  {/if}
</section>
