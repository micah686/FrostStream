<script lang="ts">
  import type { PersonalTag } from '#lib/api/personalTags.js';

  let { tag, busy = false, submitLabel = 'Create tag', onSave }: {
    tag?: PersonalTag;
    busy?: boolean;
    submitLabel?: string;
    onSave: (name: string, color: string) => Promise<boolean>;
  } = $props();

  let name = $state('');
  let color = $state('#6366f1');

  $effect(() => {
    name = tag?.name ?? '';
    color = tag?.color ?? '#6366f1';
  });

  async function submit(event: SubmitEvent) {
    event.preventDefault();
    if (await onSave(name.trim(), color) && !tag) {
      name = '';
      color = '#6366f1';
    }
  }
</script>

<form class="flex flex-wrap items-end gap-2" onsubmit={submit}>
  <label class="grid gap-1 text-xs font-semibold">
    Tag name
    <input class="input input-sm" bind:value={name} required maxlength="80" disabled={busy} />
  </label>
  <label class="grid gap-1 text-xs font-semibold">
    Tag color
    <input type="color" class="input input-sm w-16 px-1" bind:value={color} disabled={busy} />
  </label>
  <button type="submit" class="btn btn-primary btn-sm" disabled={busy || !name.trim()}>{submitLabel}</button>
</form>
