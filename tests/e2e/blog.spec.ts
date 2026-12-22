import { test, expect, type Page } from '@playwright/test';

async function seed(page:Page, origin:string, name:string, body:string) {
  const {csrf_token} = await (await page.request.get('/api/v1/session')).json();
  const response = await page.request.post('/api/v1/documents', {
    headers:{Origin:origin,'X-CSRF-Token':csrf_token}, data:{title:name,body},
  });
  expect(response.status()).toBe(201);
  return response.json();
}

test('candidates produce one blank private draft and conflicting saves preserve both versions', async ({page,baseURL}) => {
  for (const title of ['풀링 구현','중복 구독 원인','검증 결과']) {
    const note = await seed(page,baseURL!,title,'선택 문단\n\n비공개 문장');
    await page.goto('/notes/view/?id=' + note.id);
    await page.getByRole('button',{name:'글감으로 표시'}).click();
    await expect(page.getByRole('button',{name:'글감 해제'})).toBeVisible();
  }
  await page.getByRole('link',{name:'블로그 작업실'}).click();
  for (const name of ['풀링 구현','중복 구독 원인','검증 결과']) await page.getByLabel(name).check();
  await page.route('**/api/v1/blog/drafts',async route=>{
    if (route.request().method() !== 'POST') return route.continue();
    await route.fetch();
    await route.abort();
  });
  await page.getByRole('button',{name:/원고 만들기/}).click();
  const body = page.locator('#body');
  await expect(body).toBeEditable();
  await expect(body).toHaveValue('');
  await page.locator('#sources summary').click();
  await expect(page.locator('#source-list option')).toHaveCount(3);
  const original = page.locator('#original');
  await expect(original).toHaveValue(/선택 문단/);
  await original.evaluate((a:HTMLTextAreaElement) => a.setSelectionRange(0,5));
  await page.locator('#insert').click();
  await expect(body).toHaveValue('선택 문단');
  const other = await page.context().newPage();
  await other.goto(page.url());
  await expect(other.locator('#body')).toBeEditable();
  await page.locator('#title').fill('공개용 초안');
  await page.locator('#save').click();
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  await other.locator('#body').fill('두 번째 입력');
  await other.locator('#save').click();
  await expect(other.locator('#draft-error')).toContainText('선택 문단');
  await expect(other.locator('#body')).toHaveValue('두 번째 입력');
  await other.getByText('내 입력 다시 적용').click();
  await other.locator('#save').click();
  await expect(other.locator('#save-state')).toHaveText('저장됨');
  await other.close();
  await page.goto('/blog/');
  await expect(page.locator('#drafts .note-link')).toHaveCount(1);
  await page.getByRole('button',{name:'글감 해제'}).first().click();
  await expect(page.locator('#candidates input')).toHaveCount(2);
  await page.locator('#drafts .note-link').click();
  await expect(body).toHaveValue('두 번째 입력');
  await expect(page.locator('#source-list option')).toHaveCount(3);
});
