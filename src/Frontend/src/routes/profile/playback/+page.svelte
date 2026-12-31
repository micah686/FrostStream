<script lang="ts">
  import {
    playbackModes, savePlaybackModes, playbackPreferences as prefs, savePlaybackPreferences, sponsorAction, sponsorCategories, sponsorColor,
    type SponsorAction, type SponsorCategory
  } from '#lib/playbackPreferences.svelte.js';

  function saveAfterBinding() {
    queueMicrotask(savePlaybackPreferences);
  }
</script>

<svelte:head><title>Playback settings · FrostStream</title></svelte:head>

<div class="mx-auto max-w-4xl space-y-5">
  <h1 class="text-2xl font-bold">Playback</h1>
  <section class="space-y-4 rounded-box bg-base-200 p-5">
    <h2 class="font-semibold">Audio and playback order</h2>
    <div class="grid gap-4 sm:grid-cols-2">
      <label class="grid gap-1 text-sm">
        Preferred audio
        <input class="input w-full" placeholder="e.g. en, es, ja" maxlength="35"
          bind:value={prefs.audioLanguage} onchange={saveAfterBinding} />
      </label>
      <label class="grid gap-1 text-sm">
        Playback direction
        <select class="select w-full" bind:value={prefs.direction} onchange={saveAfterBinding}>
          <option value="forward">Forward</option>
          <option value="reverse">Reverse</option>
        </select>
      </label>
    </div>
    <p class="text-sm text-base-content/70">Use a language code. Leave a language blank to use the player's default.</p>
  </section>

  <section id="subtitles" class="space-y-3 rounded-box bg-base-200 p-5">
    <h2 class="font-semibold">Subtitles</h2>
    <a class="btn btn-sm" href="/profile/subtitles">Subtitle language and appearance</a>
  </section>

  <section class="space-y-3 rounded-box bg-base-200 p-5">
    <h2 class="font-semibold">Player defaults</h2>
    <div class="grid gap-3 sm:grid-cols-2">
      {#each [
        ['autoplay', 'Autoplay next video'], ['confirmNext', 'Ask before playing the next video'],
        ['repeat', 'Repeat current video'], ['shuffle', 'Shuffle related or playlist videos']
      ] as [key, label]}
        <label class="flex items-center gap-2 text-sm">
          <input type="checkbox" class="checkbox checkbox-sm" bind:checked={playbackModes[key as keyof typeof playbackModes]}
            onchange={() => queueMicrotask(savePlaybackModes)} /> {label}
        </label>
      {/each}
    </div>
    <p class="text-sm text-base-content/70">Repeat takes precedence over autoplay.</p>
  </section>

  <section id="sponsorblock" class="space-y-4 rounded-box bg-base-200 p-5">
    <div class="flex flex-wrap items-center justify-between gap-2">
      <h2 class="font-semibold">SponsorBlock</h2>
      <button type="button" class="btn btn-sm btn-ghost" disabled={!Object.keys(prefs.sponsorColors).length}
        onclick={() => { prefs.sponsorColors = {}; savePlaybackPreferences(); }}>Reset marker colors</button>
    </div>
    <div class="grid gap-4 sm:grid-cols-2">
      {#each Object.entries(sponsorCategories) as [category, label] (category)}
        <div class="flex items-end gap-2">
          <label class="grid min-w-0 flex-1 gap-1 text-sm">
            {label}
            <select class="select w-full" value={sponsorAction(category as SponsorCategory)}
              onchange={(event) => {
                prefs.sponsorActions[category as SponsorCategory] = event.currentTarget.value as SponsorAction;
                savePlaybackPreferences();
              }}>
              {#if category !== 'chapter' && category !== 'poi_highlight'}<option value="skip">Skip</option>{/if}
              <option value="marker">Show marker</option>
              <option value="ignore">Ignore</option>
            </select>
          </label>
          <input class="input w-12 shrink-0 p-1" type="color" aria-label={`${label} marker color`}
            value={sponsorColor(category as SponsorCategory)} onchange={(event) => {
              prefs.sponsorColors[category as SponsorCategory] = event.currentTarget.value;
              savePlaybackPreferences();
            }} />
        </div>
      {/each}
    </div>
  </section>
</div>
