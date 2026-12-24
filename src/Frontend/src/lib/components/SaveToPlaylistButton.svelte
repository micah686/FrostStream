<script lang="ts">
  import { playlistPreferences } from '#lib/personalLibrary.svelte.js';
  import Modal from '#lib/components/ui/Modal.svelte';
  import {
    Check,
    CircleAlert,
    Folder,
    ListMusic,
    Plus
  } from '@lucide/svelte';
  import {
    addUserPlaylistItem,
    createUserPlaylist,
    getUserPlaylist,
    listUserPlaylists,
    removeUserPlaylistItem,
    type UserPlaylist
  } from '#lib/api/userPlaylists.js';

  interface Props {
    mediaGuid: string;
    compact?: boolean;
    onQueue?: () => void;
  }

  let { mediaGuid, compact = false, onQueue }: Props = $props();

  let open = $state(false);
  let loaded = $state(false);
  let loading = $state(false);
  let loadError = $state<string | null>(null);
  let playlists = $state<UserPlaylist[]>([]);
  let membership = $state<Record<string, boolean>>({});
  let busyPlaylistId = $state<string | null>(null);
  let toggleError = $state<string | null>(null);

  let createOpen = $state(false);
  let createName = $state('');
  let createBusy = $state(false);

  let container = $state<HTMLDivElement | null>(null);

  const manualPlaylists = $derived(playlists.filter((playlist) => !playlistPreferences(playlist.playlistId)?.smart));
  const savedCount = $derived(manualPlaylists.filter((p) => membership[p.playlistId]).length);
  const isSaved = $derived(loaded && savedCount > 0);

  // Membership belongs to one video; navigating to another (e.g. via Up next) must reset it.
  $effect(() => {
    void mediaGuid;
    open = false;
    loaded = false;
    playlists = [];
    membership = {};
    loadError = null;
    toggleError = null;
    createOpen = false;
    createName = '';
  });

  $effect(() => {
    if (!open || compact) {
      return;
    }
    const onPointerDown = (event: PointerEvent) => {
      if (container && event.target instanceof Node && !container.contains(event.target)) {
        open = false;
      }
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        open = false;
      }
    };
    document.addEventListener('pointerdown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('pointerdown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  });

  function toggleOpen() {
    open = !open;
    if (open && !loading) {
      void load();
    }
  }

  async function load() {
    loading = true;
    loadError = null;
    try {
      const guid = mediaGuid;
      const details: UserPlaylist[] = [];
      // The list endpoint omits items. Fetch details one page at a time to bound concurrency.
      const pageSize = 25;
      for (let offset = 0; ; offset += pageSize) {
        const batch = await listUserPlaylists(pageSize, offset);
        details.push(...await Promise.all(batch.map((playlist) => getUserPlaylist(playlist.playlistId))));
        if (guid !== mediaGuid) return;
        if (batch.length < pageSize) break;
      }
      const map: Record<string, boolean> = {};
      for (const detail of details) {
        map[detail.playlistId] = (detail.items ?? []).some((item) => item.mediaGuid.replaceAll('-', '').toLowerCase() === guid.replaceAll('-', '').toLowerCase());
      }
      playlists = details;
      membership = map;
      loaded = true;
    } catch (err) {
      loadError = err instanceof Error ? err.message : 'Could not load your playlists.';
    } finally {
      loading = false;
    }
  }

  async function toggleMembership(playlist: UserPlaylist) {
    if (busyPlaylistId) {
      return;
    }
    busyPlaylistId = playlist.playlistId;
    toggleError = null;
    const wasIn = membership[playlist.playlistId] === true;
    try {
      const updated = wasIn
        ? await removeUserPlaylistItem(playlist.playlistId, mediaGuid)
        : await addUserPlaylistItem(playlist.playlistId, mediaGuid);
      membership[playlist.playlistId] = !wasIn;
      playlists = playlists.map((item) => (item.playlistId === updated.playlistId ? updated : item));
    } catch (err) {
      toggleError = err instanceof Error ? err.message : 'Could not update the playlist.';
    } finally {
      busyPlaylistId = null;
    }
  }

  async function createAndAdd(event: SubmitEvent) {
    event.preventDefault();
    const name = createName.trim();
    if (!name || createBusy) {
      return;
    }
    createBusy = true;
    toggleError = null;
    try {
      const created = await createUserPlaylist({ name });
      const withItem = await addUserPlaylistItem(created.playlistId, mediaGuid);
      playlists = [withItem, ...playlists];
      membership[withItem.playlistId] = true;
      createOpen = false;
      createName = '';
    } catch (err) {
      toggleError = err instanceof Error ? err.message : 'Could not create the playlist.';
    } finally {
      createBusy = false;
    }
  }
</script>

