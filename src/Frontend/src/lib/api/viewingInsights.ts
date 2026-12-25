import { getJson } from '#lib/api/http.js';

export interface Ranking {
  id: string;
  name: string;
  watchedMs: number;
}

export interface Completion {
  total: number;
  completed: number;
}

export interface ViewingInsights {
  watchedMs: number;
  savedMs: number;
  videos: number;
  completedVideos: number;
  sessions: number;
  heatmap: number[][];
  trend: { date: string; watchedMs: number }[];
  videosByTime: Ranking[];
  channelsByTime: Ranking[];
  tagsByTime: Ranking[];
  sessionDurations: number[];
  followedChannels: number;
  engagedChannels: number;
  rarelyWatchedChannels: Ranking[];
  scheduled: Completion;
  watchLater: Completion;
  users: { subject: string; name: string }[];
}

export function getViewingInsights(days: number, timeZone: string, subject?: string, signal?: AbortSignal) {
  const query = new URLSearchParams({ days: String(days), timeZone });
  if (subject) query.set('subject', subject);
  const path = subject === undefined ? '/api/viewing-insights' : '/api/viewing-insights/users';
  return getJson<ViewingInsights>(`${path}?${query}`, (input, init) => fetch(input, { ...init, signal }));
}
