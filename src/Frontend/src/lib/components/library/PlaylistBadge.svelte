<script lang="ts">
  import { Film, Heart, ListMusic, Music, Star } from '@lucide/svelte';
  import { playlistPreferences } from '#lib/personalLibrary.svelte.js';

  let { id }: { id: string } = $props();
  const icons = { list: ListMusic, music: Music, star: Star, film: Film, heart: Heart };
  const colors = {
    default: 'bg-neutral text-neutral-content', red: 'bg-red-800 text-white', blue: 'bg-blue-800 text-white',
    green: 'bg-green-800 text-white', violet: 'bg-violet-800 text-white'
  };
  const prefs = $derived(playlistPreferences(id));
  const Icon = $derived(icons[prefs?.icon ?? 'list'] ?? ListMusic);
</script>

<span class={['inline-grid size-7 shrink-0 place-items-center rounded', colors[prefs?.color ?? 'default']]}>
  <Icon class="size-4" aria-hidden="true" />
</span>
