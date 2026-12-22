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
  await page.getByRole('button', { name:'목차 1개' }).click();
  await page.locator('.outline a').click();
  await expect(page).toHaveURL(/#section-1$/);
  expect(external).toEqual([]);
});

test('long notes show the introduction and keep numbered section links usable across widths', async ({ page }) => {
  const url = '/notes/view/?id=3116aaa6-d7a2-4d41-b5de-201af54cdabc';
  const long = 'x'.repeat(240);
  const intro = '긴 글의 첫 문단입니다.';
  let count = 14;
  await page.route('**/api/v1/documents/*', route => route.fulfill({
    headers: { ETag: '"test"' },
    json: { title:'문서 읽기', status:'inbox', type:'knowledge', tags:['C#','개발'], category:'Inbox',
      updated_at:'2026-01-01', related_documents:[], related_ids:[],
      body:[intro, ...Array(count).fill('## 같은 제목\n\n세부 내용'), '~~~\n' + long + '\n~~~',
        '항목 | 내용\n---|---\n1 | ' + long].join('\n\n') },
  }));
  await page.setViewportSize({width:1366,height:768});
  await page.goto(url);
  const first = page.getByText(intro);
  await expect(first).toBeInViewport({ratio:1});
  expect(await page.evaluate(() => scrollY)).toBe(0);
  const body = (await page.locator('.markdown').boundingBox())!;
  expect(body.width).toBeGreaterThanOrEqual(760);
  expect((await page.locator('.outline').boundingBox())!.x).toBeGreaterThanOrEqual(body.x + body.width);
  const toggle = page.getByRole('button', {name:'목차 14개'});
  const links = page.locator('.outline a');
  for (const [width,height] of [[1024,768],[390,844]]) {
    await page.setViewportSize({width,height});
    await expect(toggle).toHaveAttribute('aria-expanded','false');
    await toggle.click();
    await expect(links).toHaveCount(14);
    await toggle.click();
    await expect(links.first()).toBeHidden();
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(width);
  }
  await toggle.press('Enter');
  await page.keyboard.press('Tab');
  await page.keyboard.press('Tab');
  await expect(links.nth(1)).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/#section-2$/);
  await expect(page.locator('#section-2')).toBeFocused();
  await expect(links.nth(1)).toHaveAttribute('aria-current','location');
  await expect(links.first()).toBeHidden();
  const length = await page.evaluate(() => history.length);
  await page.locator('#section-5').evaluate(h => h.scrollIntoView());
  await expect(links.nth(4)).toHaveAttribute('aria-current','location');
  expect(await page.evaluate(() => history.length)).toBe(length);
  await page.goBack();
  await expect(page).toHaveURL(url);
  await page.goForward();
  await expect(page.locator('#section-2')).toBeFocused();
  await expect(links.nth(1)).toHaveAttribute('aria-current','location');
  await page.setViewportSize({width:1366,height:768});
  await expect(page.locator('#section-2')).toBeInViewport();
  await expect(links.nth(1)).toHaveAttribute('aria-current','location');
  await page.locator('#section-5').evaluate(h => h.scrollIntoView());
  await expect(links.nth(4)).toHaveAttribute('aria-current','location');
  await page.setViewportSize({width:1024,height:768});
  await expect(page.locator('#section-2')).not.toBeInViewport();
  count = 4;
  await page.goto(url + '&direct#section-3');
  await expect(page.locator('#section-3')).toBeFocused();
  count = 0;
  await page.goto(url);
  await expect(first).toBeVisible();
  await expect(page.locator('.outline')).toHaveCount(0);
});

test('detail highlights local C# tokens and copies only the chosen original code', async ({page, baseURL}) => {
  const first = 'public int Count = 1;';
  const second = '    // <img src="https://example.invalid/x" onerror="alert(1)">\n\n\treturn "<script>";  ';
  const attempts:string[] = [];
  const external:string[] = [];
  await page.exposeFunction('copyCode', (source:string) => attempts.push(source));
  await page.addInitScript(() => {
    Object.defineProperty(navigator, 'clipboard', {
      value: {writeText:Reflect.get(window,'copyCode')}, configurable:true,
    });
  });
  await page.route('**/*', route => {
    if (new URL(route.request().url()).origin === baseURL) return route.continue();
    external.push(route.request().url());
    return route.abort();
  });
  await page.route('**/api/v1/documents/*', route => route.fulfill({
    headers:{ETag:'"test"'},
    json:{title:'코드',status:'inbox',type:'knowledge',tags:[],category:'Inbox',
      updated_at:'2026-01-01',related_documents:[],related_ids:[],
      body:['~~~cs',first,'~~~','','~~~C# example',second,'~~~','','~~~unknown',first,'~~~'].join('\n')},
  }));
  await page.goto('/notes/view/?id=3116aaa6-d7a2-4d41-b5de-201af54cdabc');
  const blocks = page.locator('.code-block');
  const code = blocks.locator('code');
  await expect(code.nth(0).locator('span').first()).toBeVisible();
  await expect(code.nth(1).locator('span').first()).toBeVisible();
  await expect(code.nth(2).locator('span')).toHaveCount(0);
  await expect(blocks.locator('img,script')).toHaveCount(0);
  expect(await code.allTextContents()).toEqual([first,second,first]);
  expect(attempts).toEqual([]);
  const copy = blocks.nth(1).getByRole('button',{name:'복사'});
  const status = blocks.nth(1).getByRole('status');
  await copy.click();
  await expect(status).toHaveText('복사됨');
  expect(attempts).toEqual([second]);
  await page.evaluate(() => {
    navigator.clipboard.writeText = async () => { throw new DOMException('Denied','NotAllowedError'); };
  });
  await copy.click();
  await expect(status).toContainText('직접 선택');
  await expect(status).not.toContainText('복사됨');
  expect(await code.nth(1).textContent()).toBe(second);

  await page.route(/\/csharp\.[^/]+\.js$/, route => route.abort());
  await page.reload();
  await expect(code.first()).toHaveAttribute('data-highlight','unavailable');
  expect(await code.allTextContents()).toEqual([first,second,first]);
  await copy.click();
  await expect(status).toHaveText('복사됨');
  expect(attempts).toEqual([second,second]);
  expect(external).toEqual([]);
});
