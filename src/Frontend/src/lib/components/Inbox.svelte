<script lang="ts">
  import { Bell } from '@lucide/svelte';
  import { onMount } from 'svelte';
  import { getJson, sendJson } from '#lib/api/http.js';

  type Item = { id:string; subject:string; body:string; created:string; read:boolean; jobId?:string; mediaGuid?:string; eventKey:string };
  const url = '/api/user/notifications/inbox';
  let missing = $state('');
  async function openCreator(id:string) {
    try {
      const media = await getJson<{account:{accountId:number}}>(`/api/metadata/${id}`);
      if (!media.account.accountId) throw new Error();
      location.assign('/channel/'+media.account.accountId);
    } catch { missing = id; }
  }
  let dialog: HTMLDialogElement;
  let items = $state<Item[]>([]);
  let unread = $derived(items.filter(item => !item.read));
  let busy = $state(false);
  let failed = $state(false);

  async function refresh(ids?:string[]) {
    if (busy) return;
    busy = true;
    try {
      const result = ids ? await sendJson<{items:Item[]}>(url+'/read','POST',ids)
        : await getJson<{items:Item[]}>(url);
      items = result.items ?? [];
      failed = false;
    } catch { failed = true; }
    finally { busy = false; }
  }

  onMount(() => {
    void refresh();
    const timer = setInterval(() => { if (!document.hidden) void refresh(); }, 30000);
    return () => clearInterval(timer);
  });
</script>

<button class="btn btn-sm btn-ghost relative" aria-label={`Notifications, ${unread.length} unread`}
  onclick={() => { dialog.showModal(); void refresh(); }}>
  <Bell class="size-4" />
  {#if unread.length}<span class="badge badge-xs badge-primary absolute -right-1 -top-1">{unread.length}</span>{/if}
</button>
<dialog class="modal" bind:this={dialog}>
  <div class="modal-box max-h-[80vh]">
    <div class="flex items-center gap-2">
      <h2 class="text-xl font-bold grow">Notifications</h2>
      <button class="btn btn-sm" disabled={busy || !unread.length} onclick={() => refresh(unread.map(x => x.id))}>Mark all read</button>
      <button class="btn btn-sm btn-ghost" aria-label="Close" onclick={() => dialog.close()}>✕</button>
    </div>
    <a class="link text-sm" href="/profile/notifications" onclick={() => dialog.close()}>Notification settings</a>
    {#if failed}<p role="alert">Could not sync notifications.</p>{/if}
    {#each items as item (item.id)}
      <article class="border-t border-base-300 py-4 text-sm wrap-anywhere">
        <strong class:text-primary={!item.read}>{item.subject}</strong>
        <p class="text-xs opacity-65">{new Date(item.created).toLocaleString()}</p>
        <p class="my-2">{item.body}</p>
        <div class="flex gap-3 items-center">
          {#if item.jobId}<a class="link" href={`/jobs?job=${item.jobId}`} data-sveltekit-reload>Job</a>{/if}
          {#if item.mediaGuid}
            <a class="link" href={`/watch/${item.mediaGuid}`} onclick={() => dialog.close()}>Watch</a>
            <button class="link" onclick={() => openCreator(item.mediaGuid!)}>Creator</button>
            {#if missing === item.mediaGuid}<span>Creator unavailable</span>{/if}
          {/if}
          {#if !item.read}<button class="btn btn-xs ml-auto" disabled={busy} onclick={() => refresh([item.id])}>Mark read</button>{/if}
        </div>
      </article>
    {:else}
      {#if !failed}
      <p class="py-6">{busy ? 'Loading…' : 'No notifications yet.'}</p>{/if}
    {/each}
  </div>
  <form method="dialog" class="modal-backdrop"><button>Close</button></form>
</dialog>
