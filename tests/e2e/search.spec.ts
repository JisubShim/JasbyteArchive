import { test, expect } from '@playwright/test';

test('search preserves literal input and ignores old responses', async ({ page }) => {
  let release!: () => void;
  const delay = new Promise<void>(resolve => { release = resolve; });
  await page.route('**/api/v1/search?*', async route => {
    const q = new URL(route.request().url()).searchParams.get('q');
    if (q === 'old') await delay;
    await route.fulfill({ json:{ total:1, limit:20, page:1, items:[
      {id:'1', title:q, status:'draft', tags:[], category:'Inbox', excerpt:'<img src=x>'},
    ] } });
  });
  await page.goto('/search/');
  const input = page.getByLabel('검색어');
  await input.fill('old');
  const sent = page.waitForRequest('**/api/v1/search?*');
  await input.press('Enter');
  await sent;
  await input.fill('C# C++ %_');
  await input.press('Enter');
  await expect(page.locator('.note-link')).toHaveText('C# C++ %_');
  release();
  await expect(page.locator('.entry p')).toHaveText('<img src=x>');
  await expect(page.locator('.entry img')).toHaveCount(0);
  await expect(page).toHaveURL(/\/search\/$/);
  await expect(page.locator('.note-link')).toHaveText('C# C++ %_');
});
