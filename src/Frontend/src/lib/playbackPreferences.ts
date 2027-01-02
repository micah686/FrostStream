export const playbackDefaults = {
  confirmNext: false,
  seekBackward: 10,
  seekForward: 10,
  subtitleLanguage: '',
  audioLanguage: '',
  subtitleFont: 'sans-serif',
  subtitleSize: 100,
  subtitleColor: '#ffffff',
  subtitleBackground: '#000000',
  subtitlePosition: 'auto',
  skipSponsors: false
};

export type PlaybackPreferences = typeof playbackDefaults;

const key = (subject: string) => `froststream:playback-preferences:${subject}`;

export function readPlaybackPreferences(subject: string): PlaybackPreferences {
  try {
    return { ...playbackDefaults, ...JSON.parse(localStorage.getItem(key(subject)) ?? '{}') };
  } catch {
    return { ...playbackDefaults };
  }
}

export function savePlaybackPreferences(subject: string, preferences: PlaybackPreferences) {
  localStorage.setItem(key(subject), JSON.stringify(preferences));
}

export function preferredTrack<T>(tracks: T[], preference: string, language: (track: T) => string) {
  const normalize = (code: string) => {
    const candidate = code.trim().toLowerCase().replaceAll('_', '-');
    try {
      return Intl.getCanonicalLocales(candidate)[0].toLowerCase();
    } catch {
      return candidate;
    }
  };
  const preferred = normalize(preference);
  if (!preferred) return undefined;
  return tracks.find((track) => normalize(language(track)) === preferred)
    ?? tracks.find((track) => normalize(language(track)).split('-')[0] === preferred.split('-')[0]);
}
