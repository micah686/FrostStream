import { guidKey } from '#lib/viewing.svelte.js';

const key = 'froststream:shorts-session';

export function shortsWatchUrl(mediaGuid: string) {
  return `/watch/${encodeURIComponent(mediaGuid)}?shorts=1`;
}

export function rememberShorts(ids: string[]) {
  try { sessionStorage.setItem(key, JSON.stringify(ids)); } catch { /* The watch page can rebuild the list. */ }
}

export function rememberedShorts(current: string): string[] {
  try {
    const list: unknown = JSON.parse(sessionStorage.getItem(key) ?? '[]');
    if (Array.isArray(list) && list.every(id => typeof id === 'string' && /^[a-f\d]{32}$/i.test(guidKey(id)))
        && list.some(id => guidKey(id) === guidKey(current))) return list;
  } catch {
    // The watch page can rebuild the list.
  }
  return [];
}
