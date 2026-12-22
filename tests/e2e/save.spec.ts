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
  await expect(page.locator('#save-state')).toHaveText('저장 확인 필요');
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
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  const title = page.locator('#title');
  await title.fill('  ' + await title.inputValue() + '  ');
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  await page.locator('#category').selectOption('Ideas');
  const sent = page.waitForRequest(req => req.method() === 'PUT');
  await page.locator('#save').click();
  const update = await sent;
  expect(update.headers()['if-match']).toBe('"first"');
  expect(update.postDataJSON()).toMatchObject({
    category:'Ideas', title:original.title, body:original.body, tags:original.tags,
  });
  await expect(page.locator('.comparison pre')).toHaveCount(2);
  await expect(page.locator('#save-state')).toHaveText('원본 확인 필요');
  await expect(page.locator('#category')).toHaveValue('Ideas');
});

test('closing properties keeps tags, policy and links including the last unconfirmed tag', async ({page,baseURL}) => {
  const {csrf_token} = await (await page.request.get('/api/v1/session')).json();
  const response = await page.request.post('/api/v1/documents', {
    headers:{Origin:baseURL!, 'X-CSRF-Token':csrf_token}, data:{title:'속성 검증용 연결 대상',body:'연결 대상'},
  });
  const related = await response.json();
  const writes: string[] = [];
  const external: string[] = [];
  await page.route('**/*', route => {
    const req = route.request();
    if (new URL(req.url()).origin !== baseURL) {
      external.push(req.url());
      return route.abort();
    }
    if (req.method() === 'POST' && req.url().endsWith('/documents')) writes.push(req.url());
    return route.continue();
  });
  await page.goto('/notes/edit/?mode=quick');
  await page.locator('#body').fill('태그와 속성 보존');
  const expand = page.locator('#expand');
  await expand.click();
  await page.locator('#category').selectOption('Projects');
  await page.locator('#type').selectOption('devlog');
  await page.locator('#status').selectOption('reviewed');
  await page.locator('summary').click();
  await page.locator('#ai').selectOption('allow_external');
  await page.getByLabel('관련 문서 제목').fill('속성 검증용 연결 대상');
  await page.getByRole('button',{name:'문서 찾기'}).click();
  const target = page.locator('#related .entry').filter({
    has:page.getByText('속성 검증용 연결 대상',{exact:true}),
  });
  await target.getByRole('button',{name:'연결',exact:true}).click();
  const tags = page.locator('#tags');
  await tags.fill('한글');
  await tags.dispatchEvent('keydown',{key:'Enter',isComposing:true});
  await expect(tags).toHaveValue('한글');
  await tags.press('Enter');
  await tags.fill(' 한글 \nC++\nC#\n삭제\n두 단어, 하나');
  await tags.press('Enter');
  await expect(page.locator('#tag-list button')).toHaveCount(5);
  await page.getByRole('button',{name:'삭제 태그 삭제'}).click();
  await tags.fill(' 마지막 ');
  await expand.click();
  await expect(page.locator('#ai-summary')).toHaveText('외부 전송 허용');
  await page.keyboard.press('Control+s');
  await expect(page).toHaveURL(/\/notes\/view\//);
  const id = new URL(page.url()).searchParams.get('id');
  const saved = await (await page.request.get('/api/v1/documents/' + id)).json();
  expect(saved).toMatchObject({
    title:'태그와 속성 보존', category:'Projects', type:'devlog', status:'reviewed',
    tags:['한글','C++','C#','두 단어, 하나','마지막'], ai_policy:'allow_external', related_ids:[related.id],
  });
  expect(writes).toHaveLength(1);
  expect(external).toEqual([]);
});

test('tag limits reveal pending text and prevent writes until corrected', async ({page}) => {
  let writes = 0;
  await page.route('**/api/v1/documents', route => {
    writes++;
    return route.fulfill({status:201,json:{id:'saved',index_state:'dirty'}});
  });
  await page.goto('/notes/edit/?mode=quick');
  await page.locator('#body').fill('한도 확인');
  const toggle = page.locator('#expand');
  await toggle.click();
  const tags = page.locator('#tags');
  await tags.fill('🌲'.repeat(41));
  await toggle.click();
  await page.locator('#save').click();
  await expect(tags).toBeFocused();
  await expect(tags).toHaveValue('🌲'.repeat(41));
  await expect(page.locator('#tag-error')).toContainText('40자');
  await tags.fill(['🌲'.repeat(40), ...Array.from({length:19}, (_,i) => String(i))].join('\n'));
  await tags.press('Enter');
  await expect(page.locator('#tag-list button')).toHaveCount(20);
  await tags.fill('초과');
  await tags.press('Control+s');
  await expect(page.locator('#tag-error')).toContainText('20개');
  await expect(tags).toHaveValue('초과');
  expect(writes).toBe(0);
  await page.getByRole('button',{name:'18 태그 삭제',exact:true}).click();
  await tags.press('Control+s');
  await expect(page.locator('#message')).toContainText('재색인');
  expect(writes).toBe(1);
});

test('only document edits trigger the unsaved warning and cancellation preserves input', async ({page}) => {
  await page.route('**/api/v1/search?*', route => route.fulfill({json:{
    page:1, total:1, limit:5, items:[{id:'note', title:'관련 글', category:'Ideas', excerpt:'예시'}],
  }}));
  await page.goto('/notes/edit/?mode=quick');
  const state = page.locator('#save-state');
  const body = page.locator('#body');
  const cancel = page.locator('#cancel');
  await expect(body).toBeFocused();
  await page.getByRole('button',{name:'미리보기',exact:true}).click();
  await page.locator('#expand').click();
  const search = page.getByLabel('관련 문서 제목');
  await search.fill('관련');
  await search.press('Enter');
  await expect(page.getByText('관련 글')).toBeVisible();
  await expect(state).toHaveText('작성 중');
  const target = page.locator('#related .entry').filter({
    has:page.getByText('관련 글',{exact:true}),
  });
  await target.getByRole('button',{name:'연결',exact:true}).click();
  await expect(state).toHaveText('미저장');
  await page.getByRole('button',{name:'해제',exact:true}).click();
  await expect(state).toHaveText('작성 중');
  await page.locator('#category').selectOption('Ideas');
  await expect(state).toHaveText('미저장');
  await page.locator('#category').selectOption('Inbox');
  await page.locator('#tags').fill('입력 중');
  await expect(state).toHaveText('미저장');
  await page.locator('#tags').fill('');
  await page.getByRole('button',{name:'작성',exact:true}).click();
  await body.press('a');
  await expect(state).toHaveText('미저장');
  await body.press('Control+z');
  await expect(state).toHaveText('작성 중');
  const dialogs:string[] = [];
  page.on('dialog', dialog => {
    dialogs.push(dialog.type());
    return dialog.dismiss();
  });
  await body.fill('작성 중인 내용');
  await cancel.click();
  await expect.poll(() => dialogs).toEqual(['beforeunload']);
  await expect(body).toHaveValue('작성 중인 내용');
  await body.fill('');
  await search.fill('검색만 할 때');
  await cancel.click();
  await expect(page).toHaveURL(/\/$/);
  expect(dialogs).toEqual(['beforeunload']);
});

test('one request stays locked while saving and a failed save can be retried', async ({page}) => {
  let release!: () => void;
  const pending = new Promise<void>(resolve => { release = resolve; });
  const writes:string[] = [];
  await page.route('**/api/v1/documents', async route => {
    writes.push(route.request().postDataJSON().body);
    if (writes.length === 1) {
      await pending;
      return route.fulfill({status:503,json:{error:{code:'SAVE_FAILED',message:'저장할 수 없습니다.'}}});
    }
    return route.fulfill({status:201,json:{id:'done',index_state:'dirty'}});
  });
  await page.goto('/notes/edit/?mode=quick');
  const save = page.locator('#save');
  const body = page.locator('#body');
  const state = page.locator('#save-state');
  await body.fill('저장할 내용');
  await save.click();
  try {
    await expect(state).toHaveText('저장 중…');
    await expect(page.locator('#cancel')).toHaveJSProperty('inert',true);
    await expect(body).toBeDisabled();
    await expect(save).toBeDisabled();
    await page.keyboard.press('Control+s');
    await page.locator('#editor').evaluate((form:HTMLFormElement) => form.requestSubmit());
  } finally {
    release();
  }
  await expect(state).toHaveText('저장 실패');
  await expect(body).toHaveValue('저장할 내용');
  await expect(page.locator('#cancel')).toHaveJSProperty('inert',false);
  expect(writes).toEqual(['저장할 내용']);
  await page.keyboard.press('Control+s');
  await expect(state).toHaveText('저장됨');
  await expect(page.locator('#message')).toContainText('재색인');
  await expect(save).toBeDisabled();
  expect(writes).toEqual(['저장할 내용','저장할 내용']);
});

for (const changed of [false, true]) {
  test('lost creation response retains one original, edited retry = ' + changed, async ({ page }) => {
    const first = '응답 유실 ' + crypto.randomUUID();
    const ids: string[] = [];
    await page.route('**/api/v1/documents', async route => {
      const id = route.request().headers()['idempotency-key'];
      expect(id).toBeTruthy();
      ids.push(id);
      const response = await route.fetch();
      if (ids.length === 1) {
        expect(response.status()).toBe(201);
        expect((await response.json()).id).toBe(id);
        return route.abort();
      }
      expect(response.status()).toBe(ids.length === 3 ? 201 : changed ? 409 : 200);
      await route.fulfill({ response });
    });
    await page.goto('/notes/edit/?mode=quick');
    await page.locator('#body').fill(first);
    await page.locator('#save').click();
    await expect(page.locator('#save-state')).toHaveText('저장 확인 필요');
    if (changed) await page.locator('#body').fill(first + ' 수정');
    await page.locator('#save').click();
    if (changed) {
      await expect(page.locator('#message')).toContainText('이전 저장본 열기');
      await expect(page.locator('#body')).toHaveValue(first + ' 수정');
      page.once('dialog', dialog => dialog.accept());
      await page.getByRole('button', { name:'별도 기록으로 저장' }).click();
    }
    await expect(page).toHaveURL(/notes\/view\/\?id=/);
    expect(ids[0]).toBe(ids[1]);
    if (changed) expect(ids[2]).not.toBe(ids[0]);
    const note = await page.request.get('/api/v1/documents/' + ids[0]);
    expect((await note.json()).body).toBe(first);
  });
}
