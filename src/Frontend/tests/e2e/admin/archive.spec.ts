import { test, expect } from '@playwright/test';
import { mockApi } from '../support/api';

test('preview a rule before saving it and restore settings on reload', async ({ page }) => {
  const source = 'https://example.org/channel';
  const records: Record<string,string> = {};
  await mockApi(page, async (route, url) => {
    if (url.pathname !== '/api/archive') return false;
    const { action, key, rule } = route.request().postDataJSON();
    if (action === 'save') records['rule:' + key] = JSON.stringify(rule);
    await route.fulfill({ json: action === 'preview'
      ? { sample: 3, matches: [{ title: 'Jazz session', seconds: 120 }] }
      : { records, sources: [source], used: 0 } });
    return true;
  });
  await page.goto('/admin/archive');
  await page.getByLabel('Channel or playlist URL').fill(source);
  await page.getByLabel('Require all phrases').fill('Jazz');
  await page.getByLabel('Mon', { exact: true }).check();
  await page.getByText('Preview recent scans').click();
  await expect(page.getByText('Jazz session')).toBeVisible();
  expect(records).toEqual({});
  await page.getByText('Save and enable').click();
  await expect(page.getByText('Changes saved.')).toBeVisible();
  await page.reload();
  await page.getByRole('button', { name: source }).click();
  await expect(page.getByLabel('Require all phrases')).toHaveValue('Jazz');
  await expect(page.getByLabel('Mon', { exact: true })).toBeChecked();
});
