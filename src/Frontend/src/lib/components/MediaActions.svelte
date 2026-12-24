<script lang="ts">
  import { Bookmark, Clock, ListPlus } from '@lucide/svelte';
  import SaveToPlaylistButton from './SaveToPlaylistButton.svelte';
  import BookmarkEditor from './watch/BookmarkEditor.svelte';
  import { getNote } from '#lib/api/notes.js';
  import { enqueue, guidKey, removeSavedVideo, saveVideo, viewing } from '#lib/viewing.svelte.js';

  let {
    mediaGuid, title, creator, seconds = 0, duration = null, compact = false, queue = true
  }: {
    mediaGuid: string;
    title: string;
    creator: string;
    seconds?: number;
    duration?: number | null;
    compact?: boolean;
    queue?: boolean;
  } = $props();

  const item = $derived({ mediaGuid, title, creator });
  let saved = $state<boolean | null>(null);
  let busy = $state(false);
  let bookmarkOpen = $state(false);
  let bookmarkTime = $state(0);
  let notice = $state('');
  let feedbackTimer: ReturnType<typeof setTimeout>;
  let active = $state(false);
  let membershipRequest = 0;

  $effect(() => {
    const guid = mediaGuid;
    void viewing.savedRevision;
    if (compact && !active) return;
    const request = ++membershipRequest;
    void getNote('watch-later', guid).then((entry) => {
      if (request === membershipRequest && guid === mediaGuid) saved = entry !== null;
    }).catch(() => {});
  });

  $effect(() => () => clearTimeout(feedbackTimer));

  function feedback(message: string) {
    notice = message;
    clearTimeout(feedbackTimer);
    feedbackTimer = setTimeout(() => notice = '', 3500);
  }

  async function toggleSaved() {
    if (busy) return;
    busy = true;
    const target = item;
    const knownMembership = saved;
    ++membershipRequest;
    try {
      const wasSaved = knownMembership ?? Boolean(await getNote('watch-later', target.mediaGuid));
      if (wasSaved) await removeSavedVideo('watch-later', guidKey(target.mediaGuid));
      else await saveVideo('watch-later', target);
      if (target.mediaGuid === mediaGuid) {
        saved = !wasSaved;
        feedback(wasSaved ? 'Removed from Watch Later' : 'Saved to Watch Later');
      }
    } catch {
      feedback('Could not update Watch Later');
    } finally {
      busy = false;
    }
  }
</script>

<div class="relative flex flex-wrap gap-1" role="group" aria-label="Video actions" onpointerenter={() => active = true} onfocusin={() => active = true}>
  <button type="button" class="btn btn-sm btn-neutral" aria-label="Watch Later" title="Watch Later"
    aria-pressed={saved === true} disabled={busy} onclick={toggleSaved}>
    <Clock class="h-4 w-4" fill={saved ? 'currentColor' : 'none'} />
    {#if !compact}{saved ? 'Saved for later' : 'Watch Later'}{/if}
  </button>
  {#if queue}
    <button type="button" class="btn btn-sm btn-neutral" aria-label="Play next" title="Play next"
      onclick={() => { enqueue(item, true); feedback('Added to play next'); }}>
      <ListPlus class="h-4 w-4" />
      {#if !compact}Play next{/if}
    </button>
  {/if}
  <button type="button" class="btn btn-sm btn-neutral" aria-label="Add bookmark" title="Add bookmark"
    onclick={() => { bookmarkTime = seconds; bookmarkOpen = true; }}>
    <Bookmark class="h-4 w-4" />
    {#if !compact}Bookmark{/if}
  </button>
  <SaveToPlaylistButton {mediaGuid} {compact}
    onQueue={queue ? () => { enqueue(item); feedback('Added to queue'); } : undefined} />
  <span class={notice ? 'absolute top-full z-50 mt-1 rounded bg-neutral px-2 py-1 text-xs text-neutral-content shadow' : 'sr-only'}
    role="status">{notice}</span>
</div>

<BookmarkEditor bind:open={bookmarkOpen} {item} seconds={bookmarkTime} {duration}
  onSaved={() => feedback('Bookmark saved')} />
