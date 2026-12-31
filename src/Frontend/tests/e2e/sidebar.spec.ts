import { test, expect } from '@playwright/test';

test.beforeEach(async ({ page }) => {
  let note = '';
  await page.route(url => url.pathname.startsWith('/api/'), async route => {
    const url = new URL(route.request().url());
    const path = url.pathname;
    let body: unknown = {items: []};
    if (path.includes('/audio') || path.includes('/statistics/')) return route.fulfill({status:404});
    if (path === '/api/system/capabilities') body = { deploymentMode: 'Lite', accessManagement: {}, integrations: {}, backups: {} };
    if (path === '/api/auth/me') body = { mode: 'single-user', authenticated: true, profile: {subject:'tester', name:'Tester', initials:'T', groups:[]} };
    if (path === '/api/metadata/accounts/7') body = { accountId:7, accountName:'Aurora', accountHandle:'aurora', platform:'test', mediaCount:5, unreadCount:3, avatarStoragePath:'avatar.png' };
    if (path === '/api/user/notes' && url.searchParams.get('targetType') === 'library-channel' && note)
      body = {items:[{targetType:'library-channel',targetId:'7',note}]};
    if (path === '/api/user/notes/library-channel/7') {
      if (route.request().method() === 'PUT') note = route.request().postDataJSON().note;
      if (route.request().method() === 'DELETE') { note = ''; return route.fulfill({status:204}); }
      if (!note) return route.fulfill({status:404});
      body = {note};
    }
    await route.fulfill({json:body});
  });
});

test('custom order, More and collapsed sections survive reload and carry over to mobile', async ({page}) => {
  await page.goto('/profile/appearance');
  const nav = page.getByLabel('Primary navigation');
  const button = (name:string) => nav.getByRole('button',{name,exact:true});
  await button('Customize').click();
  await button('Drag Jobs').dragTo(button('Drag Download'));
  await button('Move Shorts to More').click();
  await button('Done').click();
  await button('Personal library').click();
  await page.reload();
  await expect(button('Personal library')).toHaveAttribute('aria-expanded','false');
  await expect(nav.getByRole('link',{name:/^(Jobs|Download)$/})).toHaveText(['Jobs','Download']);
  await expect(nav.getByRole('link',{name:'Shorts'})).toHaveCount(0);
  await page.setViewportSize({width:390,height:844});
  await page.getByRole('button',{name:'Open navigation'}).click();
  await page.getByRole('button',{name:'More',exact:true}).click();
  await expect(page.getByRole('link',{name:'Shorts'})).toBeVisible();
  await page.getByRole('button',{name:'Customize'}).click();
  await page.getByRole('button',{name:'Restore Shorts'}).click();
  await page.getByRole('button',{name:'Done',exact:true}).click();
  await expect(page.getByRole('button',{name:'More',exact:true})).toHaveCount(0);
});

test('favorites show channel avatars and the personal unread count', async ({page}) => {
  await page.goto('/channel/7');
  await page.getByRole('button',{name:'Add to favorites'}).click();
  const favorite = page.getByLabel('Primary navigation').getByRole('link',{name:/Aurora/});
  await expect(favorite).toContainText('3');
  await expect(favorite.locator('img')).toHaveAttribute('src','/api/media/watch/accounts/7/avatar');
  await page.reload();
  await expect(favorite).toHaveAttribute('href','/channel/7');
  await page.getByRole('button',{name:'Remove from favorites'}).click();
  await expect(favorite).toHaveCount(0);
});

test('card appearance is shared with the settings overview', async ({page}) => {
  await page.goto('/profile/appearance');
  await page.getByLabel('Card density').selectOption('compact');
  await page.getByRole('combobox', {name:'Watched videos'}).selectOption('dim');
  await page.goto('/settings');
  await expect(page.getByLabel('Card density')).toHaveValue('compact');
  await expect(page.getByRole('combobox', {name:'Watched videos'})).toHaveValue('dim');
});

test('personal transfer restores navigation and video card choices', async ({page}) => {
  await page.goto('/settings');
  await page.getByLabel('Card density').selectOption('large');
  await page.getByLabel('Primary navigation').getByRole('button',{ name: 'Discovery' }).click();
  await page.goto('/profile/transfer');
  const download = page.waitForEvent('download');
  await page.getByRole('button',{ name:'Export JSON' }).click();
  const path = await (await download).path();
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  await page.getByLabel('Preference file').setInputFiles(path);
  page.once('dialog', dialog => dialog.accept());
  await page.getByRole('button',{ name:'Import',exact:true }).click();
  await expect(page.getByLabel('Primary navigation').getByRole('button',{ name: 'Discovery' })).toHaveAttribute('aria-expanded','false');
  await page.goto('/settings');
  await expect(page.getByLabel('Card density')).toHaveValue('large');
});

test('navigation settings update the sidebar immediately and restore its default layout', async ({ page }) => {
  await page.goto('/profile/navigation');
  const settings = page.getByRole('region', { name: 'Navigation', exact: true });
  const nav = page.getByLabel('Primary navigation');
  await settings.getByLabel('Section for Shorts').selectOption('More');
  await expect(nav.getByRole('link', { name: 'Shorts' })).toHaveCount(0);
  await settings.getByLabel('Expand More in sidebar').check();
  await expect(nav.getByRole('link', { name: 'Shorts' })).toBeVisible();
  await page.reload();
  await expect(settings.getByLabel('Section for Shorts')).toHaveValue('More');
  await settings.getByRole('button', { name: 'Reset to defaults' }).click();
  await expect(settings.getByLabel('Section for Shorts')).toHaveValue('Discovery');
});
