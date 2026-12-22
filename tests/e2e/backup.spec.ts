import { expect, test } from '../fixture';
import { randomUUID } from 'node:crypto';
import { renameSync } from 'node:fs';
import { join } from 'node:path';

test('missing note requires confirmation and a new backup', async ({ page, baseURL, archiveRoot }) => {
  const requests: string[] = [];
  await page.route('**/*', route => {
    if (new URL(route.request().url()).origin === baseURL) return route.continue();
    requests.push('external');
    return route.abort();
  });
  const { csrf_token } = await (await page.request.get('/api/v1/session')).json();
  const title = 'fixture-marker-' + randomUUID();
  const note = await page.request.post('/api/v1/documents', {
    headers: { Origin: baseURL!, 'X-CSRF-Token': csrf_token },
    data: { title, body: 'backup check' },
  });
  expect(note.status()).toBe(201);
  const { id } = await note.json();
  renameSync(join(archiveRoot, 'vault', 'notes', title + '.md'),
    join(archiveRoot, title + '.away'));
  await page.goto('/settings/');
  const backup = page.getByRole('button', { name: '백업 만들기' });
  const state = page.locator('#state');
  const report = page.locator('#report');
  await backup.click();
  await expect(report).toContainText('검토 필요');
  await expect(report).toContainText('노트 누락 1개');
  await expect(state).toContainText(id);
  const confirm = page.getByRole('button', { name: '삭제 확인' });
  page.once('dialog', modal => modal.dismiss());
  await confirm.click();
  await page.reload();
  await expect(state).toContainText(id);
  page.once('dialog', modal => modal.accept());
  await confirm.click();
  await expect(state).toContainText('누락 확인 반영');
  await expect(state).not.toContainText(id);
  await backup.click();
  await expect(report).toContainText('백업 생성됨');
  await expect(report).not.toContainText('검증 완료');
  expect(requests).toEqual([]);
});

test('settings distinguishes damaged history and connection loss from success', async ({ page }) => {
  await page.setViewportSize({ width: 375, height: 720 });
  let calls = 0;
  await page.route('**/api/v1/backups', route => {
    calls++;
    if (calls === 1) return route.fulfill({ status: 503,
      json: { error: { code: 'PUBLICATION_CORRUPT', message: '게시 이력 손상' } } });
    return route.abort();
  });
  await page.goto('/settings/');
  const backup = page.locator('#backup');
  await backup.click();
  await expect(page.locator('#report')).toContainText('전체 백업 실패');
  await expect(page.locator('#rescue pre')).toBeVisible();
  await expect(page.locator('#rescue')).toContainText('rescue-notes');
  await expect(page.locator('#rescue')).toContainText('게시 이력은 제외');
  await page.locator('summary').filter({ hasText: '사용하던 데이터 위치' }).click();
  await page.locator('summary').filter({ hasText: '새 폴더에 복원' }).click();
  await expect(page.locator('main')).toContainText('ARCHIVE_DATA_DIR');
  await expect(page.locator('main')).toContainText('JasbyteArchiveData');
  await expect(page.locator('main')).not.toContainText('Split-Path');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  await backup.click();
  await expect(page.locator('#report')).toContainText('서버 응답');
  await expect(backup).toBeEnabled();
  expect(calls).toBe(2);
});

test('a previous launcher cannot report a verified backup through the updated page', async ({ page }) => {
  await page.route('**/api/v1/index/status', route => route.fulfill({
    json: { index_state: 'ready', count: 1, issues: [] },
  }));
  await page.route('**/api/v1/backups', route => route.fulfill({
    status: 201, json: { id: 'legacy', documents: 1, trash: 0, needs_review: false },
  }));
  await page.goto('/settings/');
  await expect(page.locator('#state')).toContainText('실행기 업데이트');
  await page.locator('#backup').click();
  await expect(page.locator('#report')).toContainText('누락 검사 결과 없음');
  await expect(page.locator('#report')).not.toContainText('백업 생성됨');
  await page.route('**/api/v1/backups', route => route.fulfill({
    status: 201, json: { id:'older', needs_review:false, review_counts:{} },
  }));
  await page.locator('#backup').click();
  await expect(page.locator('#report')).toContainText('정리 정보 포함 여부 확인 불가');
  await expect(page.locator('#report')).not.toContainText('백업 생성됨');
});

test('backup flags the same list images the reader requests and skips code examples', async ({ page, baseURL }) => {
  const ordered = randomUUID(), nested = randomUUID(), code = randomUUID();
  const image = (id: string) => '![sample](../jasbyte-images/' + id + '.png)';
  const body = [
    '10. sample', '', '    ' + image(ordered), '',
    '- one', '  - two', '', '    ' + image(nested), '',
    'Code example', '', '    ' + image(code),
  ].join('\n');
  const { csrf_token } = await (await page.request.get('/api/v1/session')).json();
  const response = await page.request.post('/api/v1/documents', {
    headers: { Origin: baseURL!, 'X-CSRF-Token': csrf_token }, data: { title: 'list', body },
  });
  expect(response.status()).toBe(201);
  const { id } = await response.json();
  const requested = new Set<string>();
  page.on('request', request => {
    const path = new URL(request.url()).pathname;
    if (path.startsWith('/api/v1/images/')) requested.add(path.split('/').at(-1)!);
  });
  await page.goto('/notes/view/?id=' + id);
  await expect(page.locator('.markdown code')).toHaveText(image(code));
  await expect(page.locator('.markdown')).toContainText('이미지를 열 수 없습니다');
  await expect.poll(() => [...requested].sort()).toEqual([ordered, nested].sort());

  await page.goto('/settings/');
  await page.locator('#backup').click();
  await expect(page.locator('#report')).toContainText('검토 필요');
  await expect(page.locator('#report')).toContainText('PNG 누락 2개');
  const state = page.locator('#state');
  for (const imageId of requested) await expect(state).toContainText(imageId + '.png');
  await expect(state).not.toContainText(code);
});
