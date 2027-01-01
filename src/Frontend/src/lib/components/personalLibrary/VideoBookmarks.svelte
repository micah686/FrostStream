<script lang="ts">
  import { onMount, tick } from 'svelte';
  import { Bookmark } from '@lucide/svelte';
  import { Modal } from '#lib/components/ui/index.js';
  import { formatDuration } from '#lib/media.js';
  import { newLibraryEntryId, personalLibrary } from '#lib/personalLibrary.svelte.js';

  let { mediaGuid, positionSeconds, onSeek }: {
    mediaGuid: string;
    positionSeconds: number;
    onSeek: (seconds: number) => void;
  } = $props();
  let open = $state(false);
  let name = $state('');
  let nameInput = $state<HTMLInputElement | null>(null);
  let bookmarkPosition = $state(0);
  let busy = $state(false);
  let ready = $state(false);
  let loadError = $state('');
  let actionError = $state('');
  const bookmarks = $derived(personalLibrary.entries
    .filter((entry) => entry.kind === 'bookmark' && entry.mediaGuid === mediaGuid)
    .sort((a, b) => (a.seconds ?? 0) - (b.seconds ?? 0)));

  async function load() {
    loadError = '';
    try {
      await personalLibrary.load();
      ready = true;
    } catch (err) {
      loadError = err instanceof Error ? err.message : 'Could not load bookmarks.';
    }
  }

  onMount(() => { void load(); });

  async function showBookmarks() {
    bookmarkPosition = Math.max(0, positionSeconds);
    name = '';
    actionError = '';
    open = true;
    if (!ready) void load();
    await tick();
    nameInput?.focus();
  }

  async function save(id?: string) {
    busy = true;
    actionError = '';
    try {
      await personalLibrary.change([{
        entry: id ? { kind: 'bookmark', id } : {
          kind: 'bookmark', id: newLibraryEntryId(), name: name.trim(),
          mediaGuid, seconds: bookmarkPosition
        },
        remove: Boolean(id)
      }]);
      if (!id) open = false;
    } catch (err) {
      actionError = err instanceof Error ? err.message : 'Could not update bookmark.';
    } finally {
      busy = false;
    }
  }

  function seek(seconds: number) {
    open = false;
    onSeek(seconds);
  }
</script>

<button
  type="button"
  class="btn btn-sm btn-neutral text-xs disabled:opacity-60"
  aria-haspopup="dialog"
  disabled={busy}
  onclick={showBookmarks}
>
  <Bookmark class="h-4 w-4" />
  Bookmark
</button>

<Modal bind:open title="Bookmarks" size="sm">
  <form
    class="space-y-3"
    onsubmit={(event) => { event.preventDefault(); if (ready && !busy && name.trim()) void save(); }}
  >
    <label class="grid gap-1 text-sm">
      Bookmark name
      <input class="input input-sm w-full" maxlength="120" required bind:this={nameInput} bind:value={name} />
    </label>
    <button type="submit" class="btn btn-sm btn-primary" disabled={!ready || busy || !name.trim()}>
      Save bookmark at {formatDuration(bookmarkPosition) || '0:00'}
    </button>
  </form>
  {#if loadError || actionError}
    <p role="alert" class="mt-2 text-sm text-error">{loadError || actionError}</p>
  {/if}
  {#if bookmarks.length}
    <h4 class="mt-5 text-sm font-semibold">Saved bookmarks</h4>
    <ul class="mt-2 max-h-56 space-y-2 overflow-y-auto">
      {#each bookmarks as bookmark (bookmark.id)}
        <li class="flex items-center justify-between gap-2 text-sm">
          <button type="button" class="link link-hover text-left" onclick={() => seek(bookmark.seconds ?? 0)}>
            {bookmark.name} · {formatDuration(bookmark.seconds ?? 0) || '0:00'}
          </button>
          <button type="button" class="btn btn-xs btn-ghost" disabled={busy}
            aria-label={`Remove bookmark ${bookmark.name}`} onclick={() => save(bookmark.id)}>Remove</button>
        </li>
      {/each}
    </ul>
  {/if}
</Modal>
