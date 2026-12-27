<script lang="ts">
  import { translate } from '#lib/household.js';
  import { page } from '$app/state';
  import { afterNavigate } from '$app/navigation';
  import type { Snippet } from 'svelte';
  import { switchProfile } from '#lib/authentication.js';
  import { logout } from '#lib/api/http.js';
  import {
    Bell, ChartColumn, ChevronDown, Clock, CloudUpload, Cookie, Database,
    FileInput, FileSearch, KeyRound, ListMusic, LogOut, Palette, Play, Server,
    SlidersHorizontal, SlidersVertical, Tag, Tags, User, Users, Wrench
  } from '@lucide/svelte';

  let { data, children }: { data: import('../../routes/$types').LayoutData; children: Snippet } = $props();

  interface Item {
    label: string;
    icon: typeof User;
    href?: string;
  }

  const overview = { label: 'Overview', icon: User, href: '/settings' };
  const groups: { label: string; items: Item[] }[] = $derived([
    { label: 'Library', items: [
      { label: 'Playlists', icon: ListMusic, href: '/profile/playlists' },
      { label: 'Notes', icon: FileSearch, href: '/profile/notes' },
      { label: 'Tags', icon: Tags }
    ] },
    { label: 'Archiving', items: [
      { label: 'Config sets', icon: SlidersHorizontal, href: '/profile/config-sets' },
      { label: 'Option presets', icon: SlidersVertical, href: '/profile/option-presets' },
      { label: 'Cookie management', icon: Cookie, href: '/profile/cookie-management' }
    ] },
    { label: 'Experience', items: [
      { label: 'Appearance', icon: Palette, href: '/profile/appearance' },
      { label: 'Data transfer', icon: SlidersHorizontal, href: '/profile/transfer' },
      { label: 'Notifications', icon: Bell, href: '/profile/notifications' },
      { label: 'Playback', icon: Play, href: '/profile/playback' }
    ] },
    { label: 'Administration', items: [
      ...(data.canManageAuthentication ? [{ label: 'Authentication', icon: KeyRound, href: '/admin/authentication' }] : []),
      { label: 'Storage', icon: Database, href: '/admin/storage' },
      { label: 'Archive rules', icon: SlidersHorizontal, href: '/admin/archive' },
      ...(data.accessManagementEnabled ? [{ label: 'Access control', icon: KeyRound, href: '/admin/access-control' }] : []),
      { label: 'Metadata', icon: Tag, href: '/admin/metadata' },
      { label: 'Import', icon: FileInput, href: '/admin/import' }
    ] },
    { label: 'System', items: [
      { label: 'Statistics', icon: ChartColumn, href: '/admin/stats' },
      ...(data.singleUser ? [] : [{ label: 'User viewing insights', icon: ChartColumn, href: '/admin/viewing-insights' }]),
      { label: 'System overview', icon: Server, href: '/admin/system' },
      { label: 'Workers', icon: Server, href: '/admin/workers' },
      { label: 'Media tools', icon: Wrench, href: '/admin/media-tools' },
      ...(data.lite ? [] : [{ label: 'Backups', icon: CloudUpload, href: '/admin/backups' }]),
      { label: 'Schedules', icon: Clock, href: '/admin/schedules' }
    ] }
  ]);

  const path = $derived(page.url.pathname.replace(/^\/profile\/notification-providers(\/|$)/, '/profile/notifications$1'));
  const current = $derived(groups.flatMap(group => group.items).find(
    item => item.href && (path === item.href || path.startsWith(item.href + '/'))
  ) ?? overview);
  let expanded = $state(false);
  afterNavigate(() => { expanded = false; });
</script>

<svelte:head><title>Settings · FrostStream</title></svelte:head>

{#snippet entry(item: Item)}
  {@const Icon = item.icon}
  {#if item.href}
    <a href={item.href} aria-current={current === item ? 'page' : undefined}
      class={['flex items-center gap-2.5 rounded-field px-3 py-2 text-sm font-medium',
        current === item ? 'bg-primary text-primary-content' : 'text-base-content/80 hover:bg-base-200']}>
      <Icon class="size-4 shrink-0" />{translate(data.preferences?.language,item.label)}
    </a>
  {:else}
    <span class="flex items-center gap-2.5 px-3 py-2 text-sm text-base-content/60">
      <Icon class="size-4" />{translate(data.preferences?.language,item.label)}
      <span class="badge badge-sm badge-ghost ml-auto">Planned</span>
    </span>
  {/if}
{/snippet}

<section aria-labelledby="settings-title">
  <header class="flex flex-wrap items-center justify-between gap-3">
    <div>
      <h1 id="settings-title" class="text-2xl font-bold tracking-tight">Settings</h1>
      <p class="mt-1 text-sm text-base-content/60">
        {data.user.name} · {data.canManageAuthentication ? 'Administrator' : 'Signed in'}
        {#if !data.lite && path.startsWith('/admin/')} · Server-wide settings require Owner{/if}
      </p>
    </div>
    <div class="flex flex-wrap gap-2">
      {#if data.canSwitch}
        <button class="btn btn-sm btn-outline" onclick={() => switchProfile(data.loginMode)}>
          <Users class="size-4" /> Switch profile
        </button>
      {/if}
      {#if data.canLogout}
        <button class="btn btn-sm btn-neutral" onclick={() => void logout()}>
          <LogOut class="size-4" /> Sign out
        </button>
      {/if}
    </div>
  </header>
  <div class="mt-6 grid grid-cols-1 gap-6 xl:grid-cols-[15rem_minmax(0,1fr)]">
    <div>
      <button class="btn w-full justify-between xl:hidden" aria-expanded={expanded}
        aria-controls="settings-menu" onclick={() => expanded = !expanded}>
        {translate(data.preferences?.language,'Settings')} / {translate(data.preferences?.language,current.label)} <ChevronDown class={['size-4', expanded && 'rotate-180']} />
      </button>
      <nav id="settings-menu" aria-label="Settings sections" class={['mt-2 xl:mt-0 xl:block', !expanded && 'hidden']}>
        {@render entry(overview)}
        {#each groups as group}
          <h2 class="mb-1 mt-4 px-3 text-xs font-semibold uppercase tracking-wide text-base-content/60">{translate(data.preferences?.language,group.label)}</h2>
          {#each group.items as item}
            {@render entry(item)}
          {/each}
        {/each}
      </nav>
    </div>
    <div class="min-w-0 space-y-5">
      {@render children()}
    </div>
  </div>
</section>
