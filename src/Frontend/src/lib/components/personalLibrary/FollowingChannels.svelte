<script lang="ts">
  import { channelDisplayName, personalLibrary } from '#lib/personalLibrary.svelte.js';
  import { getJson } from '#lib/api/http.js';

  interface Channel { accountId: number; accountName: string; accountHandle: string }
  const following = $derived(personalLibrary.entries.filter((entry) => entry.kind === 'follow').map((entry) => entry.id).join(','));
  let channels = $state<Channel[]>([]);
  let loading = $state(false);
  let error = $state('');

  $effect(() => {
    const ids = following ? following.split(',') : [];
    let current = true;
    const load = async () => {
      loading = true;
      error = '';
      const result: Channel[] = [];
      for (let start = 0; start < ids.length; start += 10) {
        const batch = await Promise.all(ids.slice(start, start + 10).map(async (id) => {
          try {
            return await getJson<Channel>(`/api/metadata/accounts/${id}`);
          } catch (err) {
            if (current) error = err instanceof Error ? err.message : 'Could not load followed channels.';
            return null;
          }
        }));
        for (const channel of batch) if (channel) result.push(channel);
        if (!current) return;
      }
      channels = result;
      loading = false;
    };
    void load();
    return () => { current = false; };
  });
</script>

{#if loading}
  <span class="loading loading-spinner" aria-label="Loading followed channels"></span>
{:else if channels.length}
  <ul class="mb-5 flex flex-wrap gap-2" aria-label="Followed channels">
    {#each channels as channel (channel.accountId)}
      <li><a class="btn btn-sm btn-neutral" href={`/channel/${channel.accountId}`}>{channelDisplayName(channel)}</a></li>
    {/each}
  </ul>
{:else if !error}
  <p class="mb-4 text-sm text-base-content/60">Follow channels from their channel pages to see their videos here.</p>
{/if}
{#if error}<p role="alert" class="mb-4 text-sm text-error">{error}</p>{/if}
