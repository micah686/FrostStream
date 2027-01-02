import { newLibraryEntryId } from '#lib/personalLibrary.svelte.js';

function activityId() {
  const id = newLibraryEntryId();
  return [id.slice(0, 8), id.slice(8, 12), id.slice(12, 16), id.slice(16, 20), id.slice(20)].join('-');
}

interface Sample {
  occurredAt: number;
  watchedSeconds: number;
  sponsorSeconds: number;
  completed: boolean;
}

export class ViewingActivity {
  private readonly sessionId = activityId();
  private previous: { position: number; time: number; rate: number } | null = null;
  private sample: Sample | null = null;

  constructor(private readonly mediaGuid: string) {}

  observe(position: number, rate: number) {
    const time = performance.now();
    const previous = this.previous;
    this.previous = { position, time, rate };
    if (!previous || rate <= 0 || previous.rate !== rate) return;

    const elapsed = (time - previous.time) / 1000;
    const advanced = (position - previous.position) / rate;
    if (elapsed > 0 && elapsed <= 3 && advanced > 0 && advanced <= elapsed + 0.25) {
      this.add(Math.min(elapsed, advanced), 0);
    }
  }

  skip(seconds: number) {
    this.previous = null;
    this.add(0, seconds);
  }

  complete() {
    this.add(0, 0, true);
    this.interrupt();
  }

  interrupt() {
    this.previous = null;
    this.flush();
  }

  private add(watchedSeconds: number, sponsorSeconds: number, completed = false) {
    const now = Math.floor(Date.now() / 1000);
    if (this.sample && Math.floor(this.sample.occurredAt / 3600) !== Math.floor(now / 3600)) {
      this.flush();
    }
    const sample = this.sample ??= { occurredAt: now, watchedSeconds: 0, sponsorSeconds: 0, completed: false };
    if (completed) sample.occurredAt = now;
    sample.completed ||= completed;
    sample.watchedSeconds += watchedSeconds;
    sample.sponsorSeconds += sponsorSeconds;
    if (sample.watchedSeconds >= 10 || now - sample.occurredAt >= 10 || sponsorSeconds > 0) this.flush();
  }

  private flush() {
    if (!this.sample) return;
    const body = JSON.stringify({
      ...this.sample, eventId: activityId(), sessionId: this.sessionId
    });
    this.sample = null;
    const send = () => fetch(`/api/media/${this.mediaGuid}/viewing-activity`, {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body,
      keepalive: true
    });
    void send().then((response) => {
      if (response.status >= 500) return send();
    }, () => send()).catch(() => {});
  }
}
