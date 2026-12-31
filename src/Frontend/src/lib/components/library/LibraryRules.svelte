<script lang="ts">
  import { onDestroy } from 'svelte';
  import { EyeOff, Plus, Tag, X } from '@lucide/svelte';
  import RuleFields from './RuleFields.svelte';
  import {
    libraryRules, matchFields, matchesLibraryRule, ruleConditions, scanLibrary, saveRule, personalLibrary,
    type LibraryRule, type Matcher, type MediaIdentity
  } from '#lib/personalLibrary.svelte.js';

  let id = $state<string | null>(null);
  let action = $state<LibraryRule['action']>('tag');
  let mode = $state<'all' | 'any'>('all');
  let nextCondition = 0;
  const newCondition = (condition: Matcher = { field: 'title', text: '' }) => ({ ...condition, key: nextCondition++ });
  let conditions = $state([newCondition()]);
  let tag = $state('');
  let phase = $state<'preview' | 'save' | null>(null);
  let error = $state('');
  let notice = $state('');
  let preview = $state<{ signature: string; count: number; examples: MediaIdentity[] } | null>(null);
  let previewRequest: AbortController | undefined;
  const clauses = $derived(conditions.map(({ field, text }) => ({ field, text: text.trim() })));
  const ruleDraft: LibraryRule = $derived({
    ...clauses[0], mode, conditions: clauses, action, tag: action === 'tag' ? tag.trim() : ''
  });
  const signature = $derived(JSON.stringify([id, ruleDraft, personalLibrary.revision]));
  const ready = $derived(preview?.signature === signature);
  const exceedsNoteLimit = $derived(JSON.stringify(ruleDraft).length > 8192);
  const valid = $derived(!exceedsNoteLimit && clauses.length > 0
    && clauses.every(({ text }) => !!text) && (action === 'hide' || !!ruleDraft.tag));
  onDestroy(() => previewRequest?.abort());

  async function previewMatches() {
    if (!valid || phase) return;
    const controller = new AbortController();
    previewRequest = controller;
    phase = 'preview';
    error = '';
    notice = '';
    preview = null;
    const snapshot = signature;
    const rule = ruleDraft;
    const editedRule = id;
    try {
      const found = await scanLibrary((media) => matchesLibraryRule(media, rule, editedRule), controller.signal);
      if (!controller.signal.aborted) {
        preview = { signature: snapshot, count: found.length, examples: found.slice(0, 5) };
      }
    } catch (err) {
      if (!controller.signal.aborted) error = err instanceof Error ? err.message : 'Could not preview this rule.';
    } finally {
      if (previewRequest === controller) phase = null;
    }
  }

  function edit(key: string | null, rule?: LibraryRule) {
    id = key;
    action = rule?.action ?? 'tag';
    mode = rule?.mode ?? 'all';
    conditions = rule ? ruleConditions(rule).filter(Boolean).map(newCondition) : [newCondition()];
    if (!conditions.length) conditions = [newCondition()];
    tag = rule?.tag ?? '';
    error = '';
    preview = null;
  }

  async function persist(key: string | null, rule: LibraryRule | null) {
    if (phase) return;
    phase = 'save';
    error = '';
    notice = '';
    try {
      await saveRule(key, rule);
      if (rule || id === key) edit(null);
      notice = rule ? 'Rule saved.' : 'Rule deleted.';
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not save this rule.';
    } finally {
      phase = null;
    }
  }
</script>

