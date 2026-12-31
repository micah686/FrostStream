<script lang="ts">
  import RuleFields from './RuleFields.svelte';
  import { effectiveTags, libraryRules, matchFields, matches, scanLibrary, saveRule, personalLibrary, type LibraryRule, type Matcher } from '#lib/personalLibrary.svelte.js';

  let id = $state<string | null>(null);
  let action = $state<LibraryRule['action']>('tag');
  let field = $state<Matcher['field']>('title');
  let text = $state('');
  let tag = $state('');
  let busy = $state(false);
  let error = $state('');
  let preview = $state<{ signature: string; count: number; examples: string[] } | null>(null);
  const ruleDraft = $derived({ action, field, text: text.trim(), tag: action === 'tag' ? tag.trim() : '' });
  const signature = $derived(JSON.stringify([id, ruleDraft, personalLibrary.revision]));
  const ready = $derived(preview?.signature === signature);
  const valid = $derived(!!ruleDraft.text && (action === 'hide' || !!ruleDraft.tag));

  async function previewMatches() {
    if (!valid || busy) return;
    busy = true;
    error = '';
    preview = null;
    const snapshot = signature;
    const rule = { ...ruleDraft };
    const editedRule = id;
    try {
      const found = await scanLibrary((media) =>
        matches(media, rule, rule.field === 'tag' ? effectiveTags(media, editedRule).all : []));
      preview = { signature: snapshot, count: found.length, examples: found.slice(0, 5).map((media) => media.title) };
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not preview this rule.';
    } finally {
      busy = false;
    }
  }

  function edit(key: string | null, rule?: LibraryRule) {
    id = key;
    action = rule?.action ?? 'tag';
    field = rule?.field ?? 'title';
    text = rule?.text ?? '';
    tag = rule?.tag ?? '';
    error = '';
    preview = null;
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
    if (ready && valid && !busy) void persist(id, ruleDraft);
  }}>
    <h2 class="font-semibold">{id ? 'Edit rule' : 'New rule'}</h2>
    <fieldset class="flex flex-wrap items-end gap-3" disabled={busy}>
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
    </fieldset>
    <button type="button" class="btn btn-sm" disabled={busy || !valid} onclick={previewMatches}>Preview matches</button>
    {#if ready && preview}
      <div aria-live="polite" class="space-y-1 text-sm">
        <p class="font-semibold">{preview.count} matching {preview.count === 1 ? 'video' : 'videos'}</p>
        {#if preview.examples.length}
          <ul class="list-inside list-disc">
            {#each preview.examples as title}<li>{title}</li>{/each}
          </ul>
        {/if}
        <p class="text-base-content/65">The rule also applies to future matches.</p>
      </div>
    {/if}
    <button class="btn btn-primary btn-sm" disabled={busy || !valid || !ready}>Save rule</button>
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
