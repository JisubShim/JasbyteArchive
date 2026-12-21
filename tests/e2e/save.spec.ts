import { test, expect } from '@playwright/test';

test('quick capture retains input on failure and never replays an uncertain or dirty save', async ({ page }) => {
  let calls = 0;
  await page.route('**/api/v1/documents', async route => {
    calls++;
    expect(route.request().postDataJSON()).toEqual({ body:'한 줄' });
    if (calls === 1) return route.fulfill({ status:403, json:{error:{code:'FORBIDDEN', message:'세션'}} });
    if (calls === 2) return route.abort();
    await route.fulfill({ status:201, json:{id:'saved', index_state:'dirty'} });
  });
  await page.goto('/notes/edit/?mode=quick');
  const body = page.getByLabel('본문', {exact:true});
  const save = page.getByRole('button',{name:'저장',exact:true});
  await expect(body).toBeFocused();
  await body.fill('   ');
  await save.click();
  await expect(page.locator('#message')).toContainText('본문을 입력');
  await body.fill('한 줄');
  await save.click();
  await expect(page.locator('#message')).toContainText('세션');
  await save.click();
  await expect(page.locator('#message')).toContainText('저장 여부');
  await expect(body).toHaveValue('한 줄');
  await save.click();
  await expect(page.locator('#message')).toContainText('재색인');
  await expect(save).toBeDisabled();
  expect(calls).toBe(3);
});

test('editing a category preserves source line endings, title and tag boundaries', async ({page}) => {
  const original = { id:'test', title:'첫 줄\n두 번째', body:'첫 줄\r\n끝', tags:['태그\n하나'],
    type:'knowledge', category:'Inbox', status:'inbox', ai_policy:'local_only',
    related_ids:[], related_documents:[] };
  await page.route('**/api/v1/documents/test', route => {
    if (route.request().method() === 'PUT') return route.fulfill({
      status:409, json:{error:{code:'REVISION_CONFLICT',message:'원본 변경'}},
    });
    return route.fulfill({ headers:{ETag:'"first"'}, json:original });
  });
  await page.goto('/notes/edit/?id=test');
  await page.locator('#category').selectOption('Ideas');
  const sent = page.waitForRequest(req => req.method() === 'PUT');
  await page.locator('#save').click();
  const update = await sent;
  expect(update.headers()['if-match']).toBe('"first"');
  expect(update.postDataJSON()).toMatchObject({
    category:'Ideas', title:original.title, body:original.body, tags:original.tags,
  });
  await expect(page.locator('.comparison pre')).toHaveCount(2);
  await expect(page.locator('#category')).toHaveValue('Ideas');
});
