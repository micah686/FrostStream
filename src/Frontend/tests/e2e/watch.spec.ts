import { test, expect, type Route } from '@playwright/test';

const detail = {
  mediaGuid: 'one', title: 'Archived video', description: 'A video description', wasLive: false,
  metadataScrapedAt: '2025-01-01T00:00:00Z', tags: ['science'], categories: [], genres: [], cast: [], artists: [], albumArtists: [],
  account: { accountId: 42, accountName: 'Creator', accountHandle: 'creator', isVerified: true }
};

test.beforeEach(async ({ page }) => {
  await page.route(url => url.pathname.startsWith('/api/') || url.pathname.startsWith('/stream/'), async route => {
    const url = new URL(route.request().url());
    let body: unknown = {};
    if (url.pathname === '/api/system/capabilities') body = { deploymentMode: 'Full', accessManagement: { enabled: true }, integrations: {}, backups: {} };
    if (url.pathname === '/api/auth/me') body = { mode: 'multi-user', authenticated: true, profile: { subject: 'test-user', name: 'Tester', initials: 'T', groups: [] } };
    if (url.pathname === '/api/metadata/one') body = detail;
    if (url.pathname === '/api/metadata/two') body = { ...detail, mediaGuid: 'two', title: 'Next video' };
    if (url.pathname === '/api/auth/csrf') body = { token: 'test' };
    if (url.pathname.startsWith('/api/notes')) body = { items: [], hasMore: false };
    if (url.pathname === '/api/media/watch/one' || url.pathname === '/api/media/watch/two') return route.fulfill({ status: 404 });
    if (url.pathname === '/api/metadata/one/comments') body = { items: [], page: 1, totalCount: 0, hasMore: false };
    if (url.pathname === '/api/metadata') body = { items: [{ mediaGuid: 'two', title: 'Next video', account: { accountName: 'Creator' } }], hasMore: false };
    if (url.pathname.includes('/captions')) body = [];
    if (url.pathname.endsWith('/versions')) body = { versions: [] };
    if (url.pathname.endsWith('/watch-state')) body = { mediaGuid: 'one', completed: false, positionSeconds: 0 };
    if (url.pathname.endsWith('/like-state')) body = { mediaGuid: 'one', liked: false };
    if (url.pathname.endsWith('/like')) body = { mediaGuid: 'one', liked: route.request().method() === 'POST' };
    if (url.pathname.endsWith('/watched')) body = { mediaGuid: 'one', completed: true };
    if (url.pathname.endsWith('/unwatched')) body = { mediaGuid: 'one', completed: false };
    if (url.pathname === '/api/metadata/one/technical') return route.fulfill({ status: 404 });
    if (url.pathname.startsWith('/stream/')) return route.fulfill({ status: 404 });
    await route.fulfill({ json: body });
  });
});

