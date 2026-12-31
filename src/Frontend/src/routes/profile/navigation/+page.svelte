<script lang="ts">
  import { page } from '$app/state';
  import { ArrowDown, ArrowUp } from '@lucide/svelte';
  import { translate } from '#lib/household.js';
  import { groups, sidebarLabels, type Group } from '#lib/sidebar.js';
  import { sidebarState, moveSidebarEntry, resetSidebar, toggleSidebarGroup } from '#lib/sidebarPreferences.svelte.js';

  const label = (value: string) => translate(page.data.preferences?.language, value);
  const layout = $derived(sidebarState.layout);
  let notice = $state('');

  function move(href: string, group: Group, index: number) {
    moveSidebarEntry(href, group, index);
    notice = `${label(sidebarLabels[href])} moved to ${label(group)}.`;
  }
</script>

<svelte:head><title>Navigation settings · FrostStream</title></svelte:head>

<section class="space-y-4" aria-labelledby="navigation-settings-title">
  <div class="flex flex-wrap items-center justify-between gap-3">
    <h2 id="navigation-settings-title" class="text-2xl font-bold">Navigation</h2>
    <button type="button" class="btn btn-sm" onclick={() => {
      resetSidebar();
      notice = 'Default navigation restored.';
    }}>Reset to defaults</button>
  </div>
  <p class="text-sm text-base-content/70">Reorder links, move them between sections, or move them to More. Changes apply to the sidebar immediately.</p>
  <p role="status" class="sr-only">{notice}</p>

  {#each groups as group (group)}
    {@const entries = layout.order[group]}
    <section class="rounded-box border border-base-300 bg-base-100 p-4" aria-label={label(group)}>
      <div class="flex flex-wrap items-center justify-between gap-2">
        <h3 class="font-semibold">{label(group)}</h3>
        {#if group !== 'Home'}
          <label class="flex items-center gap-2 text-sm">
            <input type="checkbox" class="checkbox checkbox-sm" checked={!layout.collapsed.includes(group)}
              aria-label={`Expand ${label(group)} in sidebar`} onchange={() => toggleSidebarGroup(group)} />
            Expanded in sidebar
          </label>
        {/if}
      </div>
      <ul class="mt-2 divide-y divide-base-300">
        {#each entries as href, index (href)}
          {@const name = label(sidebarLabels[href])}
          <li class="flex flex-wrap items-center gap-2 py-2">
            <span class="min-w-24 flex-1 text-sm">{name}</span>
            <select class="select select-sm w-auto max-w-full" value={group} aria-label={`Section for ${name}`}
              onchange={(event) => move(href, event.currentTarget.value as Group, Infinity)}>
              {#each groups as target}<option value={target}>{label(target)}</option>{/each}
            </select>
            <button type="button" class="btn btn-sm btn-square btn-ghost" disabled={index === 0}
              aria-label={`Move ${name} up`} onclick={() => move(href, group, index - 1)}><ArrowUp class="size-4" /></button>
            <button type="button" class="btn btn-sm btn-square btn-ghost" disabled={index === entries.length - 1}
              aria-label={`Move ${name} down`} onclick={() => move(href, group, index + 1)}><ArrowDown class="size-4" /></button>
          </li>
        {:else}
          <li class="py-2 text-sm text-base-content/65">No links in this section.</li>
        {/each}
      </ul>
    </section>
  {/each}

  <section class="rounded-box border border-base-300 bg-base-100 p-4" aria-labelledby="navigation-favorites">
    <div class="flex flex-wrap items-center justify-between gap-2">
      <h3 id="navigation-favorites" class="font-semibold">Favorite channels</h3>
      <label class="flex items-center gap-2 text-sm">
        <input type="checkbox" class="checkbox checkbox-sm" checked={!layout.collapsed.includes('Favorites')}
          onchange={() => toggleSidebarGroup('Favorites')} />
        Expand Favorites in sidebar
      </label>
    </div>
    <a class="link mt-2 inline-block text-sm" href="/library/creators">Browse channels to manage favorites</a>
  </section>
</section>
