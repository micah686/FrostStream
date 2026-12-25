import { test, expect } from '@playwright/test';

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


test('persists language, direction, subtitle appearance, and SponsorBlock preferences', async ({ page }) => {
  await page.goto('/profile/playback');
  await page.getByLabel('Preferred subtitles').fill('es');
  await page.getByLabel('Preferred audio').fill('ja');
  await page.getByLabel('Playback direction').selectOption('reverse');
  await page.getByLabel('Customize subtitles').check();
  await page.getByRole('combobox', { name: 'Position', exact: true }).selectOption('top');
  await page.getByRole('combobox', { name: 'Sponsor', exact: true }).selectOption('skip');

  await page.reload();
  await expect(page.getByLabel('Preferred subtitles')).toHaveValue('es');
  await expect(page.getByLabel('Preferred audio')).toHaveValue('ja');
  await expect(page.getByLabel('Playback direction')).toHaveValue('reverse');
  await expect(page.getByLabel('Customize subtitles')).toBeChecked();
  await expect(page.getByRole('combobox', { name: 'Position', exact: true })).toHaveValue('top');
  await expect(page.getByRole('combobox', { name: 'Sponsor', exact: true })).toHaveValue('skip');
});
