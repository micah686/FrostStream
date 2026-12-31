import { browser } from '$app/env';
import { listLikedMedia } from '#lib/api/mediaLikes.js';
import { listWatchHistory, onWatchStateChange, type WatchState } from '#lib/api/watchState.js';
import {
  channelPreferences, effectiveTags, hiddenVideo, personalTags, scanLibrary, type MediaIdentity
} from '#lib/personalLibrary.svelte.js';
import { guidKey } from '#lib/viewing.svelte.js';

interface DiscoverySettings {
  inboxDays: number;
  hideWatched: boolean;
  inProgress: 'inline' | 'continue';
  shorts: 'show' | 'hide' | 'selected';
  alternativeBranding: boolean;
  history: boolean;
  likes: boolean;
  tags: boolean;
  following: boolean;
}

const defaults: DiscoverySettings = {
  inboxDays: 7, hideWatched: false, inProgress: 'inline', shorts: 'show',
  alternativeBranding: false, history: true, likes: true, tags: true, following: true
};

const storageKey = 'froststream:discovery-preferences';
function readPreferences(subject: string): DiscoverySettings {
  if (browser) {
    try { return { ...defaults, ...JSON.parse(localStorage.getItem(`${storageKey}:${subject}`) ?? '{}') }; }
    catch { /* Use defaults if storage is unavailable or invalid. */ }
  }
  return { ...defaults };
}

export const discovery = $state({ ...defaults });

export function saveDiscovery() {
  if (!browser || !owner) return;
  try { localStorage.setItem(`${storageKey}:${owner}`, JSON.stringify(discovery)); }
  catch { /* The settings remain active for this page session. */ }
}

const states = $state<Record<string, WatchState>>({});
export const discoveryHistory = $state({ loading: false, error: '' });
let owner = '';
let loaded = false;
let generation = 0;

if (browser) onWatchStateChange((state) => { states[guidKey(state.mediaGuid)] = state; });

export function setDiscoveryAccount(subject: string) {
  if (owner === subject) return;
  owner = subject;
  Object.assign(discovery, subject ? readPreferences(subject) : defaults);
  loaded = false;
  generation++;
  discoveryHistory.loading = false;
  discoveryHistory.error = '';
  brandingCache.clear();
  for (const id of Object.keys(states)) delete states[id];
}

export async function loadBrowsingHistory() {
  if (loaded || discoveryHistory.loading) return;

  const request = ++generation;
  discoveryHistory.loading = true;
  discoveryHistory.error = '';
  try {
    for (let page = 1; ; page++) {
      const result = await listWatchHistory(page, 100);
      if (request !== generation) return;
      for (const { watchState } of result.items) {
        const id = guidKey(watchState.mediaGuid);
        if (!states[id] || states[id].updatedAt < watchState.updatedAt) states[id] = watchState;
      }
      if (!result.hasMore || !result.items.length) break;
    }
    loaded = true;
  } catch {
    if (request === generation) discoveryHistory.error = 'Watch history filters could not be fully loaded.';
  } finally {
    if (request === generation) discoveryHistory.loading = false;
  }
}

export function isShort(media: MediaIdentity): boolean {
  const { videoHeight, videoWidth, durationSeconds } = media;
  return !media.wasLive && !!videoWidth && !!videoHeight && videoHeight > videoWidth
    && !!durationSeconds && durationSeconds <= 180;
}

export const browsingWatchState = (id: string) => states[guidKey(id)];

export function browsingHidden(media: MediaIdentity, view: 'browse' | 'continue' | 'shorts' = 'browse', showWatchState = false): boolean {
  if (hiddenVideo(media)) return true;
  if (view !== 'shorts' && isShort(media)
    && (discovery.shorts === 'hide' || discovery.shorts === 'selected' && !channelPreferences(media.account.accountId)?.allowShorts)) return true;

  if (showWatchState) return false;
  const state = browsingWatchState(media.mediaGuid);
  if (discovery.hideWatched && state?.completed) return true;
  return view !== 'continue' && discovery.inProgress === 'continue'
    && !state?.completed && (state?.positionSeconds ?? 0) > 0;
}

