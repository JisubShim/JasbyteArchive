import { test, expect } from '@playwright/test';

test('markdown displays code and tables without executing HTML or requesting images', async ({ page, baseURL }) => {
  const external: string[] = [];
  await page.route('**/*', route => {
    if (new URL(route.request().url()).origin === baseURL) return route.continue();
    external.push('blocked');
    return route.abort();
  });
  await page.route('**/api/v1/documents/*', route => route.fulfill({
    headers: { ETag: '"test"' },
    json: { title: '테스트', status: 'draft', type: 'knowledge', tags: [], category: 'Inbox',
      updated_at: '2026-01-01', related_documents: [], related_ids: [],
      body: ['## 제목', '', 'a | b', '---|---', '1 | 2', '', '~~~', '<code>', '~~~', '',
        '<img src="https://example.invalid/x" onerror="alert(1)">', '',
        '![대체](https://example.invalid/p.png) [x](javascript:alert(1)) [y](//example.invalid)',
        '[z](data:text/html,hello) [file](file:///x)'].join('\n') },
  }));
  await page.goto('/notes/view/?id=3116aaa6-d7a2-4d41-b5de-201af54cdabc');
  await expect(page.locator('.markdown code')).toHaveText('<code>');
  await expect(page.locator('.markdown td')).toHaveCount(2);
  await expect(page.locator('.markdown img,.markdown a,.markdown script')).toHaveCount(0);
  await page.locator('.outline a').click();
  await expect(page).toHaveURL(/#section-1$/);
  expect(external).toEqual([]);
});
