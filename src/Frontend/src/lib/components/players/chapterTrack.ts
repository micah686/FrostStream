import type { TimelineSegment } from '#lib/playbackPreferences.svelte.js';

function cueTime(seconds: number) {
  const milliseconds = Math.round(seconds * 1000);
  const hours = Math.floor(milliseconds / 3_600_000);
  const minutes = Math.floor(milliseconds / 60_000) % 60;
  const rest = Math.floor(milliseconds / 1000) % 60;
  return [hours, minutes, rest].map((part) => String(part).padStart(2, '0')).join(':')
    + '.' + String(milliseconds % 1000).padStart(3, '0');
}

export function chapterVtt(timeline: TimelineSegment[], duration: number): string | null {
  const chapters = timeline.filter((segment) => !segment.category && segment.start < duration);
  const cues = chapters.flatMap((chapter, index) => {
    const availableEnd = chapters[index + 1]?.start ?? duration;
    const end = chapter.end > chapter.start ? Math.min(chapter.end, availableEnd) : availableEnd;
    if (end - chapter.start < 0.001) return [];
    const title = chapter.title.replace(/\s+/g, ' ').trim()
      .replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;');
    return [`${cueTime(chapter.start)} --> ${cueTime(end)}\n${title}`];
  });
  return cues.length ? `WEBVTT\n\n${cues.join('\n\n')}\n` : null;
}