export function includesTags(media: MediaIdentity, tags: string[]) {
  if (!tags.length) return true;
  const values = new Set(effectiveTags(media).all.map((tag) => tag.toLowerCase()));
  return tags.every((tag) => values.has(tag.toLowerCase()));
}

export interface Recommendation {
  media: MediaIdentity;
  reasons: string[];
  score: number;
}

export async function loadRecommendations(
  signals: Pick<DiscoverySettings, 'history' | 'likes' | 'tags' | 'following'>,
  signal: AbortSignal
): Promise<Recommendation[]> {
  const [history, likes] = await Promise.all([
    listWatchHistory(1, 100),
    signals.likes ? listLikedMedia(1, 100) : null
  ]);
  if (signal.aborted) return [];

  const seen = new Set(history.items.map(({ media }) => guidKey(media.mediaGuid)));
  const liked = new Set(likes?.items.map(({ media }) => guidKey(media.mediaGuid)));
  const watchedChannels = new Set(history.items.map(({ media }) => media.account.accountId));
  const likedChannels = new Set(likes?.items.map(({ media }) => media.account.accountId));
  const interests = new Set([
    ...(signals.history ? history.items : []), ...(likes?.items ?? [])
  ].flatMap(({ media }) => effectiveTags(media).all.map((tag) => tag.toLowerCase())));
  if (signals.tags) for (const tag of personalTags()) interests.add(tag.toLowerCase());
  const result: Recommendation[] = [];
  let examined = 0;
  await scanLibrary((media) => {
    if (seen.has(guidKey(media.mediaGuid)) || liked.has(guidKey(media.mediaGuid)) || browsingHidden(media)) return false;

    const reasons: string[] = [];
    let score = 0;
    const account = media.account.accountId ?? -1;
    if (signals.likes && likedChannels.has(account)) {
      reasons.push('You liked a video from this channel');
      score += 4;
    }
    if (signals.history && watchedChannels.has(account)) {
      reasons.push('You watched this channel');
      score += 2;
    }
    if (signals.following && channelPreferences(account)?.followed) {
      reasons.push('You follow this channel');
      score += 3;
    }
    if (signals.tags) {
      const tags = effectiveTags(media).all.filter((tag) => interests.has(tag.toLowerCase()));
      if (tags.length) {
        reasons.push(`Shares your tags: ${tags.slice(0, 3).join(', ')}`);
        score += Math.min(tags.length, 3);
      }
    }
    if (score) result.push({ media, reasons, score });
    return false;
  }, signal, () => ++examined > 500);
  return result.sort((a, b) => b.score - a.score).slice(0, 48);
}

interface Branding {
  title?: string | null;
  thumbnail?: string | null;
  creators?: string[];
}

const brandingCache = new Map<string, Promise<Branding | null>>();

export function loadBranding(id: string, thumbnail = true) {
  const key = `${owner}:${guidKey(id)}:${thumbnail}`;
  let pending = brandingCache.get(key);
  if (!pending) {
    pending = fetch(`/api/media/watch/${encodeURIComponent(id)}/branding?includeThumbnail=${thumbnail}`)
      .then((response) => response.ok ? response.json() as Promise<Branding> : null)
      .then((branding) => {
        if (branding?.thumbnail && !/^data:image\/(jpeg|png|webp);base64,/.test(branding.thumbnail)) {
          branding.thumbnail = null;
        }
        return branding;
      }).catch(() => {
        brandingCache.delete(key);
        return null;
      });
    brandingCache.set(key, pending);
    if (brandingCache.size > 100) {
      const oldest = brandingCache.keys().next().value;
      if (oldest) brandingCache.delete(oldest);
    }
  }
  return pending;
}

export type { Branding };
