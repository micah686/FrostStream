export interface WatchState {
  ownerSubject: string;
  mediaGuid: string;
  positionSeconds: number | null;
  durationSeconds: number | null;
  completed: boolean;
  watchedAt: string | null;
  lastPlayedAt: string;
  updatedAt: string;
}

export interface WatchStateUpdate {
  positionSeconds?: number | null;
  durationSeconds?: number | null;
  completed: boolean;
}

export interface MediaCard {
  mediaGuid: string;
  title: string;
  description?: string | null;
  archivedAt?: string | null;
  audioOnly?: boolean;
  videoWidth?: number | null;
  videoHeight?: number | null;
  thumbnailStoragePath?: string | null;
  durationSeconds?: number | null;
  releaseDate?: string | null;
  viewCount?: number | null;
  availability?: string | null;
  wasLive: boolean;
  account: {
    accountId: number;
    platform: string;
    accountName: string;
    accountHandle: string;
    avatarStoragePath?: string | null;
  };
}

export interface WatchHistoryItem {
  watchState: WatchState;
  media: MediaCard;
}

export interface WatchHistoryResponse {
  items: WatchHistoryItem[];
  page: number;
  totalCount: number;
  hasMore: boolean;
}

const listeners = new Set<(state: WatchState) => void>();
export function onWatchStateChange(listener: (state: WatchState) => void) {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

async function publishWatchState(response: Response) {
  const state = await response.json() as WatchState;
  for (const listener of listeners) listener(state);
  return state;
}

const base = (mediaGuid: string) => `/api/media/${encodeURIComponent(mediaGuid)}/watch-state`;

/** Returns an empty unwatched state when the caller has no recorded state for the media item. */
export async function getWatchState(mediaGuid: string, fetchImpl: typeof fetch = fetch): Promise<WatchState | null> {
  const url = base(mediaGuid);
  const response = await fetchImpl(url, { credentials: 'same-origin' });
  if (response.status === 404) {
    return null;
  }
  if (!response.ok) {
    throw new Error(await describeError(response, `GET ${url} failed with status ${response.status}.`));
  }
  return (await response.json()) as WatchState;
}

export async function updateWatchState(
  mediaGuid: string,
  update: WatchStateUpdate,
  fetchImpl: typeof fetch = fetch
): Promise<WatchState> {
  const url = base(mediaGuid);
  const response = await fetchImpl(url, {
    method: 'PUT',
    credentials: 'same-origin',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify(update),
    // Progress updates fire on navigation/unload too; keepalive lets the final one land.
    keepalive: true
  });
  if (!response.ok) {
    throw new Error(await describeError(response, `PUT ${url} failed with status ${response.status}.`));
  }
  return publishWatchState(response);
}

export async function markWatched(mediaGuid: string, fetchImpl: typeof fetch = fetch): Promise<WatchState> {
  return postState(`${base(mediaGuid)}/watched`, fetchImpl);
}

export async function markUnwatched(mediaGuid: string, fetchImpl: typeof fetch = fetch): Promise<WatchState> {
  return postState(`${base(mediaGuid)}/unwatched`, fetchImpl);
}

export async function listInProgress(limit = 12, fetchImpl: typeof fetch = fetch): Promise<WatchState[]> {
  const url = `/api/media/watch-states/in-progress?limit=${limit}`;
  const response = await fetchImpl(url, { credentials: 'same-origin' });
  if (!response.ok) {
    throw new Error(await describeError(response, `GET ${url} failed with status ${response.status}.`));
  }
  return (await response.json()) as WatchState[];
}

export async function listWatchHistory(
  page = 1,
  pageSize = 24,
  fetchImpl: typeof fetch = fetch
): Promise<WatchHistoryResponse> {
  const query = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  const url = `/api/media/watch-states/history?${query}`;
  const response = await fetchImpl(url, { credentials: 'same-origin' });
  if (!response.ok) {
    throw new Error(await describeError(response, `GET ${url} failed with status ${response.status}.`));
  }
  return (await response.json()) as WatchHistoryResponse;
}

async function postState(url: string, fetchImpl: typeof fetch): Promise<WatchState> {
  const response = await fetchImpl(url, { method: 'POST', credentials: 'same-origin' });
  if (!response.ok) {
    throw new Error(await describeError(response, `POST ${url} failed with status ${response.status}.`));
  }
  return publishWatchState(response);
}

async function describeError(response: Response, fallback: string): Promise<string> {
  const text = await response.text();
  if (!text) {
    return fallback;
  }

  try {
    const problem = JSON.parse(text) as { title?: string; detail?: string; error?: string; errors?: Record<string, string[]> };
    const validation = problem.errors ? Object.values(problem.errors).flat().join(' ') : '';
    return [problem.title, problem.detail, problem.error, validation].filter(Boolean).join(' - ') || text || fallback;
  } catch {
    return text;
  }
}
