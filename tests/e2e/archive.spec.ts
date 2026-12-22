import { test, expect } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

test('capture, find, edit, link, export, trash, restore and follow the same link', async ({ page, baseURL }, info) => {
  const blocked: string[] = [];
  await page.route('**/*', route => {
    if (new URL(route.request().url()).origin === baseURL) return route.continue();
    blocked.push('external');
    return route.abort();
  });

  const api = page.request;
  const { csrf_token } = await (await api.get('/api/v1/session')).json();
  const target = '캐시 일관성';
  const title = '풀 반환 후 구독 해제';
  let targetId = '';
  for (let i = 0; i < 9; i++) {
    const result = await api.post('/api/v1/documents', {
      headers: { Origin: baseURL!, 'X-CSRF-Token': csrf_token },
      data: { title: i < 2 ? target : '자료 ' + i, body: '합성 자료 ' + i, category:i ? 'Ideas' : 'Programming' },
    });
    expect(result.status()).toBe(201);
    if (!i) targetId = (await result.json()).id;
  }

  const click = (name: string) => page.getByRole('button', {name, exact:true}).click();
  const follow = (name: string) => page.getByRole('link', {name, exact:true}).click();
  await page.goto('/');
  await page.locator('#home-actions a').click();
  const body = page.locator('#body');
  await expect(body).toBeFocused();
  await body.fill(title);
  await click('저장');
  await expect(page.locator('h1')).toHaveText(title);
  const source = page.url();
  await expect(page.locator('#document')).toContainText('외부 전송 금지');

  await follow('검색');
  await page.getByLabel('검색어').fill('구독 풀');
  await click('검색');
  await follow(title);
  await follow('편집');
  await expect(body).toHaveValue(title);
  await expect(page.locator('#render')).toContainText(title);
  await body.fill(title + '\n\n## 해결 방법\n\n연결을 확인한다.');
  await page.locator('#tags').fill('Unity\nC#');
  await page.getByLabel('관련 문서 제목').fill('일관성');
  await click('문서 찾기');
  await expect(page.locator('#related .entry')).toHaveCount(2);
  await page.locator('#related .entry').filter({hasText:'Programming'}).getByRole('button').click();
  await click('저장');
  await expect(page.locator('h1')).toHaveText(title);
  await expect(page.locator('.markdown h2')).toHaveText('해결 방법');
  await follow(target);
  await expect(page).toHaveURL(new RegExp(targetId + '$'));

  page.once('dialog', d => d.accept());
  const downloading = page.waitForEvent('download');
  await click('더보기');
  await click('Markdown 내보내기');
  const download = await downloading;
  expect(download.suggestedFilename()).toBe(targetId + '.md');
  const original = join(info.config.metadata.archiveRoot, 'vault', 'notes', target + '.md');
  expect(readFileSync(await download.path())).toEqual(readFileSync(original));
  page.once('dialog', d => d.dismiss());
  await click('더보기');
  await click('휴지통으로 이동');
  await expect(page.locator('h1')).toHaveText(target);
  page.once('dialog', d => d.accept());
  await click('더보기');
  await click('휴지통으로 이동');
  await expect(page.locator('#trash')).toContainText(target);
  await page.goto(source);
  await expect(page.locator('#document')).toContainText('이용할 수 없는 문서');
  await expect(page.locator('#document')).not.toContainText(target);
  await follow('휴지통');
  await click('복구');
  await expect(page.locator('h1')).toHaveText(target);
  await page.goto(source);
  await follow(target);
  await expect(page).toHaveURL(new RegExp(targetId + '$'));
  await expect(page.locator('.markdown')).toContainText('합성 자료 0');
  expect(blocked).toEqual([]);
});

test('detail actions respect cancellation, export ETag and a newer revision', async ({page, baseURL}) => {
  const api = page.request;
  const {csrf_token} = await (await api.get('/api/v1/session')).json();
  const headers = {Origin:baseURL!, 'X-CSRF-Token':csrf_token};
  const data = {title:'버전 확인', body:'이전', status:'inbox', category:'Inbox', type:'knowledge',
    tags:[], related_ids:[], ai_policy:'local_only'};
  const {id} = await (await api.post('/api/v1/documents', {headers, data})).json();
  const path = '/api/v1/documents/' + id;
  const etag = (await api.get(path)).headers().etag;
  await page.goto('/notes/view/?id=' + id);
  const more = page.getByRole('button', {name:'더보기'});
  await more.press('Enter');
  await page.keyboard.press('Tab');
  await expect(page.getByRole('link', {name:'보관',exact:true})).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(more).toBeFocused();
  await expect(more).toHaveAttribute('aria-expanded','false');

  const attempts: string[] = [];
  let downloads = 0;
  page.on('download', () => downloads++);
  page.on('request', req => {
    if (req.method() === 'DELETE' || req.url().endsWith('/export')) attempts.push(req.headers()['if-match']);
  });
  const action = async (name:string, accept:boolean) => {
    await more.click();
    page.once('dialog', dialog => accept ? dialog.accept() : dialog.dismiss());
    await page.getByRole('button',{name}).click();
    await expect(more).toHaveAttribute('aria-expanded','false');
  };
  await action('Markdown 내보내기',false);
  await action('휴지통으로 이동',false);
  expect(attempts).toEqual([]);
  await page.route('**/export', route => route.fulfill({headers:{ETag:'"different"'},body:'다른 파일'}), {times:1});
  await action('Markdown 내보내기',true);
  const retry = page.getByRole('link',{name:'최신 원본 다시 확인'});
  await expect(retry).toBeVisible();
  expect((await api.put(path, {headers:{...headers,'If-Match':etag},data:{...data,body:'최신'}})).ok()).toBe(true);
  for (const name of ['Markdown 내보내기','휴지통으로 이동']) {
    const response = page.waitForResponse(r => r.url().endsWith(name === 'Markdown 내보내기' ? '/export' : path));
    await action(name,true);
    expect((await response).status()).toBe(409);
    await expect(retry).toBeVisible();
  }
  expect(downloads).toBe(0);
  expect(attempts).toEqual([etag,etag,etag]);
  expect((await (await api.get(path)).json()).body).toBe('최신');
});
