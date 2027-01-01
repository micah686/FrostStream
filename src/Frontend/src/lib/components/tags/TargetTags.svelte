<script lang="ts">
  import { onMount, type Snippet } from 'svelte';
  import { Tags } from '@lucide/svelte';
  import { appliedTags, assignTag, listTags, saveTag, type AppliedTag, type PersonalTag, type TagTarget } from '#lib/api/personalTags.js';
  import TagBadge from './TagBadge.svelte';
  import TagForm from './TagForm.svelte';

  let { target, id, actionRow }: {
    target: TagTarget;
    id: string | number;
    actionRow?: Snippet<[Snippet]>;
  } = $props();
  let applied = $state<AppliedTag[]>([]);
  let tags = $state<PersonalTag[]>([]);
  let selected = $state('');
  let editing = $state(false);
  let busy = $state(true);
  let error = $state('');

  const available = $derived(tags.filter((tag) => !applied.some((assignment) => assignment.id === tag.id && assignment.manual)));

  onMount(() => void run(refresh));

  async function refresh() {
    applied = (await appliedTags(target, id)).applied;
    if (editing) tags = (await listTags()).tags;
  }

  async function run(action: () => Promise<void>) {
    busy = true;
    error = '';
    try {
      await action();
      return true;
    } catch (err) {
      error = err instanceof Error ? err.message : 'Could not update personal tags.';
      return false;
    } finally {
      busy = false;
    }
  }

  function toggleEditor() {
    editing = !editing;
    if (editing) void run(refresh);
  }

  function change(tagId: string, add: boolean) {
    void run(async () => {
      await assignTag(tagId, target, [id], add);
      selected = '';
      await refresh();
    });
  }

  function create(name: string, color: string) {
    return run(async () => {
      await saveTag({ name, color }, target, [id]);
      await refresh();
    });
  }
</script>

{#snippet manageTags()}
  <button
    type="button"
    class={actionRow ? 'btn btn-sm btn-neutral text-xs disabled:opacity-60' : 'btn btn-sm btn-neutral'}
    aria-expanded={editing}
    disabled={busy}
    onclick={toggleEditor}
  >
    {#if actionRow}<Tags class="h-4 w-4" />{/if}
    {editing ? 'Done' : 'Manage tags'}
  </button>
{/snippet}

<section class={actionRow ? 'mt-2 space-y-2' : 'my-4 space-y-2'} aria-label="Personal tags">
  {@render actionRow?.(manageTags)}
  <div class="flex flex-wrap items-center gap-2">
    {#each applied as tag (tag.id)}
      <div class="flex flex-wrap items-center gap-1 rounded-field bg-base-200 px-2 py-1">
        <TagBadge name={tag.name} color={tag.color} />
        {#if tag.inherited}<span class="text-xs text-base-content/70">Channel</span>{/if}
        {#if tag.automatic}<span class="text-xs text-base-content/70">Rule</span>{/if}
        {#if editing && tag.manual}
          <button type="button" class="btn btn-ghost btn-xs" disabled={busy} aria-label={`Remove manual tag ${tag.name}`}
            onclick={() => change(tag.id, false)}>×</button>
        {/if}
      </div>
    {/each}
    {#if !actionRow}{@render manageTags()}{/if}
  </div>
  {#if error}<p class="text-sm text-error" role="alert">{error}</p>{/if}
  {#if editing}
    <div class="space-y-3 rounded-box border border-base-300 bg-base-100 p-3">
      {#if available.length}
        <div class="flex flex-wrap gap-2">
          <select class="select select-sm" aria-label="Existing tag" bind:value={selected} disabled={busy}>
            <option value="">Choose a tag</option>
            {#each available as tag (tag.id)}<option value={tag.id}>{tag.name}</option>{/each}
          </select>
          <button type="button" class="btn btn-sm" disabled={busy || !selected} onclick={() => change(selected, true)}>Add tag</button>
        </div>
      {/if}
      <TagForm {busy} submitLabel="Create and add" onSave={create} />
    </div>
  {/if}
</section>
