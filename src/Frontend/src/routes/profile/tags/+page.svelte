<script lang="ts">
  import { onMount } from 'svelte';
  import { deleteRule, deleteTag, listTags, ruleFields, saveRule, saveTag, type PersonalTag, type TagRule } from '#lib/api/personalTags.js';
  import TagBadge from '#lib/components/tags/TagBadge.svelte';
  import TagForm from '#lib/components/tags/TagForm.svelte';

  let tags = $state<PersonalTag[]>([]);
  let rules = $state<TagRule[]>([]);
  let editingTag = $state<PersonalTag>();
  let editingRuleId = $state<string>();
  let pendingDelete = $state<PersonalTag>();
  let field = $state('title');
  let pattern = $state('');
  let tagId = $state('');
  let busy = $state(true);
  let error = $state('');

  onMount(() => void run());

  async function run(action?: () => Promise<unknown>) {
    busy = true;
    error = '';
    try {
      if (action) await action();
      ({ tags, rules } = await listTags());
      if (tagId && !tags.some((tag) => tag.id === tagId)) resetRule();
      return true;
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not update personal tags.';
      return false;
    } finally {
      busy = false;
    }
  }

  function updateTag(name: string, color: string) {
    return run(async () => {
      await saveTag({ id: editingTag?.id, name, color });
      editingTag = undefined;
    });
  }

  function editRule(rule: TagRule) {
    editingRuleId = rule.id;
    ({ field, pattern, tagId } = rule);
  }

  function resetRule() {
    editingRuleId = undefined;
    field = 'title';
    pattern = '';
    tagId = '';
  }

  function updateRule(event: SubmitEvent) {
    event.preventDefault();
    void run(async () => {
      await saveRule({ id: editingRuleId, field, pattern: pattern.trim(), tagId });
      resetRule();
    });
  }
</script>

<svelte:head><title>Personal tags · FrostStream</title></svelte:head>

{#if error}<p class="alert alert-error text-sm" role="alert">{error}</p>{/if}

<section class="space-y-4" aria-labelledby="personal-tags-heading">
  <div>
    <h2 id="personal-tags-heading" class="text-base font-bold">Personal tags</h2>
    <p class="mt-1 text-sm text-base-content/70">Channel tags also appear on that channel’s videos.</p>
  </div>
  {#if tags.length}
    <ul class="divide-y divide-base-300 rounded-box border border-base-300">
      {#each tags as tag (tag.id)}
        <li class="flex flex-wrap items-center justify-between gap-2 p-3">
          <TagBadge name={tag.name} color={tag.color} />
          <div class="flex gap-1">
            <button class="btn btn-ghost btn-xs" disabled={busy} onclick={() => { editingTag = tag; pendingDelete = undefined; }}>Edit</button>
            <button class="btn btn-ghost btn-xs text-error" disabled={busy} onclick={() => { pendingDelete = tag; editingTag = undefined; }}>Delete</button>
          </div>
        </li>
      {/each}
    </ul>
  {/if}
  {#if pendingDelete}
    <div class="space-y-2 rounded-box border border-error/50 p-3">
      <p class="text-sm">Delete “{pendingDelete.name}” and all its assignments and rules?</p>
      <button class="btn btn-error btn-sm" disabled={busy} onclick={() => {
        const id = pendingDelete?.id;
        if (id) void run(async () => { await deleteTag(id); pendingDelete = undefined; });
      }}>Delete tag</button>
      <button class="btn btn-ghost btn-sm" disabled={busy} onclick={() => { pendingDelete = undefined; }}>Cancel</button>
    </div>
  {/if}
  <div class="rounded-box border border-base-300 bg-base-200/40 p-3">
    {#key editingTag?.id}
      <TagForm tag={editingTag} {busy} submitLabel={editingTag ? 'Save tag' : 'Create tag'} onSave={updateTag} />
    {/key}
    {#if editingTag}<button class="btn btn-ghost btn-sm mt-2" disabled={busy} onclick={() => { editingTag = undefined; }}>Cancel edit</button>{/if}
  </div>
</section>

<section class="space-y-4 border-t border-base-300 pt-5" aria-labelledby="tag-rules-heading">
  <div>
    <h2 id="tag-rules-heading" class="text-base font-bold">Automatic tagging rules</h2>
    <p class="mt-1 text-sm text-base-content/70">A rule applies its tag to any video whose selected field contains the text, regardless of capitalization.</p>
  </div>
  {#if rules.length}
    <ul class="divide-y divide-base-300 rounded-box border border-base-300">
      {#each rules as rule (rule.id)}
        {const tag = $derived(tags.find((candidate) => candidate.id === rule.tagId))}
        <li class="flex flex-wrap items-center justify-between gap-2 p-3">
          <div class="flex min-w-0 flex-wrap items-center gap-2 text-sm">
            {#if tag}<TagBadge name={tag.name} color={tag.color} />{/if}
            <span class="break-all">{ruleFields.find((option) => option.value === rule.field)?.label} contains “{rule.pattern}”</span>
          </div>
          <div class="flex gap-1">
            <button class="btn btn-ghost btn-xs" disabled={busy} onclick={() => editRule(rule)}>Edit</button>
            <button class="btn btn-ghost btn-xs text-error" disabled={busy} onclick={() => void run(async () => {
              await deleteRule(rule.id);
              if (editingRuleId === rule.id) resetRule();
            })}>Delete</button>
          </div>
        </li>
      {/each}
    </ul>
  {/if}
  {#if tags.length}
    <form class="flex flex-wrap items-end gap-2 rounded-box border border-base-300 bg-base-200/40 p-3" onsubmit={updateRule}>
      <div class="grid gap-1 text-xs font-semibold">
        <label for="rule-tag">Tag</label>
        <select id="rule-tag" class="select select-sm" bind:value={tagId} required disabled={busy}>
          <option value="">Choose a tag</option>
          {#each tags as tag (tag.id)}<option value={tag.id}>{tag.name}</option>{/each}
        </select>
      </div>
      <div class="grid gap-1 text-xs font-semibold">
        <label for="rule-field">Metadata field</label>
        <select id="rule-field" class="select select-sm" bind:value={field} disabled={busy}>
          {#each ruleFields as option (option.value)}<option value={option.value}>{option.label}</option>{/each}
        </select>
      </div>
      <label class="grid gap-1 text-xs font-semibold">
        Contains
        <input class="input input-sm" bind:value={pattern} required maxlength="300" disabled={busy} />
      </label>
      <button type="submit" class="btn btn-sm btn-primary" disabled={busy || !tagId || !pattern.trim()}>{editingRuleId ? 'Save rule' : 'Create rule'}</button>
      {#if editingRuleId}<button type="button" class="btn btn-sm btn-ghost" disabled={busy} onclick={resetRule}>Cancel edit</button>{/if}
    </form>
  {:else if !busy}
    <p class="text-sm text-base-content/70">Create a tag to add a rule.</p>
  {/if}
</section>
