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
    if (url.pathname === '/api/auth/me') body = { mode: 'multi-user', authenticated: true, profile: { subject: 'tester', name: 'Tester', initials: 'T', groups: [] } };
    if (url.pathname === '/api/profile/library') body = [];
    if (url.pathname === '/api/auth/csrf') body = { token: 'test-csrf' };
    if (url.pathname === '/api/metadata/one') body = detail;
    if (url.pathname === '/api/profile/tags/videos/one') body = { applied: [] };
    if (url.pathname === '/api/metadata/one/comments') body = { items: [], page: 1, totalCount: 0, hasMore: false };
    if (url.pathname === '/api/metadata') body = { items: [{ mediaGuid: 'two', title: 'Next video', account: { accountName: 'Creator' } }] };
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

test('loads technical metadata for timeline markers and reports missing metadata', async ({ page }) => {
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


test('creates a colored tag from the video page alongside an inherited tag', async ({ page }) => {
  const inherited = { id: 'channel-tag', name: 'Channel archive', color: '#663399', manual: false, inherited: true, automatic: false };
  let applied = [inherited];
  await page.route('**/api/auth/csrf', route => route.fulfill({ json: { token: 'test' } }));
  await page.route('**/api/profile/tags/videos/one', route => route.fulfill({ json: { applied } }));
  await page.route('**/api/profile/tags', route => {
    if (route.request().method() === 'GET') return route.fulfill({ json: { tags: [inherited], rules: [] } });
    const { name, color, videos } = route.request().postDataJSON();
    expect(videos).toEqual(['one']);
    expect(color).toBe('#227755');
    const tag = { id: 'video-tag', name, color, manual: true, inherited: false, automatic: false };
    applied = [inherited, tag];
    return route.fulfill({ json: { tag } });
  });

  await page.goto('/watch/one');
  const section = page.getByRole('region', { name: 'Personal tags' });
  await expect(section.getByText('Channel archive')).toBeVisible();
  await section.getByRole('button', { name: 'Manage tags' }).click();
  await section.getByLabel('Tag name').fill('Video archive');
  await section.getByLabel('Tag color').fill('#227755');
  await section.getByRole('button', { name: 'Create and add' }).click();
  await expect(section.getByText('Video archive', { exact: true })).toBeVisible();
  await expect(section.getByRole('button', { name: 'Remove manual tag Video archive' })).toBeVisible();
  await expect(section.getByText('Channel', { exact: true })).toBeVisible();
});

test('opens the bookmark dialog from the personal actions row and saves a named timestamp', async ({ page }) => {
  let entries: unknown[] = [];
  await page.route('**/api/profile/library', async route => {
    if (route.request().method() === 'GET') return route.fulfill({ json: entries });
    const [{ entry }] = route.request().postDataJSON();
    expect(entry).toMatchObject({ kind: 'bookmark', mediaGuid: 'one', name: 'Opening', seconds: 0 });
    entries = [entry];
    return route.fulfill({ status: 204 });
  });

  await page.goto('/watch/one');
  const actions = page.getByRole('group', { name: 'Personal video actions' });
  for (const name of ['Bookmark', 'Pin', 'Dismiss', 'Manage tags', 'Audio only', 'Copy timestamp link', 'Private viewing off']) {
    const button = actions.getByRole('button', { name, exact: true });
    await expect(button).toBeVisible();
    await expect(button).toHaveClass(/\bbtn-sm\b/);
    await expect(button).toHaveClass(/\bbtn-neutral\b/);
  }
  const watched = await page.getByRole('button', { name: 'Mark watched', exact: true }).boundingBox();
  const personal = await actions.boundingBox();
  expect(personal!.y).toBeGreaterThanOrEqual(watched!.y + watched!.height);

  await actions.getByRole('button', { name: 'Bookmark', exact: true }).click();
  const dialog = page.getByRole('dialog');
  const name = dialog.getByLabel('Bookmark name');
  await expect(name).toBeFocused();
  await name.fill('Opening');
  await dialog.getByRole('button', { name: 'Save bookmark at 0:00' }).click();
  await expect(dialog).toBeHidden();

  await actions.getByRole('button', { name: 'Bookmark', exact: true }).click();
  await expect(dialog.getByRole('button', { name: 'Opening · 0:00' })).toBeVisible();
});

function silentWav() {
  const samples = 8000 * 30;
  const wav = Buffer.alloc(44 + samples, 128);
  wav.write('RIFF', 0);
  wav.writeUInt32LE(wav.length - 8, 4);
  wav.write('WAVEfmt ', 8);
  wav.writeUInt32LE(16, 16);
  wav.writeUInt16LE(1, 20);
  wav.writeUInt16LE(1, 22);
  wav.writeUInt32LE(8000, 24);
  wav.writeUInt32LE(8000, 28);
  wav.writeUInt16LE(1, 32);
  wav.writeUInt16LE(8, 34);
  wav.write('data', 36);
  wav.writeUInt32LE(samples, 40);
  return wav;
}

async function serveSilentMedia(route: Route, headType = 'audio/wav') {
  const audio = silentWav();
  if (route.request().method() === 'HEAD') {
    return route.fulfill({ contentType: headType, headers: { 'accept-ranges': 'bytes', 'content-length': String(audio.length) } });
  }
  const range = /^bytes=(\d+)-(\d*)$/.exec(route.request().headers().range ?? '');
  if (!range) return route.fulfill({ contentType: 'audio/wav', body: audio });
  const start = Number(range[1]);
  const end = range[2] ? Number(range[2]) : audio.length - 1;
  return route.fulfill({
    status: 206,
    contentType: 'audio/wav',
    headers: { 'accept-ranges': 'bytes', 'content-range': `bytes ${start}-${end}/${audio.length}` },
    body: audio.subarray(start, end + 1)
  });
}

test('shows Up Next and waits for confirmation before advancing', async ({ page }) => {
  await page.addInitScript(() => {
    localStorage.setItem('froststream:playback-modes', '{"autoplay":true}');
    localStorage.setItem('froststream:playback-preferences:tester', '{"confirmNext":true}');
  });
  await page.route('**/api/media/watch/one', route => serveSilentMedia(route));
  await page.route('**/api/metadata/two', route => route.fulfill({ json: { ...detail, mediaGuid: 'two', title: 'Next video' } }));
  await page.goto('/watch/one');
  const video = page.locator('video');
  await expect.poll(() => video.evaluate(element => (element as HTMLVideoElement).readyState)).toBeGreaterThan(1);
  await video.evaluate(element => (element as HTMLVideoElement).pause());
  await video.dispatchEvent('ended');
  await expect(page.getByText('Continue watching?')).toBeVisible();
  await page.clock.fastForward(6000);
  await expect(page).toHaveURL(/\/watch\/one$/);
  await page.getByRole('button', { name: 'Cancel', exact: true }).click();
  await expect(page.getByText('Continue watching?')).toBeHidden();
  await page.locator('video').dispatchEvent('ended');
  await page.getByRole('button', { name: 'Play now' }).click();
  await expect(page).toHaveURL(/\/watch\/two$/);
});

test('keeps watch-state requests private and switches to compact audio playback', async ({ page }) => {
  await page.addInitScript(() => sessionStorage.setItem('froststream:private-viewing', 'true'));
  let requests = 0;
  page.on('request', request => {
    if (new URL(request.url()).pathname.endsWith('/watch-state')) requests++;
  });
  await page.route('**/api/media/watch/one**', route => serveSilentMedia(route, 'video/mp4'));
  await page.goto('/watch/one?t=8');
  await expect(page.getByRole('button', { name: 'Private viewing on' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Mark watched' })).toBeDisabled();
  await expect.poll(() => page.locator('video').evaluate(video => (video as HTMLVideoElement).currentTime)).toBe(8);
  await page.getByRole('button', { name: 'Audio only' }).click();
  await expect.poll(() => page.locator('audio').evaluate(audio => (audio as HTMLAudioElement).currentTime)).toBe(8);
  await page.locator('audio').dispatchEvent('ended');
  await page.getByRole('button', { name: 'Return to video' }).click();
  await expect(page.getByRole('button', { name: 'Audio only' })).toBeVisible();
  expect(requests).toBe(0);
});

test('renders archived captions as a transcript and applies separate seek intervals', async ({ page }) => {
  await page.addInitScript(() => {
    localStorage.setItem('froststream:playback-preferences:tester', '{"seekBackward":7,"seekForward":24,"subtitleLanguage":"en"}');
  });
  await page.route('**/api/media/watch/one', route => serveSilentMedia(route));
  await page.route('**/api/media/watch/one/captions', route => route.fulfill({
    json: [{ url: '/api/media/watch/one/captions/en', name: 'English', languageCode: 'en', captionType: 'subtitles', renderer: 'native' }]
  }));
  await page.route('**/api/media/watch/one/captions/en', route => route.fulfill({
    contentType: 'text/vtt', body: 'WEBVTT\n\n00:00:01.000 --> 00:00:03.000\n<b>Sample caption</b>\n'
  }));
  await page.route('**/api/metadata/one/technical', route => route.fulfill({
    json: { streams: [], chapters: [
      { title: 'Chapter', startTicks: 30000000, endTicks: 50000000 },
      { title: '[SponsorBlock]: Sponsor', startTicks: 50000000, endTicks: 100000000 }
    ] }
  }));
  await page.goto('/watch/one');
  await expect(page.locator('media-seek-button[seconds="-7"]').first()).toBeAttached();
  await expect(page.locator('media-seek-button[seconds="24"]').first()).toBeAttached();
  await expect(page.locator('media-time-slider-chapters > .media-time-slider-chapter')).toHaveCount(4);
  await expect(page.locator('media-time-slider-markers > div')).toHaveCount(1);
  await expect.poll(() => page.locator('video').evaluate(video => (video as HTMLVideoElement).textTracks[0]?.mode)).toBe('showing');
  await page.getByRole('button', { name: 'Transcript', exact: true }).click();
  const transcript = page.getByRole('region', { name: 'Transcript' });
  await expect(transcript.getByText('Sample caption')).toBeVisible();
  const download = page.waitForEvent('download');
  await transcript.getByRole('button', { name: 'Download transcript' }).click();
  expect((await download).suggestedFilename()).toBe('transcript-en.txt');
});

test('skips archived sponsor ranges and copies the current FrostStream timestamp', async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await page.addInitScript(() => {
    localStorage.setItem('froststream:playback-preferences:tester', '{"skipSponsors":true}');
  });
  await page.route('**/api/metadata/one/versions', route => route.fulfill({
    json: { versions: [{ versionNum: 2, storageKey: 'default' }, { versionNum: 1, storageKey: 'default' }] }
  }));
  await page.route('**/api/media/watch/one?**', route => serveSilentMedia(route));
  await page.route('**/api/metadata/one/technical', route => route.fulfill({
    json: { streams: [], chapters: [{ title: '[SponsorBlock]: Sponsor', startTicks: 50000000, endTicks: 100000000 }] }
  }));
  await page.goto('/watch/one?t=6');
  const markers = page.locator('media-time-slider-markers > div');
  await expect(markers).toHaveCount(1);
  const slider = page.locator('media-time-slider');
  await slider.focus();
  await expect(page.locator('media-time-slider-chapter-title')).toHaveText('[SponsorBlock]: Sponsor');
  const video = page.locator('video');
  await video.evaluate(element => (element as HTMLVideoElement).play());
  await expect.poll(() => video.evaluate(element => (element as HTMLVideoElement).currentTime)).toBeGreaterThanOrEqual(10);
  await video.evaluate(element => (element as HTMLVideoElement).pause());
  await page.getByRole('button', { name: 'Copy timestamp link' }).click();
  const link = await page.evaluate(() => navigator.clipboard.readText());
  expect(new URL(link).pathname).toBe('/watch/one');
  expect(Number(new URL(link).searchParams.get('t'))).toBeGreaterThanOrEqual(10);

  const actions = page.getByRole('group', { name: 'Personal video actions' });
  await actions.getByRole('button', { name: 'Chapters', exact: true }).click();
  const chapters = page.getByRole('region', { name: 'Chapters', exact: true });
  await expect(chapters).toBeVisible();
  const actionsBox = (await actions.boundingBox())!;
  expect((await chapters.boundingBox())!.y).toBeGreaterThanOrEqual(actionsBox.y + actionsBox.height);
  await chapters.getByRole('button', { name: '0:05 [SponsorBlock]: Sponsor' }).click();
  await expect.poll(() => video.evaluate(element => Math.floor((element as HTMLVideoElement).currentTime))).toBe(5);
  await video.evaluate(element => (element as HTMLVideoElement).pause());

  const version = page.getByRole('button', { name: /^Version/ });
  await version.click();
  await page.getByRole('menuitemradio', { name: 'Version 1' }).click();
  await expect(markers).toHaveCount(0);
  await version.click();
  await page.getByRole('menuitemradio', { name: 'Version 2' }).click();
  await expect(markers).toHaveCount(1);
});

test('skips an Up Next candidate and advances after the renewed countdown', async ({ page }) => {
  await page.clock.install();
  await page.addInitScript(() => localStorage.setItem('froststream:playback-modes', '{"autoplay":true}'));
  await page.route('**/api/metadata?*', route => route.fulfill({
    json: { items: [
      { ...detail, mediaGuid: 'two', title: 'Second video' },
      { ...detail, mediaGuid: 'three', title: 'Third video' }
    ] }
  }));
  await page.route('**/api/metadata/three', route => route.fulfill({
    json: { ...detail, mediaGuid: 'three', title: 'Third video' }
  }));
  await page.route('**/api/media/watch/one', route => serveSilentMedia(route));
  await page.goto('/watch/one');
  const video = page.locator('video');
  await expect.poll(() => video.evaluate(element => (element as HTMLVideoElement).readyState)).toBeGreaterThan(1);
  await video.evaluate(element => (element as HTMLVideoElement).pause());
  await video.dispatchEvent('ended');
  await expect(page.getByText('Up next in 5s')).toBeVisible();
  await page.getByRole('button', { name: 'Skip', exact: true }).click();
  await expect(page.getByText('Third video', { exact: true })).toHaveCount(2);
  await page.clock.fastForward(6000);
  await expect(page).toHaveURL(/\/watch\/three$/);
});

test('saves playback preferences under the signed-in profile', async ({ page }) => {
  await page.goto('/profile/playback');
  await page.getByLabel('Preferred subtitle language').fill('es');
  await page.getByLabel('Preferred audio language').fill('ja');
  await page.getByLabel('Seek forward (seconds)').fill('30');
  await page.getByLabel('Automatically skip archived SponsorBlock segments').check();
  await page.getByRole('button', { name: 'Save preferences' }).click();
  await expect(page.getByRole('status')).toHaveText('Playback preferences saved.');
  await page.reload();
  await expect(page.getByLabel('Preferred subtitle language')).toHaveValue('es');
  await expect(page.getByLabel('Preferred audio language')).toHaveValue('ja');
  await expect(page.getByLabel('Seek forward (seconds)')).toHaveValue('30');
  await expect(page.getByLabel('Automatically skip archived SponsorBlock segments')).toBeChecked();
});
