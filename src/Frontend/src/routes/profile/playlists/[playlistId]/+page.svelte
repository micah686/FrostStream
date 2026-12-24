<script lang="ts">
  import PlaylistOptions from '#lib/components/library/PlaylistOptions.svelte';
  import SmartPlaylistVideos from '#lib/components/library/SmartPlaylistVideos.svelte';
  import { playlistPreferences } from '#lib/personalLibrary.svelte.js';
  import { onMount } from 'svelte';
  import { ArrowLeft, Check, CircleAlert } from '@lucide/svelte';
  import PlaylistItemsManager from '#lib/components/profile/PlaylistItemsManager.svelte';
  import TargetNotePanel from '#lib/components/TargetNotePanel.svelte';
  import {
    getUserPlaylist,
    updateUserPlaylist,
    type UserPlaylist
  } from '#lib/api/userPlaylists.js';

  let { params } = $props();


  let playlist = $state<UserPlaylist | null>(null);
  const matcher = $derived(playlist ? playlistPreferences(playlist.playlistId)?.smart : null);
  let loading = $state(true);
  let loadError = $state<string | null>(null);

  let formName = $state('');
  let formDescription = $state('');
  let formBusy = $state(false);
  let formError = $state<string | null>(null);
  let formSaved = $state(false);

  const formValid = $derived(formName.trim().length > 0 && formName.trim().length <= 255);
  const formDirty = $derived(
    playlist !== null &&
      (formName.trim() !== playlist.name || (formDescription.trim() || null) !== (playlist.description ?? null))
  );

  onMount(() => {
    void load();
  });

  async function load() {
    loading = true;
    loadError = null;
    try {
      const detail = await getUserPlaylist(params.playlistId);
      playlist = detail;
      formName = detail.name;
      formDescription = detail.description ?? '';
    } catch (err) {
      loadError = err instanceof Error ? err.message : 'Could not load the playlist.';
    } finally {
      loading = false;
    }
  }

  async function saveDetails(event: SubmitEvent) {
    event.preventDefault();
    if (!playlist || !formValid || formBusy) {
      return;
    }

    formBusy = true;
    formError = null;
    formSaved = false;
    try {
      const updated = await updateUserPlaylist(playlist.playlistId, {
        name: formName.trim(),
        description: formDescription.trim() || null
      });
      playlist = updated;
      formName = updated.name;
      formDescription = updated.description ?? '';
      formSaved = true;
    } catch (err) {
      formError = err instanceof Error ? err.message : 'Could not save the playlist.';
    } finally {
      formBusy = false;
    }
  }

  function onItemsUpdated(updated: UserPlaylist) {
    playlist = updated;
  }
</script>

<svelte:head>
  <title>{playlist ? `${playlist.name} · FrostStream` : 'Playlist · FrostStream'}</title>
</svelte:head>

<section class="mx-auto max-w-4xl" aria-labelledby="playlist-edit-title">
  <div class="mb-6">
    <p class="text-xs font-semibold uppercase tracking-[0.08em] text-primary">Profile</p>
    <h1 id="playlist-edit-title" class="mt-2 text-2xl font-bold tracking-tight text-base-content">
      {playlist?.name ?? 'Playlist'}
    </h1>
    <p class="mt-2 text-sm text-base-content/60">
      Rename the playlist, update its description, and reorder or remove its videos.
    </p>
  </div>

  {#if loading}
    <div class="mt-16 flex justify-center">
      <span class="loading loading-spinner loading-md"></span>
    </div>
  {:else if loadError}
    <div class="alert alert-error text-sm" role="alert">
      <div class="flex items-start gap-3">
        <CircleAlert class="mt-0.5 h-4 w-4 shrink-0" />
        <span>{loadError}</span>
      </div>
      <a class="btn btn-sm btn-neutral mt-4 text-xs" href="/profile/playlists">
        Back to profile
      </a>
    </div>
  {:else if playlist}
    <section class="card border-[length:var(--border)] border-base-300 bg-base-100 p-5 sm:p-6" aria-label="Playlist editor">
        <h2 class="text-base font-bold text-base-content">Details</h2>

        <form id="playlist-details-form" class="mt-4 space-y-4" onsubmit={saveDetails}>
          {#if formError}
            <div
              class="alert alert-error text-sm"
              role="alert"
            >
              <CircleAlert class="mt-0.5 h-4 w-4 shrink-0" />
              <span>{formError}</span>
            </div>
          {/if}

          <div>
            <label class="label mb-1.5 text-xs" for="playlist-name">Name</label>
            <input class="input w-full" id="playlist-name" bind:value={formName} maxlength={255} />
          </div>
          <div>
            <label class="label mb-1.5 text-xs" for="playlist-description">
              Description (optional)
            </label>
            <textarea class="textarea w-full" id="playlist-description" bind:value={formDescription} maxlength={2048} rows={3} placeholder="What belongs in this playlist?"></textarea>
          </div>

        </form>

      <div class="mt-5 border-t border-base-300/70 pt-5">
        <TargetNotePanel
        targetType="playlist"
        targetId={playlist.playlistId}
        targetLabel="Playlist"
        embedded
        initialNote={playlist.userNote}
        onChange={(note) => {
          if (playlist) {
            playlist = { ...playlist, userNote: note };
          }
        }}
        />
      </div>

      <div class="mt-5 border-t border-base-300 pt-5">
        {#key playlist.playlistId}<PlaylistOptions id={playlist.playlistId} />{/key}
      </div>

      <section class="mt-5 border-t border-base-300/70 pt-5" aria-label="Playlist items">
        <div class="flex flex-wrap items-center justify-between gap-2">
          <h2 class="text-base font-bold text-base-content">
            Videos
            <span class="ml-1.5 text-sm font-medium text-base-content/50">
              {matcher ? 'Smart playlist' : `${playlist.itemCount} ${playlist.itemCount === 1 ? "item" : "items"}`}
            </span>
          </h2>
        </div>

        <div class="mt-4">
          {#if matcher}
            <SmartPlaylistVideos id={playlist.playlistId} {matcher} />
          {:else}
            <PlaylistItemsManager {playlist} onUpdated={onItemsUpdated} />
          {/if}
        </div>
      </section>

      <div class="mt-5 flex flex-col-reverse gap-3 border-t border-base-300/70 pt-5 sm:flex-row sm:justify-between">
        <a class="btn btn-sm btn-neutral text-xs" href="/profile/playlists">
          <ArrowLeft class="mr-1.5 h-4 w-4" />
          Back
        </a>
        <div class="flex items-center gap-3">
          {#if formSaved && !formDirty}
            <span class="flex items-center gap-1.5 text-xs font-semibold text-success">
              <Check class="h-3.5 w-3.5" />
              Saved
            </span>
          {/if}
          <button class="btn btn-sm btn-primary text-xs" type="submit" form="playlist-details-form" disabled={!formValid || !formDirty || formBusy}>
            {#if formBusy}<span class="loading loading-spinner loading-xs mr-1.5"></span>{/if}
            Save changes
          </button>
        </div>
      </div>
    </section>
  {/if}
</section>