<section class="space-y-5" aria-label="Library rules">
  <form class="space-y-4 rounded-box border border-base-300 bg-base-100 p-4 sm:p-5" onsubmit={(event) => {
    event.preventDefault();
    if (ready && valid && !phase) void persist(id, ruleDraft);
  }}>
    <h3 class="font-semibold">{id ? 'Edit rule' : 'New rule'}</h3>
    <fieldset class="space-y-4" disabled={phase !== null}>
      <div class="rounded-box bg-base-200 p-3">
        <label class="block text-sm font-medium">Match videos when
          <select class="select select-sm mt-1 block w-auto" bind:value={mode}>
            <option value="all">All conditions match</option>
            <option value="any">Any condition matches</option>
          </select>
        </label>
        <ol class="mt-3 space-y-2">
          {#each conditions as condition, index (condition.key)}
            <li class="flex flex-wrap items-end gap-2 rounded-box bg-base-100 p-3" aria-label={`Condition ${index + 1}`}>
              <RuleFields bind:field={condition.field} bind:text={condition.text} allowTags={action === 'hide'} />
              {#if conditions.length > 1}
                <button class="btn btn-square btn-ghost" type="button" aria-label={`Remove condition ${index + 1}`}
                  onclick={() => conditions = conditions.filter(({ key }) => key !== condition.key)}><X class="size-4" /></button>
              {/if}
            </li>
          {/each}
        </ol>
        <button type="button" class="btn btn-sm btn-ghost mt-2"
          onclick={() => conditions.push(newCondition())}><Plus class="size-4" />Add condition</button>
      </div>
      <div class="flex flex-wrap items-end gap-3">
        <label class="block text-sm font-medium">Then
          <select class="select mt-1 block" value={action} onchange={(event) => {
            action = event.currentTarget.value === 'hide' ? 'hide' : 'tag';
            if (action === 'tag') {
              for (const condition of conditions) {
                if (condition.field === 'tag') Object.assign(condition, { field: 'title', text: '' });
              }
            }
          }}>
            <option value="tag">Apply tag</option>
            <option value="hide">Hide video</option>
          </select>
        </label>
        {#if action === 'tag'}
          <label class="block min-w-48 text-sm font-medium">Tag to apply
            <input class="input mt-1 block w-full" bind:value={tag} maxlength="60" required />
          </label>
        {/if}
      </div>
    </fieldset>
    <div class="flex flex-wrap gap-2">
      <button type="button" class="btn btn-sm" disabled={phase !== null || !valid} onclick={previewMatches}>Preview matches</button>
      <button class="btn btn-primary btn-sm" disabled={phase !== null || !valid || !ready}>Save rule</button>
      {#if phase === 'preview'}
        <button type="button" class="btn btn-sm btn-ghost" onclick={() => previewRequest?.abort()}>Cancel preview</button>
      {:else if id}
        <button type="button" class="btn btn-sm btn-ghost" disabled={phase !== null} onclick={() => edit(null)}>Cancel edit</button>
      {/if}
    </div>
    {#if phase === 'preview'}<p role="status" class="text-sm">Checking the library…</p>{/if}
    {#if ready && preview}
      <section class="space-y-2 rounded-box bg-base-200 p-3" aria-label="Match preview" aria-live="polite">
        <h4 class="font-semibold">{preview.count} matching {preview.count === 1 ? 'video' : 'videos'}</h4>
        {#if preview.examples.length}
          <ul class="divide-y divide-base-300">
            {#each preview.examples as media (media.mediaGuid)}
              <li class="py-1.5 text-sm">
                <a href={`/watch/${media.mediaGuid}`} class="link-hover font-medium">{media.title}</a>
                <span class="block text-xs text-base-content/65">{media.account.accountName}</span>
              </li>
            {/each}
          </ul>
          {#if preview.count > preview.examples.length}
            <p class="text-xs text-base-content/65">Showing {preview.examples.length} examples.</p>
          {/if}
        {/if}
        <p class="text-sm text-base-content/70">The rule also applies to future matches.</p>
      </section>
    {:else if preview}
      <p class="text-sm text-base-content/70">The rule or library changed. Preview again before saving.</p>
    {/if}
    {#if exceedsNoteLimit}<p class="text-sm text-error">This rule is too long. Shorten or remove a condition.</p>{/if}
    {#if error}<p role="alert" class="text-sm text-error">{error}</p>{/if}
    {#if notice}<p role="status" class="text-sm">{notice}</p>{/if}
  </form>

  <ul class="grid gap-3 sm:grid-cols-2">
    {#each libraryRules() as [key, rule] (key)}
      <li class="space-y-2 rounded-box border border-base-300 p-4">
        <h3 class="flex items-center gap-2 font-semibold">
          {#if rule.action === 'hide'}<EyeOff class="size-4" />Hide video
          {:else}<Tag class="size-4" />Apply “{rule.tag}”{/if}
        </h3>
        <p class="text-xs text-base-content/70">{rule.mode === 'any' ? 'Any condition matches' : 'All conditions match'}</p>
        <ul class="flex flex-wrap gap-1">
          {#each ruleConditions(rule).filter(Boolean) as condition}
            <li class="rounded-field bg-base-200 px-2 py-1 text-xs break-all">
              {matchFields[condition.field]} {condition.field === 'tag' ? 'equals' : 'contains'} “{condition.text}”
            </li>
          {/each}
        </ul>
        <div class="flex gap-1">
          <button type="button" class="btn btn-ghost btn-sm" disabled={phase !== null} onclick={() => edit(key, rule)}>Edit</button>
          <button type="button" class="btn btn-ghost btn-sm" disabled={phase !== null} onclick={() => persist(key, null)}>Delete</button>
        </div>
      </li>
    {:else}
      <li class="text-sm text-base-content/60">No library rules yet.</li>
    {/each}
  </ul>
</section>
