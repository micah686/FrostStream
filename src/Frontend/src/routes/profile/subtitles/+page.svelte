<script lang="ts">
  import { playbackPreferences as prefs, savePlaybackPreferences, subtitleFonts } from '#lib/playbackPreferences.svelte.js';

  function saveAfterBinding() {
    queueMicrotask(savePlaybackPreferences);
  }
</script>

<svelte:head><title>Subtitle settings · FrostStream</title></svelte:head>

<div class="mx-auto max-w-4xl space-y-5">
  <h2 class="text-2xl font-bold">Subtitles</h2>
  <section class="space-y-3 rounded-box bg-base-200 p-5">
    <h3 class="font-semibold">Language</h3>
    <label class="grid gap-1 text-sm">
      Preferred subtitles
      <input class="input w-full" placeholder="e.g. en, es, pt-BR" maxlength="35"
        bind:value={prefs.subtitleLanguage} onchange={saveAfterBinding} />
    </label>
    <p class="text-sm text-base-content/70">Use a language code or leave the field blank to use the player's default.</p>
  </section>
  <section id="subtitles" class="space-y-4 rounded-box bg-base-200 p-5">
    <h3 class="font-semibold">Appearance</h3>
    <label class="flex items-center gap-2 text-sm">
      <input type="checkbox" class="toggle toggle-sm" bind:checked={prefs.customSubtitles} onchange={saveAfterBinding} />
      Customize subtitles
    </label>
    <fieldset disabled={!prefs.customSubtitles} class="grid gap-4 sm:grid-cols-3">
      <label class="grid gap-1 text-sm">
        Font
        <select class="select w-full" bind:value={prefs.subtitleFont} onchange={saveAfterBinding}>
          {#each subtitleFonts as font}<option value={font}>{font}</option>{/each}
        </select>
      </label>
      <label class="grid gap-1 text-sm">
        Size (%)
        <input class="input w-full" type="number" min="50" max="200" step="10" value={prefs.subtitleSize}
          onchange={(event) => {
            prefs.subtitleSize = Math.min(200, Math.max(50, event.currentTarget.valueAsNumber || 100));
            event.currentTarget.value = String(prefs.subtitleSize);
            savePlaybackPreferences();
          }} />
      </label>
      <label class="grid gap-1 text-sm">
        Position
        <select class="select w-full" bind:value={prefs.subtitlePosition} onchange={saveAfterBinding}>
          <option value="original">Original</option>
          <option value="top">Top</option>
          <option value="bottom">Bottom</option>
        </select>
      </label>
      <label class="grid gap-1 text-sm">
        Text color
        <input class="input w-full" type="color" bind:value={prefs.subtitleColor} onchange={saveAfterBinding} />
      </label>
      <label class="grid gap-1 text-sm">
        Background color
        <input class="input w-full" type="color" bind:value={prefs.subtitleBackground} onchange={saveAfterBinding} />
      </label>
      <label class="grid gap-1 text-sm">
        Background opacity ({prefs.subtitleOpacity}%)
        <input class="range range-sm my-2 w-full" type="range" min="0" max="100" bind:value={prefs.subtitleOpacity}
          onchange={saveAfterBinding} />
      </label>
    </fieldset>
    <figure class={['relative flex min-h-32 justify-center rounded-box bg-neutral p-4 text-center text-neutral-content',
      prefs.customSubtitles && prefs.subtitlePosition === 'top' ? 'items-start' : 'items-end']}>
      <span class="max-w-full break-words rounded px-2 py-0.5"
        style:font-family={prefs.customSubtitles ? prefs.subtitleFont : undefined}
        style:font-size={prefs.customSubtitles ? prefs.subtitleSize + '%' : undefined}
        style:color={prefs.customSubtitles ? prefs.subtitleColor : undefined}
        style:background-color={prefs.customSubtitles
          ? `color-mix(in srgb, ${prefs.subtitleBackground} ${prefs.subtitleOpacity}%, transparent)`
          : 'rgba(0,0,0,.75)'}>Sample subtitle text</span>
    </figure>
  </section>

</div>
