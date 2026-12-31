import { browser } from '$app/env';

export const sponsorCategories = {
  sponsor: 'Sponsor', selfpromo: 'Self promotion', interaction: 'Interaction reminder',
  intro: 'Intermission / intro', outro: 'Endcards / credits', preview: 'Preview / recap',
  filler: 'Filler', music_offtopic: 'Non-music section', hook: 'Hook / greetings',
  poi_highlight: 'Highlight', chapter: 'Community chapter', other: 'Other SponsorBlock segments'
} as const;

export type SponsorCategory = keyof typeof sponsorCategories;
export const sponsorColors: Record<SponsorCategory, string> = {
  sponsor: '#22c55e', selfpromo: '#facc15', interaction: '#c084fc',
  intro: '#38bdf8', outro: '#818cf8', preview: '#2dd4bf', filler: '#f472b6',
  music_offtopic: '#fb923c', hook: '#f87171', poi_highlight: '#fb7185',
  chapter: '#60a5fa', other: '#cbd5e1'
};

export type SponsorAction = 'skip' | 'marker' | 'ignore';
export const subtitleFonts = ['sans-serif', 'serif', 'monospace'] as const;

const defaults = {
  direction: 'forward' as 'forward' | 'reverse',
  subtitleLanguage: '',
  audioLanguage: '',
  customSubtitles: false,
  subtitleFont: 'sans-serif' as typeof subtitleFonts[number],
  subtitleSize: 100,
  subtitleColor: '#ffffff',
  subtitleBackground: '#000000',
  subtitleOpacity: 75,
  subtitlePosition: 'original' as 'original' | 'top' | 'bottom',
  sponsorActions: {} as Partial<Record<SponsorCategory, SponsorAction>>,
  sponsorColors: {} as Partial<Record<SponsorCategory, string>>
};

const storageKey = 'froststream:playback-preferences';
function readPreferences(): typeof defaults {
  try {
    const saved = browser ? JSON.parse(localStorage.getItem(storageKey) ?? '{}') : {};
    const color = (value: unknown, fallback: string) =>
      typeof value === 'string' && /^#[0-9a-f]{6}$/i.test(value) ? value : fallback;
    const actions: typeof defaults.sponsorActions = {};
    const colors: typeof defaults.sponsorColors = {};
    for (const category of Object.keys(sponsorCategories) as SponsorCategory[]) {
      const customColor = color(saved.sponsorColors?.[category], '');
      if (customColor) colors[category] = customColor;
      const action = saved.sponsorActions?.[category];
      if (action === 'skip' || action === 'marker' || action === 'ignore') actions[category] = action;
    }
    return {
      direction: saved.direction === 'reverse' ? 'reverse' : 'forward',
      subtitleLanguage: typeof saved.subtitleLanguage === 'string' ? saved.subtitleLanguage : '',
      audioLanguage: typeof saved.audioLanguage === 'string' ? saved.audioLanguage : '',
      customSubtitles: saved.customSubtitles === true,
      subtitleFont: subtitleFonts.includes(saved.subtitleFont) ? saved.subtitleFont : defaults.subtitleFont,
      subtitleSize: Number.isFinite(saved.subtitleSize) ? Math.min(200, Math.max(50, saved.subtitleSize)) : 100,
      subtitleColor: color(saved.subtitleColor, defaults.subtitleColor),
      subtitleBackground: color(saved.subtitleBackground, defaults.subtitleBackground),
      subtitleOpacity: Number.isFinite(saved.subtitleOpacity) ? Math.min(100, Math.max(0, saved.subtitleOpacity)) : 75,
      subtitlePosition: saved.subtitlePosition === 'top' || saved.subtitlePosition === 'bottom' ? saved.subtitlePosition : 'original',
      sponsorActions: actions,
      sponsorColors: colors
    };
  } catch {
    return { ...defaults, sponsorActions: {}, sponsorColors: {} };
  }
}

export const playbackPreferences = $state(readPreferences());

export function savePlaybackPreferences() {
  if (browser) {
    try { localStorage.setItem(storageKey, JSON.stringify(playbackPreferences)); } catch { /* Storage is optional. */ }
  }
}

const modesKey = 'froststream:playback-modes';

function readPlaybackModes() {
  let saved: Record<string, unknown> = {};
  if (browser) {
    try { saved = JSON.parse(localStorage.getItem(modesKey) ?? '{}') ?? {}; }
    catch { /* Invalid preferences fall back to the defaults. */ }
  }
  return {
    autoplay: saved.autoplay === true,
    confirmNext: saved.confirmNext === true,
    repeat: saved.repeat === true,
    shuffle: saved.shuffle === true
  };
}

export const playbackModes = $state(readPlaybackModes());

export function savePlaybackModes() {
  if (browser) {
    try { localStorage.setItem(modesKey, JSON.stringify(playbackModes)); } catch { /* Storage is optional. */ }
  }
}

export function sponsorAction(category: SponsorCategory): SponsorAction {
  return playbackPreferences.sponsorActions[category] ?? 'marker';
}

export function sponsorColor(category: SponsorCategory): string {
  return playbackPreferences.sponsorColors[category] ?? sponsorColors[category];
}

function locale(language: string | undefined | null): Intl.Locale | undefined {
  if (!language || language === 'und') return;
  try { return new Intl.Locale(language.trim().replaceAll('_', '-')); } catch { /* Unknown language. */ }
}

export function preferredTrack<T>(tracks: T[], preferred: string, languageOf: (track: T) => string | undefined | null): T | undefined {
  const wanted = locale(preferred);
  if (!wanted) return;
  return tracks.find(track => locale(languageOf(track))?.baseName === wanted.baseName)
    ?? tracks.find(track => locale(languageOf(track))?.language === wanted.language);
}

export interface TimelineChapter { title: string; startTicks: number; endTicks: number }
export interface TimelineSegment { title: string; start: number; end: number; category?: SponsorCategory }

const legacySponsorCategories: Record<string, SponsorCategory> = {
  'intermission/intro animation': 'intro', 'endcards/credits': 'outro',
  'unpaid/self promotion': 'selfpromo', 'preview/recap': 'preview',
  'filler tangent': 'filler', 'hook/greetings': 'hook', chapter: 'chapter'
};

export function timelineSegments(chapters: TimelineChapter[]): TimelineSegment[] {
  return chapters.flatMap(chapter => {
    const start = chapter.startTicks / 10_000_000;
    const end = chapter.endTicks / 10_000_000;
    if (!Number.isFinite(start) || start < 0 || !Number.isFinite(end) || end < start) return [];
    const sponsor = /^\[SponsorBlock\]:\s*(.+)$/i.exec(chapter.title);
    if (!sponsor) return [{ title: chapter.title, start, end }];
    const label = sponsor[1].trim();
    const category = (Object.entries(sponsorCategories).find(([key, name]) =>
      key === label.toLowerCase() || name.toLowerCase() === label.toLowerCase())?.[0]
      ?? legacySponsorCategories[label.toLowerCase()] ?? 'other') as SponsorCategory;
    return end > start || category === 'poi_highlight' ? [{ start, end, category, title: category === 'other' ? label : sponsorCategories[category] }] : [];
  }).sort((a, b) => a.start - b.start || b.end - a.end);
}