<div class="relative" bind:this={container}>
  <button
    type="button"
    aria-label={compact ? 'More actions and playlists' : undefined}
    title={compact ? 'More actions and playlists' : undefined}
    aria-haspopup="dialog"
    aria-expanded={open}
    onclick={toggleOpen}
    class="btn btn-sm btn-neutral text-xs"
  >
    <Folder class="h-4 w-4" />
    {#if !compact}{isSaved ? 'Saved' : 'Save'}{/if}
  </button>

  {#if compact && open}
    <Modal bind:open title="Save to playlist" size="sm">
      {@render pickerBody()}
    </Modal>
  {:else if open}
    <div
      class="absolute right-0 top-full z-40 mt-2 w-64 rounded-box border-[length:var(--border)] border-base-content/20 bg-base-100 p-2 shadow-2xl shadow-black/50"
      role="dialog"
      aria-label="Save to playlist"
    >
      <p class="px-2 pb-1.5 pt-1 text-[10px] font-bold uppercase tracking-[0.08em] text-base-content/50">
        Save to playlist
      </p>
      {@render pickerBody()}
    </div>
  {/if}
</div>

{#snippet pickerBody()}
  {#if onQueue}
    <button type="button" class="btn btn-ghost btn-sm w-full justify-start"
      onclick={() => { onQueue?.(); open = false; }}>Add to queue</button>
  {/if}

  {#if loadError}
    <div class="alert alert-error text-xs" role="alert">
      <CircleAlert class="mt-0.5 h-3.5 w-3.5 shrink-0" />
      <span>{loadError}</span>
    </div>
  {:else if loading || !loaded}
    <div class="flex justify-center py-5">
      <span class="loading loading-spinner loading-sm"></span>
    </div>
  {:else}
    {#if toggleError}
      <div class="alert alert-error mb-1 text-xs" role="alert">
        <CircleAlert class="mt-0.5 h-3.5 w-3.5 shrink-0" />
        <span>{toggleError}</span>
      </div>
    {/if}

    {#if manualPlaylists.length === 0}
      <p class="px-2 py-3 text-center text-xs text-base-content/50">You have no manual playlists yet.</p>
    {:else}
      <ul class="max-h-64 space-y-0.5 overflow-y-auto">
        {#each manualPlaylists as playlist (playlist.playlistId)}
          <li>
            <button
              type="button"
              aria-pressed={membership[playlist.playlistId] === true}
              disabled={busyPlaylistId !== null}
              onclick={() => toggleMembership(playlist)}
              class="flex w-full items-center gap-2.5 rounded-field px-2 py-2 text-left transition hover:bg-base-300/70 disabled:opacity-60"
            >
              <span
                class={[
                  'grid h-4.5 w-4.5 shrink-0 place-items-center rounded border transition',
                  membership[playlist.playlistId]
                    ? 'border-primary bg-primary text-primary-content'
                    : 'border-base-content/30 bg-base-200/60 text-transparent'
                ]}
              >
                {#if busyPlaylistId === playlist.playlistId}
                  <span class="loading loading-spinner loading-xs"></span>
                {:else}
                  <Check class="h-3 w-3" />
                {/if}
              </span>
              <span class="min-w-0 flex-1">
                <span class="block truncate text-sm text-base-content/90">{playlist.name}</span>
                <span class="block text-[11px] text-base-content/50">
                  {playlist.itemCount} {playlist.itemCount === 1 ? 'item' : 'items'}
                </span>
              </span>
              <ListMusic class="h-3.5 w-3.5 shrink-0 text-base-content/40" />
            </button>
          </li>
        {/each}
      </ul>
    {/if}

    <div class="mt-1 border-t border-base-300 pt-1">
      {#if createOpen}
        <form class="space-y-2 p-2" onsubmit={createAndAdd}>
          <!-- svelte-ignore a11y_autofocus -->
          <input
            type="text"
            bind:value={createName}
            maxlength={255}
            placeholder="Playlist name"
            autofocus
            class="w-full rounded-field border-[length:var(--border)] border-base-300 bg-base-200/60 px-3 py-2 text-sm text-base-content/90 placeholder:text-base-content/40 focus:border-primary focus:outline-none focus:ring-1 focus:ring-primary"
          />
          <div class="flex gap-2">
            <button
              type="submit"
              disabled={createName.trim().length === 0 || createBusy}
              class="flex flex-1 items-center justify-center gap-1.5 rounded-field bg-primary px-3 py-1.5 text-xs font-semibold text-primary-content transition hover:bg-primary disabled:opacity-50"
            >
              {#if createBusy}
                <span class="loading loading-spinner loading-xs"></span>
              {/if}
              Create & save
            </button>
            <button
              type="button"
              disabled={createBusy}
              onclick={() => (createOpen = false)}
              class="rounded-field border-[length:var(--border)] border-base-content/20 px-3 py-1.5 text-xs font-semibold text-base-content/80 transition hover:bg-base-300"
            >
              Cancel
            </button>
          </div>
        </form>
      {:else}
        <button
          type="button"
          onclick={() => (createOpen = true)}
          class="flex w-full items-center gap-2.5 rounded-field px-2 py-2 text-left text-sm font-semibold text-base-content/80 transition hover:bg-base-300/70"
        >
          <Plus class="h-4 w-4" />
          New playlist
        </button>
      {/if}
    </div>
  {/if}
{/snippet}
