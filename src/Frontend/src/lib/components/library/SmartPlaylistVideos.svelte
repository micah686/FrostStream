<script lang="ts">
  import { personalLibrary, smartPlaylistItems, type SmartPlaylistRule, type MediaIdentity } from '#lib/personalLibrary.svelte.js';

  let { id, matcher }: { id: string; matcher: SmartPlaylistRule } = $props();
  let items = $state<MediaIdentity[]>([]);
  let loading = $state(true);
  let error = $state('');
  const href = (guid: string) => `/watch/${guid}?ulist=${encodeURIComponent(id)}`;

  $effect(() => {
    const rule = matcher;
    void personalLibrary.revision;
    const controller = new AbortController();
    loading = true;
    error = '';
    void smartPlaylistItems(rule, controller.signal).then((result) => {
      if (!controller.signal.aborted) items = result;
    }).catch(() => {
      if (!controller.signal.aborted) error = 'Could not load matching videos.';
    }).finally(() => {
      if (!controller.signal.aborted) loading = false;
    });
    return () => controller.abort();
  });
</script>

{#if loading}
  <p role="status" class="text-sm">Finding matching videos…</p>
{:else if error}
  <p role="alert" class="text-sm text-error">{error}</p>
{:else if items.length}
  <div class="flex items-center gap-3">
    <a class="btn btn-primary btn-sm" href={href(items[0].mediaGuid)}>Play playlist</a>
    <span class="text-sm">{items.length} matching videos</span>
  </div>
  <ol class="mt-3 max-h-96 overflow-y-auto divide-y divide-base-300">
    {#each items as item (item.mediaGuid)}
      <li class="py-2"><a class="link-hover" href={href(item.mediaGuid)}>{item.title}</a></li>
    {/each}
  </ol>
{:else}
  <p class="text-sm text-base-content/65">No archived videos match the rule.</p>
{/if}
