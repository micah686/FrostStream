<script lang="ts">
  import { page } from '$app/state';
  import { playbackDefaults, readPlaybackPreferences, savePlaybackPreferences } from '#lib/playbackPreferences.js';

  let preferences = $state({ ...playbackDefaults });
  let status = $state('');
  $effect(() => {
    preferences = readPlaybackPreferences(page.data.user.subject);
    status = '';
  });

  function save(event: SubmitEvent) {
    event.preventDefault();
    try {
      savePlaybackPreferences(page.data.user.subject, $state.snapshot(preferences));
      status = 'Playback preferences saved.';
    } catch {
      status = 'Playback preferences could not be saved in this browser.';
    }
  }
</script>

<section class="mx-auto max-w-3xl">
  <h1 class="text-2xl font-bold">Playback</h1>
  <p class="mt-2 text-sm text-base-content/70">These preferences apply to your profile in this browser.</p>
  <form class="mt-5 space-y-5" onsubmit={save} oninput={() => status = ''}>
    <fieldset class="fieldset rounded-box border border-base-300 p-4">
      <legend class="fieldset-legend">Playback controls</legend>
      <div class="grid gap-4 sm:grid-cols-2">
        <label>Seek backward (seconds)
          <input class="input mt-1 w-full" type="number" min="1" max="120" required bind:value={preferences.seekBackward} />
        </label>
        <label>Seek forward (seconds)
          <input class="input mt-1 w-full" type="number" min="1" max="120" required bind:value={preferences.seekForward} />
        </label>
      </div>
      <label class="label mt-2">
        <input class="checkbox checkbox-sm" type="checkbox" bind:checked={preferences.confirmNext} />
        Require confirmation before autoplay advances
      </label>
      <label class="label">
        <input class="checkbox checkbox-sm" type="checkbox" bind:checked={preferences.skipSponsors} />
        Automatically skip archived SponsorBlock segments
      </label>
    </fieldset>
    <fieldset class="fieldset rounded-box border border-base-300 p-4">
      <legend class="fieldset-legend">Track languages</legend>
      <p class="text-base-content/70">Enter a language code such as en, es, or pt-BR. Leave it blank to use the player default.</p>
      <div class="grid gap-4 sm:grid-cols-2">
        <label>Preferred subtitle language
          <input class="input mt-1 w-full" maxlength="35" bind:value={preferences.subtitleLanguage} />
        </label>
        <label>Preferred audio language
          <input class="input mt-1 w-full" maxlength="35" bind:value={preferences.audioLanguage} />
        </label>
      </div>
    </fieldset>
    <fieldset class="fieldset rounded-box border border-base-300 p-4">
      <legend class="fieldset-legend">Subtitle appearance</legend>
      <div class="grid gap-4 sm:grid-cols-2">
        <label>Font
          <select class="select mt-1 w-full" bind:value={preferences.subtitleFont}>
            <option value="sans-serif">Sans serif</option>
            <option value="serif">Serif</option>
            <option value="monospace">Monospace</option>
          </select>
        </label>
        <label>Size (%)
          <input class="input mt-1 w-full" type="number" min="50" max="250" required bind:value={preferences.subtitleSize} />
        </label>
        <label>Text color
          <input class="input mt-1 w-full" type="color" bind:value={preferences.subtitleColor} />
        </label>
        <label>Background color
          <input class="input mt-1 w-full" type="color" bind:value={preferences.subtitleBackground} />
        </label>
        <label>Vertical position
          <select class="select mt-1 w-full" bind:value={preferences.subtitlePosition}>
            <option value="auto">Track default</option>
            <option value="top">Top</option>
            <option value="middle">Middle</option>
            <option value="bottom">Bottom</option>
          </select>
        </label>
      </div>
    </fieldset>
    <button class="btn" type="submit">Save preferences</button>
    {#if status}<p role="status" class="text-sm">{status}</p>{/if}
  </form>
</section>