test('shows video details and toggles favorites and watched state', async ({ page }) => {
  await page.goto('/watch/one');
  await expect(page.getByRole('heading', { name: 'Archived video' })).toBeVisible();
  await expect(page.getByRole('link', { name: "Open Creator's channel" })).toHaveAttribute('href', '/channel/42');
  await expect(page.getByText('A video description')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Playback unavailable' })).toBeVisible();
  const like = page.waitForRequest(r => new URL(r.url()).pathname === '/api/media/one/like' && r.method() === 'POST');
  await page.getByRole('button', { name: 'Add to favorites' }).click();
  await like;
  await expect(page.getByRole('button', { name: 'Remove from favorites' })).toHaveAttribute('aria-pressed', 'true');
  await page.getByRole('button', { name: 'Mark watched' }).click();
  await expect(page.getByRole('button', { name: 'Watched', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await page.getByRole('button', { name: 'Watched', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Mark watched' })).toBeVisible();
  await page.getByRole('button', { name: 'More actions' }).click();
  await expect(page.getByRole('menuitem', { name: 'Find similar' })).toHaveAttribute('href', '/search?similar=one');
  await expect(page.getByRole('link', { name: /Next video/ })).toHaveAttribute('href', '/watch/two');
});

test('fetches technical metadata once for the player and reports missing metadata', async ({ page }) => {
  let requests = 0;
  page.on('request', request => { if (new URL(request.url()).pathname === '/api/metadata/one/technical') requests++; });
  await page.goto('/watch/one');
  await expect(page.getByRole('heading', { name: 'Archived video' })).toBeVisible();
  await expect.poll(() => requests).toBe(1);
  await page.getByRole('tab', { name: 'Technical' }).click();
  await expect(page.getByText('No technical metadata was archived for this video.')).toBeVisible();
  await page.getByRole('tab', { name: 'Details' }).click();
  await page.getByRole('tab', { name: 'Technical' }).click();
  expect(requests).toBe(1);
});

test('reports a missing video', async ({ page }) => {
  await page.route(url => url.pathname === '/api/metadata/missing', route => route.fulfill({ status: 404 }));
  await page.goto('/watch/missing');
  await expect(page.getByRole('alert')).toContainText('This video does not exist on the server.');
});

test('uses the saved playback direction in the Shorts player and preserves its list context', async ({ page }) => {
  const first = '00000000-0000-4000-8000-000000000001';
  const second = '00000000-0000-4000-8000-000000000002';
  await page.addInitScript(({ first, second }) => {
    sessionStorage.setItem('froststream:shorts-session', JSON.stringify([first, second]));
    localStorage.setItem('froststream:playback-preferences', JSON.stringify({ direction: 'reverse' }));
  }, { first, second });
  await page.route(url => url.pathname === `/api/metadata/${first}` || url.pathname === `/api/metadata/${second}`, route =>
    route.fulfill({ json: { ...detail, title: route.request().url().endsWith(second) ? 'Second Short' : 'First Short' } }));
  await page.goto(`/watch/${second}?shorts=1`);
  await expect(page.getByRole('heading', { name: 'Second Short' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Previous Short' })).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Next Short' })).toBeEnabled();
  await page.keyboard.press('ArrowDown');
  await expect(page).toHaveURL(new RegExp(`/watch/${first}\\?shorts=1`));
  await expect(page.getByRole('heading', { name: 'First Short' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Next Short' })).toBeDisabled();
});


test('persists dedicated playback and subtitle preferences', async ({ page }) => {
  await page.goto('/profile/playback');
  await page.getByLabel('Preferred audio').fill('ja');
  await page.getByLabel('Playback direction').selectOption('reverse');
  await page.getByLabel('Autoplay next video').check();
  await page.getByRole('combobox', { name: 'Sponsor', exact: true }).selectOption('skip');
  await page.getByLabel('Sponsor marker color', { exact: true }).fill('#123456');

  await page.getByRole('link', { name: 'Subtitle language and appearance' }).click();
  await expect(page).toHaveURL(/\/profile\/subtitles$/);
  await page.getByLabel('Preferred subtitles').fill('es');
  await page.getByLabel('Customize subtitles').check();
  await page.getByRole('combobox', { name: 'Position', exact: true }).selectOption('top');
  await page.reload();
  await expect(page.getByLabel('Preferred subtitles')).toHaveValue('es');
  await expect(page.getByLabel('Customize subtitles')).toBeChecked();
  await expect(page.getByRole('combobox', { name: 'Position', exact: true })).toHaveValue('top');

  await page.getByRole('link', { name: 'Playback', exact: true }).click();
  await expect(page.getByLabel('Preferred audio')).toHaveValue('ja');
  await expect(page.getByLabel('Playback direction')).toHaveValue('reverse');
  await expect(page.getByLabel('Autoplay next video')).toBeChecked();
  await expect(page.getByRole('combobox', { name: 'Sponsor', exact: true })).toHaveValue('skip');
  await expect(page.getByLabel('Sponsor marker color', { exact: true })).toHaveValue('#123456');
  await page.getByRole('button', { name: 'Reset marker colors' }).click();
  await expect(page.getByLabel('Sponsor marker color', { exact: true })).toHaveValue('#22c55e');
});


function silentWav() {
  const sampleRate = 8000;
  const size = 60 * sampleRate;
  const buffer = Buffer.alloc(44 + size, 128);
  buffer.write('RIFF', 0);
  buffer.writeUInt32LE(buffer.length - 8, 4);
  buffer.write('WAVEfmt ', 8);
  buffer.writeUInt32LE(16, 16);
  buffer.writeUInt16LE(1, 20);
  buffer.writeUInt16LE(1, 22);
  buffer.writeUInt32LE(sampleRate, 24);
  buffer.writeUInt32LE(sampleRate, 28);
  buffer.writeUInt16LE(1, 32);
  buffer.writeUInt16LE(8, 34);
  buffer.write('data', 36);
  buffer.writeUInt32LE(size, 40);
  return buffer;
}

function serveTestMedia(route: Route) {
  const media = silentWav();
  const range = /^bytes=(\d+)-(\d*)$/.exec(route.request().headers().range ?? '');
  const headers: Record<string, string> = { 'accept-ranges': 'bytes', 'content-type': 'audio/wav' };
  if (!range) {
    headers['content-length'] = String(media.length);
    return route.fulfill({ headers, body: route.request().method() === 'HEAD' ? undefined : media });
  }
  const start = Number(range[1]);
  const end = range[2] ? Math.min(media.length - 1, Number(range[2])) : media.length - 1;
  headers['content-range'] = `bytes ${start}-${end}/${media.length}`;
  return route.fulfill({ status: 206, headers, body: media.subarray(start, end + 1) });
}

test('reorders the open session queue while the current media keeps playing', async ({ page }) => {
  await page.addInitScript(() => sessionStorage.setItem('froststream:queue', JSON.stringify([
    { mediaGuid: 'two', title: 'Second video' },
    { mediaGuid: 'three', title: 'Third video' }
  ])));
  await page.route(url => url.pathname === '/api/media/watch/one', serveTestMedia);
  await page.goto('/watch/one');
  const playback = page.locator('video');
  await expect(playback).toHaveJSProperty('readyState', 4);
  await playback.evaluate((element: HTMLVideoElement) => element.play());
  await page.getByRole('button', { name: /^Queue/ }).click();
  const drawer = page.getByRole('complementary', { name: 'Session queue' });
  await drawer.getByRole('button', { name: 'Move Third video up' }).click();
  await expect(drawer.getByRole('listitem').first()).toContainText('Third video');
  await expect(playback).toHaveJSProperty('paused', false);
  await drawer.getByRole('button', { name: 'Close session queue' }).click();
  await expect(drawer).toBeHidden();
  await expect(page).toHaveURL(/\/watch\/one$/);
});

test('switches modes at the current position and draws chapter and SponsorBlock ranges', async ({ page }) => {
  const ticks = (seconds: number) => seconds * 10_000_000;
  await page.addInitScript(() => localStorage.setItem('froststream:playback-preferences',
    JSON.stringify({ sponsorColors: { sponsor: '#123456' } })));
  await page.route('**/api/metadata/one/technical', route => route.fulfill({ json: {
    streams: [{ streamType: 'video' }, { streamType: 'audio' }],
    chapters: [
      { title: 'Opening chapter', startTicks: 0, endTicks: ticks(20) },
      { title: 'Second chapter', startTicks: ticks(20), endTicks: ticks(60) },
      { title: '[SponsorBlock]: Sponsor', startTicks: ticks(8), endTicks: ticks(12) },
      { title: '[SponsorBlock]: Intro', startTicks: ticks(32), endTicks: ticks(35) }
    ]
  } }));
  let preparations = 0;
  await page.route(url => url.pathname === '/api/media/watch/one', route => {
    const url = new URL(route.request().url());
    if (url.searchParams.has('audio') && route.request().headers()['range'] === 'bytes=0-0'
      && preparations++ === 0) return route.fulfill({ status: 202, json: { status: 'pending' } });
    return serveTestMedia(route);
  });
  await page.goto('/watch/one');
  const playback = page.locator('video');
  await expect(playback).toHaveJSProperty('readyState', 4);
  await expect(page.locator('media-time-slider-chapters .media-time-slider-chapter')).toHaveCount(2);
  await expect(page.locator('[data-timeline-marker="sponsor"]')).toHaveCSS('background-color', 'rgb(18, 52, 86)');
  await expect(page.locator('[data-timeline-marker="intro"]')).toHaveCSS('background-color', 'rgb(56, 189, 248)');
  await playback.evaluate((element: HTMLVideoElement) => { element.currentTime = 24; element.volume = 0.4; });
  await expect.poll(() => playback.evaluate((element: HTMLVideoElement) => element.currentTime)).toBeCloseTo(24);
  await page.getByRole('button', { name: 'Switch to audio' }).click();
  await expect(page.getByRole('status').filter({ hasText: 'Preparing audio' })).toBeVisible();
  await expect(page.getByRole('group', { name: 'Audio playback' })).toBeVisible();
  await expect.poll(() => playback.evaluate((element: HTMLVideoElement) => element.currentTime)).toBeCloseTo(24);
  await expect(playback).toHaveJSProperty('paused', true);
  await expect(playback).toHaveJSProperty('volume', 0.4);
  await playback.evaluate(async (element: HTMLVideoElement) => { element.currentTime = 28; await element.play(); });
  await page.getByRole('button', { name: 'Switch to video' }).click();
  await expect(page.getByRole('group', { name: 'Video playback', exact: true })).toBeVisible();
  await expect(playback).toHaveJSProperty('paused', false);
  await expect.poll(() => playback.evaluate((element: HTMLVideoElement) => element.currentTime)).toBeGreaterThanOrEqual(28);
});
