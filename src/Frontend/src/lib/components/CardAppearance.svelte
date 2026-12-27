<script lang="ts">
  import { saveAppearance, viewing } from '#lib/viewing.svelte.js';
  $effect(saveAppearance);
</script>

<section class="mt-8 space-y-3" aria-labelledby="media-appearance">
  <h2 id="media-appearance" class="font-bold">Video cards</h2>
  <div class="flex flex-wrap gap-4">
    <label class="space-y-1 text-sm">
      <span class="block">Card density</span>
      <select class="select" bind:value={viewing.appearance.density}>
        <option value="compact">Compact</option>
        <option value="comfortable">Comfortable</option>
        <option value="large">Large</option>
      </select>
    </label>
    <label class="space-y-1 text-sm">
      <span class="block">Watched videos</span>
      <select class="select" bind:value={viewing.appearance.watched}>
        <option value="dim">Dim</option>
        <option value="check">Show checkmark</option>
        <option value="hide">Hide</option>
        <option value="normal">Normal</option>
      </select>
    </label>
  </div>
</section>
