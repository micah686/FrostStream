import { ApiRequestError, getJson } from '#lib/api/http.js';
import { deleteNote, getNote, saveNote, searchNotes, type LibraryTargetType } from '#lib/api/notes.js';
import { guidKey } from '#lib/viewing.svelte.js';

export interface MediaIdentity {
  mediaGuid: string;
  title: string;
  description?: string | null;
  archivedAt?: string | null;
  audioOnly?: boolean;
  videoWidth?: number | null;
  videoHeight?: number | null;
  wasLive?: boolean;
  durationSeconds?: number | null;
  thumbnailStoragePath?: string | null;
  account: { accountId?: number; accountName: string; platform?: string };
}

interface VideoPreferences {
  tags?: string[];
  scheduledAt?: string | null;
  pinned?: boolean;
  dismissed?: boolean;
}

interface ChannelPreferences { favorite?: boolean; tags?: string[]; followed?: boolean; allowShorts?: boolean }

export const matchFields = {
  title: 'Title', description: 'Description', creator: 'Creator', platform: 'Platform', tag: 'Personal tag'
};

export interface Matcher {
  field: keyof typeof matchFields;
  text: string;
}

export interface LibraryRule extends Matcher {
  action: 'tag' | 'hide';
  tag: string;
  mode?: SmartPlaylistRule['mode'];
  conditions?: Matcher[];
}

export const playlistIcons = { list: 'List', music: 'Music', star: 'Star', film: 'Film', heart: 'Heart' };
export const playlistColors = {
  default: 'Default', red: 'Red', blue: 'Blue', green: 'Green', violet: 'Violet'
};

export interface SmartPlaylistRule {
  mode: 'all' | 'any';
  conditions: Matcher[];
}

export interface PlaylistPreferences {
  icon?: keyof typeof playlistIcons;
  color?: keyof typeof playlistColors;
  smart?: SmartPlaylistRule | null;
}

interface Preferences {
  'library-video': VideoPreferences;
  'library-channel': ChannelPreferences;
  'library-playlist': PlaylistPreferences;
  'library-rule': LibraryRule;
}

const records = $state<{ [K in LibraryTargetType]: Record<string, Preferences[K]> }>({
  'library-video': {}, 'library-channel': {}, 'library-playlist': {}, 'library-rule': {}
});

export const personalLibrary = $state({ ready: false, error: '', revision: 0 });
let owner = '';
let loadRequest: Promise<void> | undefined;
const writes = new Map<string, Promise<void>>();
const keyFor = (type: LibraryTargetType, id: string) => type === 'library-channel' ? id : guidKey(id);

function parse<T>(text: string): T | undefined {
  try {
    const data: unknown = JSON.parse(text);
    if (data && typeof data === 'object' && !Array.isArray(data)) return data as T;
  } catch {
    // Ignore malformed records so the rest of the library can still load.
  }
}

async function loadType<K extends LibraryTargetType>(type: K, subject: string) {
  const entries: Record<string, Preferences[K]> = {};
  for (let page = 1; ; page++) {
    const result = await searchNotes({ targetType: type, page, pageSize: 100 });
    for (const entry of result.items) {
      const data = parse<Preferences[K]>(entry.note);
      if (data) entries[keyFor(type, entry.targetId)] = data;
    }
    if (!result.hasMore) break;
  }
  if (owner === subject) {
    const bucket: Record<string, Preferences[K]> = records[type];
    for (const key of Object.keys(bucket)) delete bucket[key];
    Object.assign(bucket, entries);
  }
}

export function loadPersonalLibrary(subject: string) {
  if (owner !== subject) {
    owner = subject;
    personalLibrary.ready = false;
    records['library-video'] = {};
    records['library-channel'] = {};
    records['library-playlist'] = {};
    records['library-rule'] = {};
    loadRequest = undefined;
  }
  if (!loadRequest) {
    personalLibrary.error = '';
    loadRequest = Promise.all([
      loadType('library-video', subject), loadType('library-channel', subject),
      loadType('library-playlist', subject), loadType('library-rule', subject)
    ]).then(() => {
      if (owner === subject) personalLibrary.ready = true;
    }).catch(() => {
      if (owner === subject) {
        personalLibrary.error = 'Could not load your personal library.';
        loadRequest = undefined;
      }
    });
  }
  return loadRequest;
}

