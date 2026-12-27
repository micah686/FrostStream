import { test, expect } from '@playwright/test';
import { mockApi } from '../support/api';

test('provider templates populate editable values without activating a method', async ({ page }) => {
  const writes: string[] = [];
  await mockApi(page, async (route, url) => {
    if (url.pathname === '/api/auth/me') {
      await route.fulfill({ json: { mode: 'multi-user', authenticated: true, canManageAuthentication: true,
        profile: { name: 'Owner', initials: 'O', groups: ['admins'] } } });
      return true;
    }
    if (url.pathname !== '/api/auth/settings') return false;
    if (route.request().method() !== 'GET') writes.push(route.request().method());
    await route.fulfill({ json: {
      mode: 'None', username: '', passkeys: [], profiles: [{ subject: 'local', name: 'Owner' }],
      oidc: { bundled: false, origin: '', claim: 'sub' }, proxy: { header: 'Remote-User', address: '' },
      peer: '192.0.2.4'
    } });
    return true;
  });
  await page.goto('/settings');
  await page.getByRole('link', { name: 'Authentication', exact: true }).click();
  await page.getByRole('button', { name: /OIDC \(SSO\)/ }).click();
  for (const [name, path] of [['Rauthy', '/auth/v1/'], ['Authentik', '/application/o/froststream/'], ['Keycloak', '/realms/froststream']]) {
    await page.getByLabel('Provider template').selectOption(name);
    await expect(page.getByLabel('Issuer URL')).toHaveValue('https://id.example.com' + path);
    await expect(page.getByLabel('Redirect URI')).toHaveValue(new URL('/auth/oidc/callback', page.url()).href);
  }
  await page.getByRole('button', { name: /Proxy header/ }).click();
  await page.getByLabel('Proxy template').selectOption({ label: 'Authentik' });
  await expect(page.getByLabel('Username header')).toHaveValue('X-authentik-username');
  await expect(page.getByText('Current method', { exact: false })).toContainText('None');
  expect(writes).toEqual([]);
});

test('shared login reveals profiles only after the household signs in', async ({ page }) => {
  let picker = false;
  await mockApi(page, async (route, url) => {
    if (url.pathname !== '/api/auth/signin') return false;
    if (route.request().method() === 'POST') {
      expect(route.request().headers()['x-froststream-login']).toBe('1');
      expect(route.request().postDataJSON().password).toBe('household-password');
      picker = true;
    }
    await route.fulfill({ json: { mode: 'Shared', password: true, picker, profiles: picker ? ['Owner', 'Jamie'] : [] } });
    return true;
  });
  await page.goto('/signin');
  await page.getByLabel('Household password').fill('household-password');
  await expect(page.getByText('Jamie')).toHaveCount(0);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('button', { name: 'Jamie' })).toBeVisible();
});
