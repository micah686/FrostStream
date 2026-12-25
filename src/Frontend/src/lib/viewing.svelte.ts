import { browser } from '$app/env';
import { playbackPreferences } from '#lib/playbackPreferences.svelte.js';
import { deleteNote, saveNote, searchNotes } from '#lib/api/notes.js';

export interface QueueItem {
  mediaGuid: string;
  title: string;
}

export interface SavedVideo extends QueueItem {
  id: string;
  creator: string;
  createdAt: string | null;
  seconds: number;
  name: string;
}

function read<T>(key: string, fallback: T, session = false): T {
  if (!browser) return fallback;
  try {
    return JSON.parse((session ? sessionStorage : localStorage).getItem(key) ?? 'null') ?? fallback;
  } catch {
    return fallback;
  }
}

function write(key: string, value: unknown, session = false) {
  if (!browser) return;
  try {
    (session ? sessionStorage : localStorage).setItem(key, JSON.stringify(value));
  } catch {
    // The current page still works when browser storage is unavailable.
  }
}

const queueKey = 'froststream:queue';
const privateKey = 'froststream:private-viewing';
const appearanceKey = 'froststream:card-appearance';

export const viewing = $state({
  queue: read<QueueItem[]>(queueKey, [], true),
  privateMode: read(privateKey, false, true),
  appearance: read<{ density: 'compact' | 'comfortable' | 'large'; watched: 'dim' | 'check' | 'hide' | 'normal' }>(
    appearanceKey, { density: 'comfortable', watched: 'check' }
  ),
  savedRevision: 0
});

export const gridClasses = {
  compact: 'grid gap-3 grid-cols-2 md:grid-cols-3 lg:grid-cols-4 xl:grid-cols-5 2xl:grid-cols-6',
  comfortable: 'grid gap-5 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4 2xl:grid-cols-5',
  large: 'grid gap-6 md:grid-cols-2 xl:grid-cols-3'
};

export function saveAppearance() {
  write(appearanceKey, viewing.appearance);
}

export function togglePrivateViewing() {
  viewing.privateMode = !viewing.privateMode;
  write(privateKey, viewing.privateMode, true);
}

export const guidKey = (id: string) => id.replaceAll('-', '').toLowerCase();

export function setQueue(items: QueueItem[]) {
  viewing.queue = items;
  write(queueKey, items, true);
}

export function enqueue(item: QueueItem, next = false) {
  const remaining = viewing.queue.filter((entry) => guidKey(entry.mediaGuid) !== guidKey(item.mediaGuid));
  const insertFirst = next && playbackPreferences.direction === 'forward';
  setQueue(insertFirst ? [item, ...remaining] : [...remaining, item]);
}

export function dequeue(guid: string) {
  setQueue(viewing.queue.filter((item) => guidKey(item.mediaGuid) !== guidKey(guid)));
}

export function timestamp(seconds: number): string {
  const whole = Math.floor(Math.max(0, seconds));
  const minutes = Math.floor(whole / 60);
  const remainder = String(whole % 60).padStart(2, '0');
  if (minutes < 60) return `${minutes}:${remainder}`;
  return `${Math.floor(minutes / 60)}:${String(minutes % 60).padStart(2, '0')}:${remainder}`;
}

export function parseTimestamp(value: string): number | null {
  const parts = value.trim().split(':');
  if (parts.length > 3 || !parts.every((part) => /^\d+$/.test(part))) return null;
  if (parts.slice(1).some((part) => Number(part) >= 60)) return null;
  const seconds = parts.reduce((total, part) => total * 60 + Number(part), 0);
  return Number.isSafeInteger(seconds) ? seconds : null;
}

export async function listSavedVideos(type: 'watch-later' | 'bookmark', bookmarkMediaGuid?: string): Promise<SavedVideo[]> {
  const items: SavedVideo[] = [];
  for (let page = 1; ; page++) {
    const result = await searchNotes({ targetType: type, page, pageSize: 100, bookmarkMediaGuid });
    for (const entry of result.items) {
      try {
        const data = JSON.parse(entry.note);
        if (typeof data.title !== 'string' || typeof data.name !== 'string'
          || typeof data.creator !== 'string' || !Number.isSafeInteger(data.seconds) || data.seconds < 0) continue;
        items.push({
          id: entry.targetId,
          mediaGuid: entry.targetId.slice(0, 32),
          title: data.title,
          creator: data.creator,
          name: data.name,
          seconds: data.seconds,
          createdAt: entry.createdAt
        });
      } catch {
        // An invalid entry should not prevent the rest of the collection from opening.
      }
    }
    if (!result.hasMore) return items;
  }
}

export async function saveVideo(
  type: 'watch-later' | 'bookmark',
  item: QueueItem & { creator: string },
  seconds = 0,
  name = '',
  bookmarkId?: string
) {
  const mediaId = guidKey(item.mediaGuid);
  let id = mediaId;
  if (type === 'bookmark') {
    id = bookmarkId ?? mediaId + Array.from(
      crypto.getRandomValues(new Uint8Array(16)),
      (byte) => byte.toString(16).padStart(2, '0')
    ).join('');
  }
  await saveNote(type, id, JSON.stringify({
    title: item.title.slice(0, 500),
    creator: item.creator.slice(0, 250),
    seconds: Math.floor(seconds),
    name
  }));
  viewing.savedRevision++;
}

export async function removeSavedVideo(type: 'watch-later' | 'bookmark', id: string) {
  await deleteNote(type, id);
  viewing.savedRevision++;
}