function update<K extends LibraryTargetType>(
  type: K, id: string, change: (current: Preferences[K] | undefined) => Preferences[K] | null
) {
  const key = keyFor(type, id);
  const subject = owner;
  const lock = `froststream:${subject}:${type}:${key}`;
  async function save() {
    if (owner !== subject) throw new Error('The account changed.');
    const entry = await getNote(type, key);
    const state = change(entry ? parse<Preferences[K]>(entry.note) : undefined);
    if (state === null) {
      await deleteNote(type, key);
      if (owner === subject) delete records[type][key];
    } else {
      await saveNote(type, key, JSON.stringify(state));
      if (owner === subject) {
        const bucket: Record<string, Preferences[K]> = records[type];
        bucket[key] = state;
      }
    }
    if (owner === subject) personalLibrary.revision++;
  }

  // Serialize changes to one record so separate actions do not overwrite unrelated preferences.
  const previous = writes.get(lock) ?? Promise.resolve();
  const operation = previous.catch(() => {}).then(() =>
    navigator.locks ? navigator.locks.request(lock, save) : save()
  );
  writes.set(lock, operation);
  return operation.finally(() => {
    if (writes.get(lock) === operation) writes.delete(lock);
  });
}

export const videoPreferences = (id: string) => records['library-video'][guidKey(id)];
export const channelTags = (id?: number) => safeTags(id == null ? undefined : records['library-channel'][String(id)]?.tags);
export const playlistPreferences = (id: string) => records['library-playlist'][guidKey(id)];
export const libraryRules = () => Object.entries(records['library-rule']);

export const channelPreferences = (id?: number) => id == null ? undefined : records['library-channel'][String(id)];
export const favoriteChannels = () => Object.entries(records["library-channel"])
  .filter(([, settings]) => settings.favorite).map(([id]) => Number(id));
export const followedChannels = () => Object.entries(records['library-channel'])
  .filter(([, settings]) => settings.followed).map(([id]) => Number(id));

export function updateChannel(id: number, patch: ChannelPreferences) {
  return update('library-channel', String(id), (current) => {
    const next = { ...current, ...patch };
    return next.favorite || next.followed || next.allowShorts || next.tags?.length ? next : null;
  });
}

export function updateVideo(id: string, patch: VideoPreferences) {
  return update('library-video', id, (current) => {
    const next = { ...current, ...patch };
    return next.pinned || next.dismissed || next.scheduledAt || next.tags?.length ? next : null;
  });
}

export function safeTags(value: unknown): string[] {
  return Array.isArray(value) ? value.filter((tag): tag is string => typeof tag === 'string') : [];
}

export function mergeTags(values: string[]): string[] {
  const tags = new Map<string, string>();
  for (const value of values) {
    const tag = value.trim().slice(0, 60);
    if (tag && !tags.has(tag.toLowerCase())) tags.set(tag.toLowerCase(), tag);
  }
  return [...tags.values()];
}

export function updateTags(kind: 'video' | 'channel', id: string, tags: string[], operation: 'add' | 'remove' | 'replace') {
  const type = kind === 'video' ? 'library-video' : 'library-channel';
  return update(type, id, (current) => {
    const old = safeTags(current?.tags);
    const removed = new Set(tags.map((tag) => tag.toLowerCase()));
    const next = operation === 'remove' ? old.filter((tag) => !removed.has(tag.toLowerCase()))
      : mergeTags(operation === 'add' ? [...old, ...tags] : tags);
    if (next.length > 50) throw new Error('Use up to 50 personal tags per video or channel.');
    const video = current as VideoPreferences | undefined;
    const channel = current as ChannelPreferences | undefined;
    return next.length || video?.pinned || video?.dismissed || video?.scheduledAt || channel?.favorite || channel?.followed || channel?.allowShorts ? { ...current, tags: next } : null;
  });
}

export function saveRule(id: string | null, rule: LibraryRule | null) {
  const key = id ?? Array.from(crypto.getRandomValues(new Uint8Array(16)),
    (byte) => byte.toString(16).padStart(2, '0')).join('');
  return update('library-rule', key, () => rule);
}

export function updatePlaylist(id: string, patch: PlaylistPreferences) {
  return update('library-playlist', id, (current) => ({ ...current, ...patch }));
}

