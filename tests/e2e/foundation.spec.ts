import { test, expect } from '@playwright/test';

test('built home connects to the local API without external requests', async ({ page, baseURL }) => {
  const blocked: string[] = [];
  await page.route('**/*', route => {
    const url = new URL(route.request().url());
    if (url.origin === baseURL) return route.continue();
    blocked.push(url.origin);
    return route.abort();
  });

  const health = page.waitForResponse(baseURL + '/api/v1/health');
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Jasbyte Archive' })).toBeVisible();
  expect((await health).status()).toBe(200);
  await expect(page.getByRole('status')).toHaveText('연결됨');
  expect(blocked).toEqual([]);
});
