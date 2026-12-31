import { isShort } from '#lib/discovery.svelte.js';
import type { MediaIdentity } from '#lib/personalLibrary.svelte.js';
import type { WatchState } from '#lib/api/watchState.js';

export const contentTypes = {
  all: 'All formats', video: 'Videos', audio: 'Audio', short: 'Shorts', live: 'Archived livestreams'
};
export const watchedStates = {
  all: 'All', unwatched: 'Unwatched', progress: 'In progress', completed: 'Completed'
};

export function contentType(media: MediaIdentity): Exclude<keyof typeof contentTypes, 'all'> {
  if (media.audioOnly) return 'audio';
  if (media.wasLive) return 'live';
  return isShort(media) ? 'short' : 'video';
}

export function watchedState(state?: WatchState | null): Exclude<keyof typeof watchedStates, 'all'> {
  if (state?.completed) return 'completed';
  return (state?.positionSeconds ?? 0) > 0 ? 'progress' : 'unwatched';
}

export function groupByDate<T>(items: T[], dateFor: (item: T) => string | null | undefined) {
  const today = new Date();
  today.setHours(0, 0, 0, 0);
  const yesterday = new Date(today);
  yesterday.setDate(today.getDate() - 1);
  const week = new Date(today);
  week.setDate(today.getDate() - ((today.getDay() + 6) % 7));
  const sections = { Today: [] as T[], Yesterday: [] as T[], 'This Week': [] as T[], Earlier: [] as T[] };
  for (const item of items) {
    const time = Date.parse(dateFor(item) ?? '');
    const section = time >= +today ? 'Today' : time >= +yesterday ? 'Yesterday' : time >= +week ? 'This Week' : 'Earlier';
    sections[section].push(item);
  }
  return Object.entries(sections).filter(([, group]) => group.length);
}
