import { getJson, sendJson } from '#lib/api/http.js';
import type { MediaCard } from '#lib/api/watchState.js';

export const ruleFields = ['title', 'creator', 'handle', 'platform'] as const;
export type RuleField = (typeof ruleFields)[number];
export const playlistIcons = { list: 'List', star: 'Star', music: 'Music', film: 'Film', heart: 'Heart' };
export type PlaylistIcon = keyof typeof playlistIcons;
export type EntryKind = 'pin' | 'dismiss' | 'bookmark' | 'visibility' | 'playlist' | 'follow' | 'alias' | 'schedule';

export interface LibraryEntry {
  kind: EntryKind;
  id: string;
  name?: string;
  field?: RuleField | null;
  pattern?: string | null;
  color?: string;
  icon?: PlaylistIcon;
  mediaGuid?: string;
  seconds?: number;
  createdAt?: string;
  scheduledFor?: number;
}

export interface LibraryChange {
  entry: LibraryEntry;
  remove?: boolean;
}

interface CatalogPage {
  items: MediaCard[];
  page: number;
  totalCount: number;
  hasMore: boolean;
}

const endpoint = '/api/profile/library';
let entries = $state<LibraryEntry[]>([]);
let loaded = false;
let pending: Promise<void> | undefined;
let mutations = Promise.resolve();

export const personalLibrary = {
  get entries() { return entries; },
  load() {
    if (loaded) return Promise.resolve();
    pending ??= refresh().finally(() => { pending = undefined; });
    return pending;
  },
  change(changes: LibraryChange[]) {
    const result = mutations.then(async () => {
      await pending;
      await sendJson<void>(endpoint, 'POST', changes);
      await refresh();
    });
    mutations = result.catch(() => {});
    return result;
  }
};

async function refresh() {
  const result = await getJson<LibraryEntry[]>(endpoint);
  if (!Array.isArray(result)) throw new Error('The personal library returned an invalid response.');
  entries = result;
  loaded = true;
}

export function libraryEntry(kind: EntryKind, id: string): LibraryEntry | undefined {
  return entries.find((entry) => entry.kind === kind && entry.id === id);
}

export function matchesRule(
  card: Pick<MediaCard, 'title' | 'account'>,
  rule: Pick<LibraryEntry, 'field' | 'pattern'>
): boolean {
  if (!rule.field || !rule.pattern?.trim()) return false;
  const values = {
    title: card.title,
    creator: card.account.accountName,
    handle: card.account.accountHandle,
    platform: card.account.platform
  };
  return (values[rule.field] ?? '').toLowerCase().includes(rule.pattern.trim().toLowerCase());
}

export function personalFilter() {
  const dismissed = new Set(entries.filter((entry) => entry.kind === 'dismiss').map((entry) => entry.id));
  const rules = entries.filter((entry) => entry.kind === 'visibility');
  return (card: Pick<MediaCard, 'mediaGuid' | 'title' | 'account'>) =>
    !dismissed.has(card.mediaGuid) && !rules.some((rule) => matchesRule(card, rule));
}

export function channelDisplayName(account: Pick<MediaCard['account'], 'accountId' | 'accountName'>) {
  return libraryEntry('alias', String(account.accountId))?.name ?? account.accountName;
}

export async function catalogPage(page: number, pageSize: number, sort = 'added_at:desc') {
  const [sortBy, sortOrder] = sort.split(':');
  const query = new URLSearchParams({ page: String(page), pageSize: String(pageSize), sortBy, sortOrder });
  return getJson<CatalogPage>(`/api/metadata?${query}`);
}

export async function matchingCatalog(
  matches: (card: MediaCard) => boolean,
  sort = 'added_at:desc',
  limit = Infinity
): Promise<MediaCard[]> {
  const cards: MediaCard[] = [];
  const seen = new Set<string>();
  for (let page = 1; ; page++) {
    const data = await catalogPage(page, 100, sort);
    for (const card of data.items) {
      if (matches(card) && !seen.has(card.mediaGuid)) {
        cards.push(card);
        seen.add(card.mediaGuid);
        if (cards.length === limit) return cards;
      }
    }
    if (!data.hasMore || data.items.length === 0) return cards;
  }
}

export async function mediaDetails(ids: string[]): Promise<Map<string, MediaCard>> {
  const details = new Map<string, MediaCard>();
  const unique = [...new Set(ids)];
  for (let start = 0; start < unique.length; start += 10) {
    await Promise.all(unique.slice(start, start + 10).map(async (id) => {
      const response = await fetch(`/api/metadata/${encodeURIComponent(id)}`);
      if (response.status === 404 || response.status === 403) return;
      if (!response.ok) throw new Error(`Could not load video (status ${response.status}).`);
      details.set(id, await response.json() as MediaCard);
    }));
  }
  return details;
}

export function newLibraryEntryId(): string {
  // The API accepts compact GUIDs and normalizes them. getRandomValues also works on local HTTP deployments.
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) => byte.toString(16).padStart(2, '0')).join('');
}
