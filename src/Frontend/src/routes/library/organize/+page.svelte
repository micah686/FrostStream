<script lang="ts">
  import { page } from '$app/state';
  import LibraryRules from '#lib/components/library/LibraryRules.svelte';
  import BulkLibrary from '#lib/components/library/BulkLibrary.svelte';
  import OrganizeVideo from '#lib/components/library/OrganizeVideo.svelte';
  import {
    effectiveTags, getLibraryMedia, hiddenVideo, loadPersonalLibrary, personalLibrary, personalTags,
    savedVideoIds, scanLibrary, updateVideo, videoPreferences,
    type MediaIdentity
  } from '#lib/personalLibrary.svelte.js';

  const tabs = { scheduled: 'Scheduled', pinned: 'Pinned', dismissed: 'Dismissed', tags: 'Tags', rules: 'Rules', bulk: 'Bulk changes' } as const;
  type Tab = keyof typeof tabs;
  const current = $derived.by((): Tab => {
    const value = page.url.searchParams.get('tab');
    return value && Object.hasOwn(tabs, value) ? value as Tab : 'scheduled';
  });
  let media = $state<MediaIdentity[]>([]);
  let loading = $state(false);
  let error = $state('');
  let restoreError = $state('');
  let restoreNotice = $state('');
  let restoring = $state<string | null>(null);
  const ids = $derived(current === 'scheduled' || current === 'pinned' || current === 'dismissed'
    ? savedVideoIds(current).sort().join(',') : '');
  const selectedTag = $derived(current === 'tags' ? page.url.searchParams.get('tag')?.trim().toLowerCase() : null);
  const listed = $derived(current === 'scheduled' ? [...media].sort((a, b) =>
    (videoPreferences(a.mediaGuid)?.scheduledAt ?? '').localeCompare(videoPreferences(b.mediaGuid)?.scheduledAt ?? '')) : media);

  $effect(() => {
    const keys = ids;
    const tag = selectedTag;
    const ready = personalLibrary.ready;
    if (tag) void personalLibrary.revision;
    media = [];
    error = '';
    if (!ready || !keys && !tag) {
      loading = false;
      return;
    }
    const controller = new AbortController();
    loading = true;
    async function load() {
      const found: MediaIdentity[] = [];
      if (tag) {
        return scanLibrary((item) => !hiddenVideo(item)
          && effectiveTags(item).all.some((value) => value.toLowerCase() === tag), controller.signal);
      }
      const targets = keys.split(',');
      for (let offset = 0; offset < targets.length && !controller.signal.aborted; offset += 8) {
        const items = await Promise.all(targets.slice(offset, offset + 8).map(getLibraryMedia));
        found.push(...items.filter((item): item is MediaIdentity => item !== null));
      }
      return found;
    }
    void load().then((result) => {
      if (!controller.signal.aborted) media = result;
    }).catch(() => {
      if (!controller.signal.aborted) error = 'Could not load saved videos.';
    }).finally(() => {
      if (!controller.signal.aborted) loading = false;
    });
    return () => controller.abort();
  });
  async function restore(item: MediaIdentity) {
    restoring = item.mediaGuid;
    restoreError = '';
    restoreNotice = '';
    try {
      await updateVideo(item.mediaGuid, { dismissed: false });
      restoreNotice = `Restored ${item.title}.`;
    } catch {
      restoreError = 'Could not restore the video.';
    } finally {
      restoring = null;
    }
  }
</script>

<svelte:head><title>Personal library · FrostStream</title></svelte:head>
<section class="mx-auto max-w-5xl space-y-5">
  <h1 class="text-2xl font-bold">Personal library</h1>
  <nav class="flex flex-wrap gap-2" aria-label="Personal library">
    {#each Object.entries(tabs) as [tab, label]}
      <a class={['btn btn-sm', tab === current && 'btn-primary']} aria-current={tab === current ? 'page' : undefined}
        href={`?tab=${tab}`}>{label}</a>
    {/each}
  </nav>

  {#if current === 'dismissed' && restoreNotice}<p role="status" class="text-sm">{restoreNotice}</p>{/if}
  {#if personalLibrary.error}
    <p role="alert" class="text-error">{personalLibrary.error}</p>
    <button type="button" class="btn btn-sm" onclick={() => loadPersonalLibrary(page.data.user?.subject ?? '')}>Retry</button>
  {:else if !personalLibrary.ready || loading}
    <p role="status" class="text-sm">Loading…</p>
  {:else if error}
    <p role="alert" class="text-error">{error}</p>
  {:else if current === 'rules'}
    <LibraryRules />
  {:else if current === 'bulk'}
    <BulkLibrary />
  {:else}
    {#if current === 'tags'}
      <nav class="flex flex-wrap gap-2" aria-label="Personal tags">
        {#each personalTags() as tag}
          <a class={['badge', tag.toLowerCase() === selectedTag && 'badge-primary']}
            aria-current={tag.toLowerCase() === selectedTag ? 'true' : undefined}
            href={`?tab=tags&tag=${encodeURIComponent(tag)}`}>{tag}</a>
        {:else}
          <p class="text-sm text-base-content/60">No personal tags yet.</p>
        {/each}
      </nav>
    {/if}
    {#if restoreError}<p role="alert" class="text-sm text-error">{restoreError}</p>{/if}
    <ul class="divide-y divide-base-300">
      {#each listed as item (item.mediaGuid)}
        <li class="flex flex-wrap items-center gap-3 py-3">
          {#if item.thumbnailStoragePath}
            <a href={`/watch/${item.mediaGuid}`} tabindex="-1" aria-hidden="true">
              <img class="aspect-video w-28 rounded object-cover" alt="" loading="lazy" src={`/api/media/watch/${item.mediaGuid}/thumbnail`} />
            </a>
          {/if}
          <div class="min-w-0 flex-1">
            <a class="link-hover font-semibold" href={`/watch/${item.mediaGuid}`}>{item.title}</a>
            <p class="text-sm text-base-content/65">{item.account.accountName}</p>
            {#if current === 'scheduled'}
              <p class="text-sm">{new Date(videoPreferences(item.mediaGuid)?.scheduledAt ?? '').toLocaleString()}</p>
            {/if}
            {#if effectiveTags(item).all.length}
              <p class="text-xs text-base-content/65">{effectiveTags(item).all.join(', ')}</p>
            {/if}
          </div>
          {#if current === 'dismissed'}
            <button type="button" class="btn btn-sm" disabled={restoring !== null}
              onclick={() => restore(item)}>Restore</button>
          {:else}
            <OrganizeVideo media={item} compact />
          {/if}
        </li>
      {:else}
        {#if current !== 'tags' || selectedTag}
          <li class="text-sm text-base-content/60">
            {current === 'scheduled' ? 'No videos scheduled.' : current === 'tags' ? 'No visible videos match this tag.' : `No ${current} videos.`}
            <a class="link ml-2" href="/library">Browse library</a>
          </li>
        {/if}
      {/each}
    </ul>
  {/if}
</section>
