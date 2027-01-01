<script lang="ts">
  import { Film, Heart, ListMusic, Music, Star } from '@lucide/svelte';
  import { libraryEntry } from '#lib/personalLibrary.svelte.js';

  let { playlistId, class: className = '' }: { playlistId: string; class?: string } = $props();
  const icons = { list: ListMusic, star: Star, music: Music, film: Film, heart: Heart };
  const settings = $derived(libraryEntry('playlist', playlistId));
  const Icon = $derived(icons[settings?.icon ?? 'list']);
</script>

<Icon class={className} style={settings?.color ? `color: ${settings.color}` : undefined} />
