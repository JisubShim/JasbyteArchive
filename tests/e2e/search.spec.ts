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

test('reset clears saved filters and cancels a pending search without replaying it', async ({page}) => {
  const query = '초기화검증';
  const tag = '태그검증';
  const searches: string[] = [];
  let release!: () => void;
  const pending = new Promise<void>(resolve => { release = resolve; });
  await page.route('**/api/v1/search?*', async route => {
    const q = new URL(route.request().url()).searchParams.get('q')!;
    searches.push(q);
    if (q === query + '중') await pending;
    await route.fulfill({json:{total:0, page:1, limit:20, items:[]}});
  });
  const input = page.getByLabel('검색어');
  const results = page.locator('#results');
  const saved = () => page.evaluate(() => JSON.stringify(sessionStorage));
  await page.goto('/search/');
  await page.locator('#tag').fill(tag);
  await input.fill(query);
  await input.press('Enter');
  await expect(results).toContainText('문서 0개');
  expect(await saved()).toContain(query);
  await input.fill(query + '중');
  const sent = page.waitForRequest('**/api/v1/search?*');
  await input.press('Enter');
  const request = await sent;
  const cancelled = page.waitForEvent('requestfailed', r => r === request);
  await page.getByRole('button', {name:'초기화'}).click();
  release();
  await cancelled;
  await expect(results).toContainText('검색어나 필터를 입력하세요');
  expect(await saved()).not.toContain(query);
  expect(await saved()).not.toContain(tag);
  await page.reload();
  await expect(results).toContainText('검색어나 필터를 입력하세요');
  await expect(input).toHaveValue('');
  expect(searches).toEqual([query, query + '중']);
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
    await page.goto(path === '/notes/' ? '/notes/?status=inbox' : path);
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
    const refreshed = path === '/notes/' ? page.waitForRequest('**/api/v1/documents?*') : undefined;
    await page.getByRole('button', {name:'초기화'}).click();
    await expect(tag).toHaveValue('');
    await expect(sort).toHaveValue('updated_at');
    await expect(page.getByLabel('상태')).toHaveValue('');
    await expect(page).toHaveURL(path);
    if (refreshed) {
      const params = new URL((await refreshed).url()).searchParams;
      expect(Object.fromEntries(params)).toEqual({sort:'updated_at', page:'1'});
      await expect(rows.first()).toBeVisible();
      await expect(rows.filter({hasText:'필터 예제 6'})).toHaveCount(0);
    } else {
      await expect(page.locator('#results')).toContainText('검색어나 필터를 입력하세요');
    }
    expect(await page.evaluate(() => JSON.stringify(sessionStorage))).not.toContain('검색검증Unity');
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

test('returning from details restores the row on fresh results and corrects a removed page', async ({page}) => {
  const query = '오브젝트복원검사';
  const tag = 'Unity복원검사';
  const items = Array.from({length:45}, (_, i) => ({
    id:'00000000-0000-4000-8000-' + String(i).padStart(12, '0'),
    title:query + ' ' + i, category:'Game Development', type:'knowledge', tags:[tag],
    updated_at:'2026-01-01', status:'inbox', excerpt:'목록에만 표시할 문장',
  }));
  let fail = false;
  await page.route('**/api/v1/search?*', route => {
    const params = new URL(route.request().url()).searchParams;
    expect(params.get('q')).toBe(query);
    expect(params.get('tag')).toBe(tag);
    expect(params.has('sort')).toBe(false);
    if (fail) return route.fulfill({ status:503, json:{error:{code:'UNAVAILABLE',message:'조회 실패'}} });
    const current = Number(params.get('page'));
    return route.fulfill({json:{total:items.length, page:current, limit:20,
      items:items.slice(20 * (current-1), 20 * current)}});
  });
  await page.route('**/api/v1/documents/*', route => {
    const note = items.find(item => route.request().url().endsWith(item.id))!;
    return route.fulfill({headers:{ETag:'"first"'},json:{...note, body:'본문', related_documents:[]}});
  });
  await page.goto('/search/');
  const q = page.getByLabel('검색어');
  await q.fill(query);
  await page.locator('#tag').fill(tag);
  await q.press('Enter');
  const next = page.getByRole('button',{name:'다음'});
  await next.click();
  const rows = page.locator('#results .note-link');
  await expect(rows.first()).toHaveText(items[20].title);
  const storage = () => page.evaluate(() => JSON.stringify([location.href,history.state,localStorage]));
  for (const index of [7, 8, 9]) {
    const row = rows.nth(index);
    await row.evaluate(link => link.scrollIntoView({block:'center'}));
    const top = (await row.boundingBox())!.y;
    await row.press('Enter');
    await expect(page.locator('h1')).toHaveText(items[20+index].title);
    await page.goBack();
    await expect(row).toBeFocused();
    await expect(row).toHaveText(items[20+index].title);
    await expect(q).toHaveValue(query);
    await expect(page.locator('#tag')).toHaveValue(tag);
    expect(Math.abs((await row.boundingBox())!.y - top)).toBeLessThan(2);
  }
  expect(await storage()).not.toContain(query);
  expect(await storage()).not.toContain(tag);
  expect(await page.evaluate(() => JSON.stringify(sessionStorage))).not.toContain('목록에만 표시할 문장');
  await page.goForward();
  await expect(page.locator('h1')).toHaveText(items[29].title);
  items.splice(29,1);
  fail = true;
  await page.goBack();
  await expect(page.locator('#results')).toContainText('조회 실패');
  await expect(rows).toHaveCount(0);
  fail = false;
  await page.locator('#results button').click();
  await expect(rows.nth(9)).toBeFocused();
  await expect(rows.nth(9)).toHaveText(query + ' 30');
  await next.click();
  await expect(rows).toHaveCount(4);
  await rows.first().click();
  await expect(page.locator('h1')).toHaveText(items[40].title);
  items.splice(40);
  await page.goBack();
  await expect(rows.first()).toBeFocused();
  await expect(rows.first()).toHaveText(items[20].title);
  await expect(next).toBeDisabled();
  await page.getByRole('button',{name:'초기화'}).click();
  await expect(q).toHaveValue('');
  expect(await page.evaluate(() => JSON.stringify(sessionStorage))).not.toContain(query);
});

test('results mark literal matches safely and tag buttons change only the tag filter', async ({page}) => {
  const title = '오브젝트와 C++';
  const excerpt = '## ' + title + '\n\nC++ <img src=x> 오브젝트';
  let params: URLSearchParams;
  await page.route('**/api/v1/search?*', route => {
    params = new URL(route.request().url()).searchParams;
    return route.fulfill({ json:{total:1, page:1, limit:20, items:[
      {id:'1', title, excerpt, status:'inbox', tags:['C#','C++'], category:'Programming'},
    ]} });
  });
  await page.goto('/notes/');
  await page.keyboard.press('Control+k');
  const q = page.getByLabel('검색어');
  await expect(q).toBeFocused();
  await page.locator('#category').selectOption('Programming');
  await page.locator('#tag').fill('C#');
  await q.fill('c++ 오브젝트');
  await q.press('Enter');
  await expect(page.locator('.entry p')).toHaveText('C++ <img src=x> 오브젝트');
  await expect(page.locator('.entry img')).toHaveCount(0);
  await expect(page.locator('.note-link mark')).toHaveText(['오브젝트','C++']);
  await expect(page.locator('.entry p mark')).toHaveText(['C++','오브젝트']);
  await page.getByRole('button', {name:'#C++', exact:true}).click();
  await expect.poll(() => params.get('tag')).toBe('C++');
  expect(params!.get('category')).toBe('Programming');
  expect(params!.get('q')).toBe('c++ 오브젝트');
  expect(params!.get('page')).toBe('1');
});

test('filters cannot submit a native GET or lose text before initialization', async ({page}) => {
  let ready!: () => void;
  const scripts = new Promise<void>(resolve => { ready = resolve; });
  await page.route('**/*.js', async route => {
    await scripts;
    await route.continue();
  });
  await page.goto('/search/', {waitUntil:'commit'});
  const q = page.getByLabel('검색어');
  try {
    await expect(q).toBeDisabled();
    await expect(page.getByRole('button',{name:'검색', exact:true})).toBeDisabled();
  } finally {
    ready();
  }
  await q.fill('구독 풀');
  await q.press('Enter');
  await expect(q).toHaveValue('구독 풀');
  await expect(page).toHaveURL(/\/search\/$/);
});
