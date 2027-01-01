<script lang="ts">
  import { page } from '$app/state';
  import { logout } from '#lib/api/http.js';
  import { Search, LogOut } from '@lucide/svelte';
  import type { Snippet } from 'svelte';

  let { data, children }: { data: any; children: Snippet } = $props();
  let query = $state('');
  const groups = $derived([
    { label: 'Profile', items: [
      { label: 'Overview', href: '/profile', keywords: 'account' },
      { label: 'Personal tags', href: '/profile/tags', keywords: 'color videos channels automatic tagging rules' }
    ] },
    { label: 'Library', items: [
      { label: 'Playlists', href: '/profile/playlists', keywords: 'videos' },
      { label: 'Notes', href: '/profile/notes', keywords: 'annotations' },
      { label: 'Config sets', href: '/profile/config-sets', keywords: 'download configuration' },
      { label: 'Option presets', href: '/profile/option-presets', keywords: 'download options' },
      { label: 'Cookie management', href: '/profile/cookie-management', keywords: 'cookies authentication' },
      { label: 'Import', href: '/admin/import', keywords: 'library' },
      { label: 'Metadata', href: '/admin/metadata', keywords: 'library' }
    ] },
    { label: 'Experience', items: [
      { label: 'Appearance', href: '/profile/appearance', keywords: 'theme' },
      { label: 'Playback', href: '/profile/playback', keywords: 'subtitles audio languages seek autoplay sponsorblock' },
      { label: 'Notifications', href: '/profile/notifications', keywords: 'providers alerts' }
    ] },
    { label: 'Administration', items: [
      ...(data.canManageAuthentication ? [{ label: 'Authentication', href: '/admin/authentication', keywords: 'sign in login' }] : []),
      ...(data.accessManagementEnabled ? [{ label: 'Access control', href: '/admin/access-control', keywords: 'permissions users' }] : []),
      { label: 'Storage', href: '/admin/storage', keywords: 'media disks' },
      ...(!data.lite ? [{ label: 'Backups', href: '/admin/backups', keywords: 'restore' }] : [])
    ] },
    { label: 'System', items: [
      { label: 'Statistics', href: '/admin/stats', keywords: 'status' },
      { label: 'Workers', href: '/admin/workers', keywords: 'jobs' },
      { label: 'Media tools', href: '/admin/media-tools', keywords: 'processing' },
      { label: 'Schedules', href: '/admin/schedules', keywords: 'jobs' }
    ] }
  ].map(group => ({ ...group, items: group.items.filter(item => `${group.label} ${item.label} ${item.keywords}`.toLowerCase().includes(query.trim().toLowerCase())) })));
  function isActive(href: string) {
    const path = page.url.pathname;
    return path === href || (href !== '/profile' && path.startsWith(`${href}/`)) ||
      (href === '/profile/notifications' && path.startsWith('/profile/notification-providers'));
  }
</script>

<svelte:head><title>Settings · FrostStream</title></svelte:head>
<section class="min-h-[calc(100vh-7rem)]" aria-labelledby="settings-title">
  <div class="flex flex-wrap items-start justify-between gap-4">
    <div><h1 id="settings-title" class="text-2xl font-bold tracking-tight">Settings</h1><p class="mt-2 text-sm text-base-content/60">{data.user.name} · FrostStream</p></div>
    {#if data.canLogout}<button class="btn btn-sm btn-neutral text-xs" onclick={() => void logout()}><LogOut class="mr-1.5 h-4 w-4" />Sign out</button>{/if}
  </div>
  <div class="mt-6 grid gap-6 xl:grid-cols-[16rem_minmax(0,1fr)]">
    <aside aria-label="Settings sections">
      <label class="input input-sm flex w-full items-center gap-2"><Search class="h-4 w-4 opacity-60" /><span class="sr-only">Search settings</span><input type="search" class="grow" placeholder="Search settings" bind:value={query} /></label>
      <nav class="mt-4 space-y-4" aria-label="Settings navigation">
        {#each groups as group}
          {#if group.items.length}
            <div><h2 class="px-3 text-xs font-semibold uppercase tracking-wide text-base-content/50">{group.label}</h2>
              <div class="mt-1 space-y-1">{#each group.items as item}<a href={item.href} aria-current={isActive(item.href) ? 'page' : undefined} class={["block rounded-field px-3 py-2 text-sm font-medium", isActive(item.href) ? "bg-primary text-primary-content" : "hover:bg-base-200"]}>{item.label}</a>{/each}</div>
            </div>
          {/if}
        {/each}
        {#if groups.every(group => group.items.length === 0)}<p class="px-3 text-sm text-base-content/60">No settings found.</p>{/if}
      </nav>
    </aside>
    <div class="min-w-0 space-y-5">{@render children()}</div>
  </div>
</section>
