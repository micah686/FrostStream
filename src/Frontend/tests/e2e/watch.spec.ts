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
    if (url.pathname === '/api/auth/me') body = { mode: 'multi-user', authenticated: true, profile: { name: 'Tester', initials: 'T', groups: [] } };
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

test('loads technical metadata on demand and reports missing metadata', async ({ page }) => {
  let requests = 0;
  page.on('request', request => { if (new URL(request.url()).pathname === '/api/metadata/one/technical') requests++; });
  await page.goto('/watch/one');
  await expect(page.getByRole('heading', { name: 'Archived video' })).toBeVisible();
  expect(requests).toBe(0);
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
  for (const name of ['Bookmark', 'Pin', 'Dismiss', 'Manage tags']) {
    const button = actions.getByRole('button', { name, exact: true });
    await expect(button).toBeVisible();
    await expect(button).toHaveClass(/\bbtn-sm\b/);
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
