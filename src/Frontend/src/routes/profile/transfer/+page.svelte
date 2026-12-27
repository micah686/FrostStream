<script lang="ts">
  import { page } from '$app/state';
  import { saveNote, searchNotes, type SavedTargetType } from '#lib/api/notes.js';
  import { discovery } from '#lib/discovery.svelte.js';
  import { playbackPreferences } from '#lib/playbackPreferences.svelte.js';
  import { normalizeSidebar, readSidebar, sidebarKey } from '#lib/sidebar.js';
  import { saveAppearance, viewing } from '#lib/viewing.svelte.js';
  import { themes } from '#lib/stores/theme.js';

  const types:SavedTargetType[] = ['library-video','library-channel','library-playlist','library-rule',
    'bookmark','watch-later','video','channel','playlist'];
  type Entry = {targetType:SavedTargetType; targetId:string; note:string};
  let busy = $state(false);
  let message = $state('');
  let files = $state<FileList>();

  async function download() {
    busy = true;
    message = '';
    try {
      const entries:Entry[] = [];
      for (const targetType of types) {
        for (let page = 1; ; page++) {
          const result = await searchNotes({targetType, page, pageSize:100});
          for (const {targetId,note} of result.items) entries.push({targetType,targetId,note});
          if (!result.hasMore) break;
        }
      }
      const data = {version:1, discovery, appearance:viewing.appearance,
        sidebar:readSidebar(page.data.user?.subject ?? ''), playback:playbackPreferences, entries,
        theme:localStorage.getItem('froststream:theme') ?? 'froststream'};
      const a = document.createElement('a');
      a.href = URL.createObjectURL(new Blob([JSON.stringify(data)], {type:'application/json'}));
      a.download = 'froststream-preferences.json';
      a.click();
      setTimeout(() => URL.revokeObjectURL(a.href),1000);
    } catch { message = 'Could not export all preferences. Please retry.'; }
    finally { busy = false; }
  }

  async function restore(file:File) {
    busy = true;
    let saved = 0;
    message = '';
    try {
      const data = JSON.parse(await file.text());
      if (data.version !== 1 || !Array.isArray(data.entries) || !themes.includes(data.theme) ||
          !data.playback || typeof data.playback !== 'object' || Array.isArray(data.playback))
        throw new Error();
      if (data.appearance && (!['compact','comfortable','large'].includes(data.appearance.density) ||
          !['dim','check','hide','normal'].includes(data.appearance.watched))) throw new Error();
      const settings = Object.fromEntries(Object.entries(discovery).map(([key,value]) => {
        const next = data.discovery[key];
        if (typeof next !== typeof value) throw new Error();
        return [key,next];
      }));
      for (const entry of data.entries) {
        if (!types.includes(entry.targetType) || typeof entry.targetId !== 'string' ||
            !/^[a-f0-9-]+$/i.test(entry.targetId) || typeof entry.note !== 'string') throw new Error();
        if (entry.targetType.startsWith('library-') || ['bookmark','watch-later'].includes(entry.targetType)) {
          const record = JSON.parse(entry.note);
          if (!record || typeof record !== 'object' || Array.isArray(record)) throw new Error();
        }
      }
      if (!confirm(`Import ${data.entries.length} records and replace matching preferences for this account and browser?`)) return;
      for (const entry of data.entries as Entry[]) {
        await saveNote(entry.targetType, entry.targetId, entry.note);
        saved++;
      }
      localStorage.setItem('froststream:discovery-preferences:'+page.data.user?.subject, JSON.stringify(settings));
      localStorage.setItem('froststream:playback-preferences', JSON.stringify(data.playback));
      if (data.sidebar) localStorage.setItem(sidebarKey(page.data.user?.subject ?? ''), JSON.stringify(normalizeSidebar(data.sidebar)));
      if (data.appearance) {
        viewing.appearance = {density:data.appearance.density, watched:data.appearance.watched};
        saveAppearance();
      }
      localStorage.setItem('froststream:theme', data.theme);
      location.reload();
    } catch { message = `Import stopped after ${saved} records. Check the file and access to the target library.`; }
    finally { busy = false; }
  }
</script>

<section class="space-y-4 max-w-xl">
  <h1 class="text-xl font-bold">Personal data transfer</h1>
  <p>Save your notes, bookmarks, watch later list, tags, library rules, playlist preferences, favorite channels, sidebar layout, card appearance, discovery settings, browser theme and playback preferences. Keep this file private.</p>
  <button class="btn btn-primary" disabled={busy} onclick={download}>Export JSON</button>
  <h2 class="font-semibold pt-4">Import preferences</h2>
  <p>Use a file from a library with matching IDs. Import overwrites matching records and keeps other items. Changes are saved one at a time. The page reloads on success.</p>
  <input class="file-input" aria-label="Preference file" type="file" accept=".json" bind:files />
  <button class="btn" disabled={busy || !files?.length} onclick={() => files?.[0] && restore(files[0])}>Import</button>
  <p role="status">{busy ? 'Working…' : message}</p>
</section>
