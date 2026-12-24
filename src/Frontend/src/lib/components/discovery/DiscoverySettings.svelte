<script lang="ts">
  import { discovery, discoveryHistory, saveDiscovery } from '#lib/discovery.svelte.js';

  $effect(saveDiscovery);
</script>

<section id="discovery" class="mt-8 space-y-4 scroll-mt-20" aria-labelledby="discovery-title">
  <h2 id="discovery-title" class="text-lg font-bold">Discovery and browsing</h2>
  <label class="flex items-center gap-2 text-sm">
    <input type="checkbox" class="checkbox checkbox-sm" bind:checked={discovery.hideWatched} /> Hide watched videos
  </label>
  <div class="flex flex-wrap gap-4">
    <label class="block text-sm">In-progress videos
      <select class="select block" bind:value={discovery.inProgress}>
        <option value="inline">Keep in browsing order</option>
        <option value="continue">Only in Continue Watching</option>
      </select>
    </label>
    <label class="block text-sm">Shorts in browsing views
      <select class="select block" bind:value={discovery.shorts}>
        <option value="show">Show everywhere</option>
        <option value="hide">Hide from browsing</option>
        <option value="selected">Only allow selected channels</option>
      </select>
    </label>
  </div>
  <label class="flex items-center gap-2 text-sm">
    <input type="checkbox" class="checkbox checkbox-sm" bind:checked={discovery.alternativeBranding} />
    Use archived DeArrow titles and thumbnails when available
  </label>
  {#if discoveryHistory.error}<p role="alert" class="text-sm text-error">{discoveryHistory.error}</p>{/if}
</section>
