const minuteMs = 60_000;

interface Minute {
  minute: number;
  watchedMs: number;
  savedMs: number;
}

interface Sample {
  wall: number;
  monotonic: number;
  position: number;
  rate: number;
}

export function createPlaybackAccounting(mediaGuid: string, isPrivate: () => boolean) {
  // A session is a visit to one player instance, including pauses and replays.
  const sessionBytes = crypto.getRandomValues(new Uint8Array(16));
  const sessionHex = Array.from(sessionBytes, byte => byte.toString(16).padStart(2, '0')).join('');
  const sessionId = [
    sessionHex.slice(0, 8), sessionHex.slice(8, 12), sessionHex.slice(12, 16),
    sessionHex.slice(16, 20), sessionHex.slice(20)
  ].join('-');
  const buckets = new Map<number, Minute>();
  const sent = new Map<number, Minute>();
  let previous: Sample | undefined;
  let sending = false;

  function reset() { previous = undefined; }

  function add(wall: number, watchedMs: number, savedMs = 0) {
    const minute = Math.floor(wall / minuteMs);
    const row = buckets.get(minute) ?? { minute, watchedMs: 0, savedMs: 0 };
    buckets.set(minute, {
      minute,
      watchedMs: Math.min(minuteMs, row.watchedMs + watchedMs),
      savedMs: Math.min(86_400_000, row.savedMs + savedMs)
    });
  }

  function sample(position: number, rate: number) {
    if (isPrivate() || !Number.isFinite(position) || !(rate > 0)) {
      reset();
      return;
    }
    const next = { wall: Date.now(), monotonic: performance.now(), position, rate };
    const last = previous;
    previous = next;
    if (!last || last.rate !== rate) return;

    const elapsed = next.monotonic - last.monotonic;
    const wallElapsed = next.wall - last.wall;
    const advanced = (position - last.position) * 1000 / rate;
    if (elapsed <= 0 || elapsed > 2_000 || Math.abs(wallElapsed - elapsed) > 250
        || advanced <= 0 || advanced > elapsed + 250) return;

    const watched = Math.round(Math.min(elapsed, advanced));
    const boundary = (Math.floor(last.wall / minuteMs) + 1) * minuteMs;
    const beforeBoundary = Math.min(watched, boundary - last.wall);
    if (beforeBoundary > 0) add(last.wall, beforeBoundary);
    if (watched > beforeBoundary) add(boundary, watched - beforeBoundary);
  }

  function recordSkip(seconds: number) {
    reset();
    const savedMs = Math.round(seconds * 1000);
    if (!isPrivate() && Number.isFinite(savedMs) && savedMs > 0) {
      add(Date.now(), 0, savedMs);
      void flush();
    }
  }

  async function flush(final = false) {
    if (isPrivate() || (sending && !final)) return;
    const current = Math.floor(Date.now() / minuteMs);
    for (const minute of buckets.keys()) {
      if (minute < current - 1440 || (minute < current - 1 && sent.get(minute) === buckets.get(minute))) {
        buckets.delete(minute);
        sent.delete(minute);
      }
    }
    const minutes = [...buckets.values()].filter(row => row !== sent.get(row.minute)).slice(0, 16);
    if (!minutes.length) return;
    if (!final) sending = true;
    try {
      const response = await fetch(`/api/media/${encodeURIComponent(mediaGuid)}/viewing-activity`, {
        method: 'POST',
        headers: { 'content-type': 'application/json' },
        body: JSON.stringify({ sessionId, minutes }),
        keepalive: true
      });
      if (response.ok) {
        for (const row of minutes) {
          const accepted = sent.get(row.minute);
          if (!accepted || (row.watchedMs >= accepted.watchedMs && row.savedMs >= accepted.savedMs)) {
            sent.set(row.minute, row);
          }
        }
      }
    } catch {
      // Retry pending minutes on the next flush.
    } finally {
      if (!final) sending = false;
    }
  }

  const interval = window.setInterval(() => void flush(), 15_000);
  function pageHide() {
    reset();
    void flush(true);
  }
  window.addEventListener('pagehide', pageHide);

  return {
    reset, sample, recordSkip,
    flush: () => void flush(),
    destroy() {
      window.clearInterval(interval);
      window.removeEventListener('pagehide', pageHide);
      pageHide();
    }
  };
}
