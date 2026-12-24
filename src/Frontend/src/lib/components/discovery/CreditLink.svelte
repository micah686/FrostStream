<script lang="ts">
  import { listAccounts } from '#lib/api/accounts.js';

  let { name, platform, artist = false, ownerId }: {
    name: string; platform?: string; artist?: boolean; ownerId?: number;
  } = $props();

  const fallback = $derived(artist
    ? `/search?q=${encodeURIComponent(`artist:"${name.replaceAll('"', '')}"`)}`
    : `/search?q=${encodeURIComponent(name)}`);
  let channel = $state<number | null>(null);
  const href = $derived(channel === null ? fallback : `/channel/${channel}`);

  $effect(() => {
    const current = name.trim();
    const provider = platform;
    channel = null;
    let active = true;
    const normalized = current.toLowerCase().replace(/^@/, '');
    if (normalized) {
      void listAccounts({ query: current.replace(/^@/, ''), platform: provider, pageSize: 20 }).then(({ items, hasMore }) => {
        if (!active) return;
        const exact = items.filter((account) => [account.accountName, account.accountHandle]
          .some((value) => value?.trim().toLowerCase().replace(/^@/, '') === normalized));
        if (!hasMore && exact.length === 1 && exact[0].accountId !== ownerId) channel = exact[0].accountId;
      }).catch(() => {});
    }
    return () => { active = false; };
  });
</script>

<a {href} class="link-hover rounded-full bg-base-300/80 px-2.5 py-0.5 text-xs font-medium">{name}</a>