export function matches(media: MediaIdentity, condition: Matcher, tags: string[] = []): boolean {
  const needle = typeof condition.text === 'string' ? condition.text.trim().toLowerCase() : '';
  if (!needle) return false;
  const fields = {
    title: media.title,
    description: media.description,
    creator: media.account.accountName,
    platform: media.account.platform
  };
  if (condition.field === 'tag') return tags.some((tag) => tag.toLowerCase() === needle);
  const field = fields[condition.field];
  return typeof field === 'string' && field.toLowerCase().includes(needle);
}

export function ruleConditions(rule: LibraryRule): Matcher[] {
  return Array.isArray(rule.conditions) && rule.conditions.length ? rule.conditions : [{ field: rule.field, text: rule.text }];
}

function matchesConditions(media: MediaIdentity, rule: SmartPlaylistRule, tags: string[] = []): boolean {
  const match = (condition: Matcher) => !!condition && matches(media, condition, tags);
  return rule.mode === 'any' ? rule.conditions.some(match) : rule.conditions.every(match);
}

export function matchesLibraryRule(media: MediaIdentity, rule: LibraryRule, excludedRule?: string | null): boolean {
  const conditions = ruleConditions(rule);
  const tags = rule.action === 'hide' && conditions.some((condition) => condition?.field === 'tag')
    ? effectiveTags(media, excludedRule).all : [];
  return matchesConditions(media, { mode: rule.mode ?? 'all', conditions }, tags);
}

export function effectiveTags(media: MediaIdentity, excludingRule?: string | null) {
  const manual = safeTags(videoPreferences(media.mediaGuid)?.tags);
  const inherited = channelTags(media.account.accountId);
  const automatic = libraryRules().flatMap(([id, rule]) =>
    id !== excludingRule && rule.action === 'tag' && typeof rule.tag === 'string' && matchesLibraryRule(media, rule) ? [rule.tag] : []);
  return { manual, inherited, automatic, all: mergeTags([...manual, ...inherited, ...automatic]) };
}

export function hiddenVideo(media: MediaIdentity): boolean {
  if (videoPreferences(media.mediaGuid)?.dismissed) return true;
  return libraryRules().some(([, rule]) => rule.action === 'hide'
    && matchesLibraryRule(media, rule));
}

export function personalTags() {
  return mergeTags([
    ...Object.values(records['library-video']).flatMap((item) => safeTags(item.tags)),
    ...Object.values(records['library-channel']).flatMap((item) => safeTags(item.tags)),
    ...libraryRules().flatMap(([, rule]) => rule.action === 'tag' && typeof rule.tag === 'string' ? [rule.tag] : [])
  ]).sort((a, b) => a.localeCompare(b));
}

export function savedVideoIds(view: 'pinned' | 'scheduled' | 'dismissed') {
  const field = view === 'scheduled' ? 'scheduledAt' : view;
  return Object.entries(records['library-video']).filter(([, item]) => item[field]).map(([id]) => id);
}

export async function getLibraryMedia(id: string) {
  try {
    return await getJson<MediaIdentity>(`/api/metadata/${encodeURIComponent(id)}`);
  } catch (error) {
    if (error instanceof ApiRequestError && error.status === 404) return null;
    throw error;
  }
}

export async function scanLibrary(filter: (media: MediaIdentity) => boolean, signal?: AbortSignal, stop?: (media: MediaIdentity) => boolean) {
  const found: MediaIdentity[] = [];
  const seen = new Set<string>();
  for (let page = 1; ; page++) {
    const response = await fetch(`/api/metadata?pageSize=100&page=${page}`, { signal });
    if (!response.ok) throw new Error('Could not browse archived videos.');
    const result = await response.json() as { items: MediaIdentity[]; hasMore: boolean };
    for (const media of result.items) {
      if (stop?.(media)) return found;
      const id = guidKey(media.mediaGuid);
      if (!seen.has(id) && filter(media)) found.push(media);
      seen.add(id);
    }
    if (!result.hasMore || !result.items.length) return found;
  }
}

export function smartPlaylistItems(rule: SmartPlaylistRule, signal?: AbortSignal) {
  if (!Array.isArray(rule.conditions) || !rule.conditions.length) return Promise.resolve([]);
  return scanLibrary((media) => {
    if (hiddenVideo(media)) return false;
    const tags = rule.conditions.some((condition) => condition.field === 'tag') ? effectiveTags(media).all : [];
    return matchesConditions(media, rule, tags);
  }, signal);
}
