<script lang="ts">
  import RuleFields from './RuleFields.svelte';
  import { libraryRules, matchFields, saveRule, type LibraryRule, type Matcher } from '#lib/personalLibrary.svelte.js';

  let id = $state<string | null>(null);
  let action = $state<LibraryRule['action']>('tag');
  let field = $state<Matcher['field']>('title');
  let text = $state('');
  let tag = $state('');
  let busy = $state(false);
  let error = $state('');

  function edit(key: string | null, rule?: LibraryRule) {
    id = key;
    action = rule?.action ?? 'tag';
    field = rule?.field ?? 'title';
    text = rule?.text ?? '';
    tag = rule?.tag ?? '';
    error = '';
  }

  async function persist(key: string | null, rule: LibraryRule | null) {
    busy = true;
    error = '';
    try {
      await saveRule(key, rule);
      edit(null);
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not save this rule.';
    } finally {
      busy = false;
    }
  }
</script>

<section class="space-y-4" aria-label="Library rules">
  <form class="rounded-box border border-base-300 p-4 space-y-3" onsubmit={(event) => {
    event.preventDefault();
    void persist(id, { action, field, text: text.trim(), tag: action === 'tag' ? tag.trim() : '' });
  }}>
    <h2 class="font-semibold">{id ? 'Edit rule' : 'New rule'}</h2>
    <div class="flex flex-wrap items-end gap-3">
      <label class="block text-sm">Action
        <select class="select block" value={action} onchange={(event) => {
          action = event.currentTarget.value === 'hide' ? 'hide' : 'tag';
          if (action === 'tag' && field === 'tag') field = 'title';
        }}>
          <option value="tag">Apply tag</option>
          <option value="hide">Hide video</option>
        </select>
      </label>
      <RuleFields bind:field bind:text allowTags={action === 'hide'} />
      {#if action === 'tag'}
        <label class="block text-sm">Tag to apply
          <input class="input block" bind:value={tag} maxlength="60" required />
        </label>
      {/if}
    </div>
    <button class="btn btn-primary btn-sm" disabled={busy || !text.trim() || (action === 'tag' && !tag.trim())}>Save rule</button>
    {#if id}<button type="button" class="btn btn-ghost btn-sm" disabled={busy} onclick={() => edit(null)}>Cancel</button>{/if}
  </form>
  {#if error}<p role="alert" class="text-sm text-error">{error}</p>{/if}
  <ul class="divide-y divide-base-300">
    {#each libraryRules() as [key, rule] (key)}
      <li class="flex flex-wrap items-center gap-2 py-2">
        <span class="flex-1 text-sm">
          {rule.action === 'hide' ? 'Hide video' : `Apply “${rule.tag}”`} when
          {matchFields[rule.field]} {rule.field === 'tag' ? 'equals' : 'contains'} “{rule.text}”
        </span>
        <button type="button" class="btn btn-ghost btn-sm" disabled={busy} onclick={() => edit(key, rule)}>Edit</button>
        <button type="button" class="btn btn-ghost btn-sm" disabled={busy} onclick={() => persist(key, null)}>Delete</button>
      </li>
    {:else}
      <li class="text-sm text-base-content/60">No library rules yet.</li>
    {/each}
  </ul>
</section>
