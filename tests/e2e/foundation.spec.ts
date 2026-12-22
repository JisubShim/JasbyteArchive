import { test, expect } from '../fixture';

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
  await expect(page.locator('#health')).toHaveText('연결됨');
  expect(blocked).toEqual([]);
});

test('navigation icons keep their size if a stylesheet fails to load', async ({ page }) => {
  await page.setViewportSize({ width: 2560, height: 1304 });
  let missing = 0;
  await page.route('**/*.css', route => {
    missing++;
    return route.fulfill({ status: 404, body: '' });
  });
  await page.goto('/');
  expect(missing).toBeGreaterThan(0);
  const homeIcon = page.locator('nav svg').first();
  await expect(homeIcon).toHaveCSS('width', '19px');
  await expect(homeIcon).toHaveCSS('height', '19px');
  await expect(homeIcon).toHaveCSS('fill', 'none');
  await expect(page.getByRole('link', { name: '설정', exact: true })).toBeInViewport();
});

test('an isolated server rejects the launcher origin and starts empty',async ({page,baseURL})=>{
  expect(baseURL).toMatch(/^http:\/\/127\.0\.0\.1:\d+$/);
  expect(new URL(baseURL!).port).not.toBe('8000');
  const denied = await page.request.get('/api/v1/health',{headers:{Origin:'http://127.0.0.1:8000'}});
  expect(denied.status()).toBe(403);
  await page.request.get('/api/v1/session');
  const first = await page.request.get('/api/v1/documents');
  expect((await first.json()).total).toBe(0);
});
