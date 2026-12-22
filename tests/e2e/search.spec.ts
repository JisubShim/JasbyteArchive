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

test('both lists accept filters alone and keep list sorting separate from ranked search', async ({page, baseURL}) => {
  const { csrf_token } = await (await page.request.get('/api/v1/session')).json();
  const ids: string[] = [];
  for (let i = 0; i < 7; i++) {
    const created = await page.request.post('/api/v1/documents', {
      headers: { Origin:baseURL!, 'X-CSRF-Token':csrf_token },
      data: {title:'필터 예제 ' + i, body:'합성 자료', tags:['검색검증Unity'], category:'Game Development',
        status:i === 6 ? 'archived' : 'inbox'},
    });
    expect(created.status()).toBe(201);
    ids.push((await created.json()).id);
  }
  const rows = page.locator('#results .note-link');
  const query = page.getByLabel('검색어');
  const tag = page.getByLabel('태그', {exact:true});
  const sort = page.getByLabel('정렬');
  for (const path of ['/search/', '/notes/']) {
    await page.goto(path);
    if (path === '/search/') {
      await expect(query).toBeFocused();
      await expect(page.locator('#results')).toContainText('검색어나 필터');
    }
    await tag.fill(' 검색검증Unity ');
    await tag.press('Enter');
    await expect(rows).toHaveCount(6);
    await sort.selectOption('title');
    const links = ids.slice(0,6).map(id => '/notes/view/?id=' + id);
    await expect.poll(() => rows.evaluateAll(nodes => nodes.map(n => n.getAttribute('href')))).toEqual(links);
    await page.getByLabel('분류').selectOption('Game Development');
    await page.getByLabel('유형').selectOption('knowledge');
    await page.getByLabel('상태').selectOption('archived');
    await expect(rows).toHaveText(['필터 예제 6']);
    await query.fill('예제');
    await query.press('Enter');
    await expect(sort).toBeHidden();
    await expect(rows).toHaveText(['필터 예제 6']);
    await query.fill('');
    await expect(sort).toBeVisible();
    await expect(sort).toHaveValue('title');
    await expect(rows).toHaveText(['필터 예제 6']);
    await page.getByRole('button', {name:'초기화'}).click();
    await expect(tag).toHaveValue('');
    await expect(sort).toHaveValue('updated_at');
    await expect(page.getByLabel('상태')).toHaveValue('');
  }
});

test('composition and invalid input do not submit, and retry keeps the applied query', async ({page}) => {
  const requests: string[] = [];
  await page.route('**/api/v1/search?*', route => {
    requests.push(new URL(route.request().url()).searchParams.get('q')!);
    return requests.length === 1
      ? route.fulfill({ status:503, json:{error:{code:'UNAVAILABLE', message:'조회 실패'}} })
      : route.fulfill({ json:{total:0, page:1, limit:20, items:[]} });
  });
  await page.goto('/search/');
  const q = page.getByLabel('검색어');
  await q.fill('가'.repeat(201));
  await q.press('Enter');
  await expect(page.locator('#results')).toContainText('200자');
  await q.dispatchEvent('compositionstart');
  await q.fill('기록');
  await q.press('Enter');
  await q.dispatchEvent('compositionend');
  await q.press('Enter');
  await page.locator('#results').getByText('다시 시도').click();
  await expect(page.locator('#results')).toContainText('일치하는 문서가 없습니다');
  expect(requests).toEqual(['기록','기록']);
});
