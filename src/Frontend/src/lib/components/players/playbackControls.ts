import type { PlaybackPreferences } from '#lib/playbackPreferences.js';

export interface TimelineSegment {
  title: string;
  start: number;
  end: number;
  sponsor: boolean;
  skippable: boolean;
}

export function configureSeek(root: ShadowRoot, preferences: PlaybackPreferences) {
  for (const button of root.querySelectorAll('media-seek-button')) {
    const backward = Number(button.getAttribute('seconds')) < 0;
    const seconds = backward ? -preferences.seekBackward : preferences.seekForward;
    button.setAttribute('seconds', String(seconds));
    const label = button.querySelector('.media-seek-button-label');
    if (label) label.textContent = String(Math.abs(seconds));
  }
  for (const input of root.querySelectorAll('[action="seekStep"]')) {
    const backward = input.matches('[region="left"], [keys="ArrowLeft"], [keys="j"]');
    input.setAttribute('value', String(backward ? -preferences.seekBackward : preferences.seekForward));
  }
}

export function attachTimeline(root: ShadowRoot) {
  const slider = root.querySelector('media-time-slider');
  if (!slider) return;
  const markers = document.createElement('media-time-slider-markers');
  markers.setAttribute('label', 'FrostStream timeline');
  slider.insertBefore(markers, slider.querySelector('media-slider-thumb'));
  const style = document.createElement('style');
  style.textContent = `
    media-time-slider-markers { position: absolute; inset-inline: 0; height: 4px; pointer-events: none; }
    media-time-slider-markers > div {
      position: absolute;
      left: var(--media-slider-marker-start);
      width: var(--media-slider-marker-width);
      height: 100%;
      background: #fbbf24;
    }
    media-time-slider-markers > [data-point] {
      width: 2px;
      transform: translateX(-50%);
      background: white;
      box-shadow: 0 0 2px black;
    }
  `;
  root.append(style);
}

export function chapterTrack(segments: TimelineSegment[]) {
  return {
    kind: 'chapters' as const,
    cues: segments.map(({ start, end, title }) => ({
      startTime: start,
      endTime: end > start ? end : undefined,
      text: title
    }))
  };
}

export function timelineTrack(segments: TimelineSegment[]) {
  return {
    kind: 'metadata' as const,
    label: 'FrostStream timeline',
    cues: segments.map(({ start, end, sponsor }) => ({
      startTime: start,
      endTime: sponsor ? end : start
    }))
  };
}
