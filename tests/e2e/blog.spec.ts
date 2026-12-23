import { readFile } from 'node:fs/promises';
import { test, expect, type Page } from '../fixture';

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
  const attempts:string[] = [];
  await page.route('**/api/v1/blog/drafts',async route=>{
    if (route.request().method() !== 'POST') return route.continue();
    attempts.push(route.request().postDataJSON().id);
    if (attempts.length > 1) return route.continue();
    await route.fetch();
    await route.abort();
  });
  await page.route('**/api/v1/blog/drafts/*',route=>route.abort(),{times:1});
  await page.getByRole('button',{name:/원고 만들기/}).click();
  await page.getByRole('button',{name:'다시 시도'}).click();
  const body = page.locator('#body');
  await expect(body).toBeEditable();
  expect(attempts).toEqual([attempts[0],attempts[0]]);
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
  await other.locator('#body').fill('두 번째 입력\n다음 문단');
  await other.locator('#save').click();
  await expect(other.locator('#draft-error')).toContainText('선택 문단');
  await expect(other.locator('#body')).toHaveValue('두 번째 입력\n다음 문단');
  await expect(other.locator('#draft-error pre').first()).toHaveText('두 번째 입력\n다음 문단');
  await other.getByText('내 입력 다시 적용').click();
  await other.locator('#save').click();
  await expect(other.locator('#save-state')).toHaveText('저장됨');
  await other.close();
  await page.goto('/blog/');
  await expect(page.locator('#drafts .note-link')).toHaveCount(1);
  await page.getByRole('button',{name:'글감 해제'}).first().click();
  await expect(page.locator('#candidates input')).toHaveCount(2);
  await page.locator('#drafts .note-link').click();
  await expect(body).toHaveValue('두 번째 입력\n다음 문단');
  await expect(page.locator('#source-list option')).toHaveCount(3);
});

async function openDraft(page:Page,origin:string, title:string, text:string) {
  const note = await seed(page,origin,title,text);
  const {csrf_token} = await (await page.request.get('/api/v1/session')).json();
  const headers = {Origin:origin,'X-CSRF-Token':csrf_token};
  const response = await page.request.post('/api/v1/blog/drafts',{
    headers, data:{id:crypto.randomUUID(),sources:[{id:note.id,revision:note.revision}]},
  });
  const draft = await response.json();
  await page.goto('/blog/edit/?id=' + draft.id);
  await expect(page.locator('#body')).toBeEditable();
  return {note,headers};
}

async function pasteImage(page:Page) {
  await page.locator('#body').evaluate(async node => {
    const canvas = document.createElement('canvas');
    canvas.width = 20;
    const blob = await new Promise<Blob>(resolve => canvas.toBlob(b => resolve(b!)));
    const clipboardData = new DataTransfer();
    clipboardData.items.add(new File([blob],'sample.png',{type:'image/png'}));
    node.dispatchEvent(new ClipboardEvent('paste',{clipboardData,bubbles:true,cancelable:true}));
  });
  await expect(page.locator('#body')).toHaveValue(/\.\.\/assets\//);
}

test('draft copies survive a failed image upload and edits keep the original source revision', async ({page,baseURL})=>{
  const {note,headers} = await openDraft(page,baseURL!,'출처 수정','문단 원본');
  const uploads:string[] = [];
  await page.route('**/blog/drafts/*/images/*',route=>{
    if (route.request().method() !== 'PUT') return route.continue();
    uploads.push(route.request().url());
    if (uploads.length === 1) return route.fulfill({status:503,json:{error:{code:'STORAGE_UNAVAILABLE'}}});
    return route.continue();
  });
  const body = page.locator('#body');
  await body.fill('예시');
  await body.selectText();
  await body.press('Control+b');
  await expect(body).toHaveValue('**예시**');
  await body.press('End');
  await pasteImage(page);
  const input = await body.inputValue();
  await expect(page.locator('#render img')).toHaveJSProperty('naturalWidth',20);
  await page.getByLabel('대체 텍스트').fill('예제 화면');
  await body.press('Control+s');
  await expect(page.locator('#save-state')).toHaveText('저장 실패');
  await expect(body).toHaveValue(input);
  await page.locator('#save').click();
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  expect(uploads).toEqual([uploads[0],uploads[0]]);
  const changed = await page.request.put('/api/v1/documents/'+note.id,{
    headers:{...headers,'If-Match':'"' + note.revision + '"'},
    data:{title:note.title,body:'새 문단',tags:[],status:'inbox',type:'knowledge',category:'Inbox',ai_policy:'local_only',related_ids:[]},
  });
  expect(changed.ok()).toBe(true);
  await page.reload();
  await expect(body).toHaveValue(input);
  await expect(page.locator('#render img')).toHaveJSProperty('naturalWidth',20);
  await expect(page.getByLabel('대체 텍스트')).toHaveValue('예제 화면');
  await page.locator('#sources summary').click();
  await expect(page.locator('#original')).toHaveValue('새 문단');
  await page.getByRole('button',{name:'출처 확인'}).click();
  await page.locator('#save').click();
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  await expect(body).toHaveValue(input);
  await expect(page.locator('#source-count')).not.toContainText('확인 필요');
});

test('review stays local, excludes blocked text and invalidates changed Velog content',async({page,baseURL})=>{
  const external:string[] = [];
  await page.route('**/*',route=>{
    if (new URL(route.request().url()).origin === baseURL) return route.continue();
    external.push('blocked');
    return route.abort();
  });
  const leaks:string[]=[];
  const marker='private-source-marker';
  page.on('console',msg=>{ if(msg.text().includes(marker)) leaks.push('console'); });
  const {note,headers}=await openDraft(page,baseURL!,'숨은 원본','원문 표식');
  const tree=await (await page.request.get('/api/v1/organization')).json();
  const folder=await (await page.request.post('/api/v1/organization/folders',{
    headers:{...headers,'If-Match':'"'+tree.revision+'"'},data:{name:marker,parent_id:null},
  })).json();
  const placed=await page.request.put('/api/v1/organization/documents/'+note.id+'/placement',{
    headers:{...headers,'If-Match':'"'+folder.revision+'"'},data:{document_revision:note.revision,folder_id:folder.id},
  });
  expect(placed.ok()).toBeTruthy();
  await page.reload();
  await expect(page.locator('#folders')).toContainText(marker);
  const save = async () => {
    await page.locator('#save').click();
    await expect(page.locator('#save-state')).toHaveText('저장됨');
  };
  const open = page.locator('#open-review');
  const review = page.locator('#review');
  const body = page.locator('#body');
  await page.locator('#title').fill('공개 제목');
  await body.fill('공개 본문');
  await save();
  await open.click();
  await expect(page.locator('#channel,#slug,#history-warning')).toHaveCount(0);
  await expect(review.locator('article')).toContainText('공개 본문');
  await expect(review).not.toContainText(marker);
  expect(leaks).toEqual([]);
  await expect(review.locator('.review-url')).toHaveCount(0);
  await page.locator('#edit-again').click();
  await body.fill('[비공개](#jasbyte-note-'+note.id+')');
  await save();
  await open.click();
  await expect(review).toContainText('본문 1행');
  await expect(review).not.toContainText(note.id);
  await expect(review.locator('article')).toHaveCount(0);
  await body.fill('차단표식\n<img src="https://example.invalid/bad">\n![x](https://example.invalid/x)');
  await save();
  await open.click();
  await expect(review).toContainText('본문 2행');
  await expect(review).not.toContainText('차단표식');
  await expect(review.locator('img,article')).toHaveCount(0);
  await body.fill('~~~cs\nint x = 1;\n~~~\n[예제](https://example.org/docs)');
  await save();
  await page.reload();
  await open.click();
  await expect(review.locator('article')).toBeVisible();
  await expect(review).toContainText('example.org');
  await expect(review.locator('a')).toHaveCount(0);
  await expect(review).not.toContainText('원문 표식');
  const finish = review.getByRole('button',{name:'검토 완료'});
  await expect(finish).toBeDisabled();
  await review.getByRole('checkbox').first().check();
  await page.locator('#title').fill('수정한 제목');
  await expect(review).toBeHidden();
  await save();
  await open.click();
  await expect(review.locator('article')).toBeVisible();
  await expect(review.getByRole('checkbox').first()).not.toBeChecked();
  await review.getByRole('checkbox').first().check();
  await review.getByRole('checkbox').last().check();
  await finish.click();
  await expect(review).toContainText('Velog 검토 완료 · 비공개');
  expect(external).toEqual([]);
});

test('a narrow editor keeps the selected source and reviews a standalone image copy offline',async({page,baseURL})=>{
  const external:string[] = [];
  await page.route('**/*',route=>{
    if (new URL(route.request().url()).origin === baseURL) return route.continue();
    external.push('blocked');
    return route.abort();
  });
  const {csrf_token} = await (await page.request.get('/api/v1/session')).json();
  const headers = {Origin:baseURL!,'X-CSRF-Token':csrf_token};
  const image = crypto.randomUUID();
  const pixel = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=';
  const stored = await page.request.put('/api/v1/images/'+image,{
    headers:{...headers,'Content-Type':'image/png'},data:Buffer.from(pixel,'base64'),
  });
  expect(stored.status()).toBe(204);
  const sources = [];
  for (const title of ['준비','결과 화면','회고']) {
    const {id,revision} = await seed(page,baseURL!,title,title==='결과 화면'
      ? '결과 요약\n\n비공개 표식\n![화면](../jasbyte-images/'+image+'.png)' : '원문 표식');
    sources.push({id,revision});
  }
  const id = crypto.randomUUID();
  const created = await page.request.post('/api/v1/blog/drafts',{headers,data:{id,sources}});
  expect(created.status()).toBe(201);
  await page.setViewportSize({width:390,height:844});
  await page.goto('/blog/edit/?id='+id);
  await page.locator('#title').fill('객체 재사용 결과');
  await page.locator('#sources summary').press('Enter');
  const list = page.locator('#source-list');
  await list.selectOption({index:1});
  const original = page.locator('#original');
  await expect(original).toHaveValue(/^결과 요약/);
  await original.evaluate((a:HTMLTextAreaElement)=>a.setSelectionRange(0,5));
  await page.locator('#insert').click();
  await page.getByRole('button',{name:'사본 넣기'}).click();
  const body = page.locator('#body');
  await expect(body).toHaveValue(/^결과 요약[\s\S]*\.\.\/assets\//);
  const written = await body.inputValue();
  expect(written).not.toContain(image);
  await page.getByLabel('대체 텍스트').fill('재사용 횟수');
  await page.locator('[data-mode=preview]').click();
  await expect(list).toHaveValue(sources[1].id);
  await expect(page.locator('#render img')).toHaveJSProperty('naturalWidth',1);
  await page.locator('[data-mode=write]').click();
  await expect(body).toHaveValue(written);
  await body.press('Control+s');
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  await page.route('**/api/v1/images/*',route=>route.abort());
  await page.reload();
  await expect(body).toHaveValue(written);
  await page.locator('#open-review').click();
  const review = page.locator('#review');
  await expect(review).toContainText('재사용 횟수');
  await expect(review).not.toContainText('표식');
  await expect(review.locator('a')).toHaveCount(0);
  await review.getByRole('button',{name:'이미지 확대'}).click();
  await expect(page.locator('#zoom img')).toHaveJSProperty('naturalWidth',1);
  await page.keyboard.press('Escape');
  await expect(page.locator('#zoom')).toBeHidden();
  await page.locator('#edit-again').press('Enter');
  await approveExport(page);
  await expect(page.getByLabel('내보낼 본문')).toHaveValue(/^결과 요약\s*\[이미지 01 삽입 — 재사용 횟수\]\s*$/);
  const download = page.waitForEvent('download');
  await page.getByRole('button',{name:'이미지 저장',exact:true}).press('Enter');
  const png = await download;
  expect(png.suggestedFilename()).toBe('image-01.png');
  const bytes = await readFile(await png.path());
  expect(bytes.subarray(1,4).toString()).toBe('PNG');
  expect(bytes.includes(Buffer.from('tEXt'))).toBe(false);
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
  expect(external).toEqual([]);
});

test('Velog export preserves each approved layout when a local image is reused',async({page,baseURL})=>{
  const external:string[] = [];
  await page.route('**/*',route=>{
    if (new URL(route.request().url()).origin === baseURL) return route.continue();
    external.push('blocked');
    return route.abort();
  });
  const {csrf_token} = await (await page.request.get('/api/v1/session')).json();
  const id = crypto.randomUUID();
  const pixel = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=';
  const stored = await page.request.put('/api/v1/images/'+id,{
    headers:{Origin:baseURL!,'X-CSRF-Token':csrf_token,'Content-Type':'image/png'},data:Buffer.from(pixel,'base64'),
  });
  expect(stored.status()).toBe(204);
  const source = '![비공개 설명](../jasbyte-images/'+id+'.png "jasbyte-image-v1 ';
  await openDraft(page,baseURL!,'출처',source+'center 500px")\n\n'+source+'default 60%")');
  await page.locator('#title').fill('렌더링 결과');
  await page.locator('#sources summary').click();
  const copies = page.getByRole('button',{name:'사본 넣기'});
  await expect(copies).toHaveCount(2);
  const body = page.locator('#body');
  await copies.first().click();
  await expect(body).toHaveValue(/center 500px/);
  await body.press('Enter');
  await body.press('Enter');
  await copies.last().click();
  await expect(body).toHaveValue(/default 60%/);
  await page.getByLabel('대체 텍스트').fill('비교 "A" & B');
  await body.press('Enter');
  await body.press('Enter');
  await pasteImage(page);
  await page.getByLabel('대체 텍스트').nth(1).fill('두 번째');
  const written = await body.inputValue();
  await page.locator('#save').click();
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  await page.reload();
  await expect(body).toHaveValue(written);
  await page.locator('#open-review').click();
  const reviewed = page.locator('#review article img');
  await expect(reviewed).toHaveCount(3);
  await expect(reviewed.first()).toHaveClass(/note-centered/);
  await expect(reviewed.first()).toHaveAttribute('style',/500px/);
  await expect(reviewed.nth(1)).toHaveAttribute('style',/60%/);
  await approveExport(page);
  await expect(page.getByRole('button',{name:'이미지 저장',exact:true})).toHaveCount(2);
  await expect(page.getByLabel('내보낼 본문')).toHaveValue(/01 삽입 · 가운데 · 500px/);
  await page.setViewportSize({width:390,height:840});
  const input = page.getByLabel('Velog 이미지 주소 목록');
  const output = page.getByLabel('내보낼 본문');
  const original = await output.inputValue();
  const link = await page.getByRole('link',{name:'게시 결과 기록',exact:true}).getAttribute('href');
  const history = '/api/v1/blog/publications/'+new URL(link!,baseURL).searchParams.get('publication');
  const prepared = await (await page.request.get(history)).json();
  expect(prepared.exports[0].post.body).toBe(original);
  expect(prepared.status).toBe('unpublished');
  const first = 'https://velog.velcdn.com/images/test/post/a/image.png';
  const second = 'https://velog.velcdn.com/images/test/post/b/image.png';
  const apply = page.getByRole('button',{name:'확인한 주소와 배치 적용'});
  const copy = page.getByRole('button',{name:'본문 복사'});
  const save = page.getByRole('button',{name:'Markdown 저장'});
  await input.fill('<img src="https://example.test/ignore" onerror="alert(1)">');
  await expect(page.locator('.velog-mapping')).toContainText('HTML');
  await expect(page.locator('.velog-mapping [onerror]')).toHaveCount(0);
  await input.fill(first+'\n'+first);
  await expect(input).toHaveValue(first+'\n'+first);
  await expect(page.locator('.velog-mapping')).toContainText('중복');
  await expect(apply).toBeHidden();
  await expect(copy).toBeDisabled();
  await input.fill('![외부 설명]('+second+')\n![]('+first+')');
  await page.getByRole('button',{name:'이미지 1 주소 아래로'}).press('Enter');
  await expect(output).toHaveValue(original);
  await expect(page.locator('.mapping-info code').first()).toHaveText(first);
  await apply.click();
  const alt = ' alt="비교 &quot;A&quot; &amp; B">';
  const final = '<p align="center"><img src="'+first+'" width="500"'+alt+'</p>\n\n'+
    '<img src="'+first+'" width="60%"'+alt+'\n\n![두 번째]('+second+')';
  await expect(output).toHaveValue(final);
  await page.context().grantPermissions(['clipboard-read','clipboard-write']);
  await copy.click();
  await expect(page.locator('#review')).toContainText('본문 복사 완료');
  expect((await page.evaluate(()=>navigator.clipboard.readText())).replaceAll('\r\n','\n')).toBe(final);
  const file = page.waitForEvent('download');
  await save.click();
  expect((await readFile(await (await file).path(),'utf8')).replaceAll('\r\n','\n')).toBe(final);
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
  const width = page.getByLabel(/이미지 2 .* 너비/);
  await width.fill('101%');
  await expect(save).toBeDisabled();
  await apply.click();
  await expect(page.locator('.velog-mapping')).toContainText('1~100%');
  await width.fill('320');
  await page.getByLabel(/이미지 2 .* 가운데 정렬/).check();
  await apply.click();
  await expect(output).toHaveValue(/<p align="center"><img [^>]*width="320"/);
  await input.fill(first);
  await expect(output).toHaveValue(original);
  await expect(copy).toBeDisabled();
  await page.getByRole('button',{name:'표식 본문으로 되돌리기'}).click();
  await expect(copy).toBeEnabled();
  await expect(input).toHaveValue('');
  await expect(body).toHaveValue(written);
  await input.fill(first+'\n'+second);
  await page.locator('#edit-again').click();
  await expect(input).toHaveCount(0);
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  expect(await (await page.request.get(history)).json()).toEqual(prepared);
  expect(external).toEqual([]);
});

async function approveExport(page:Page) {
  await page.locator('#open-export').click();
  const checks = page.locator('#review input');
  await expect(checks).toHaveCount(2);
  for (const box of await checks.all()) await box.check();
  await page.getByRole('button',{name:'사본 만들기'}).click();
  await expect(page.locator('#review')).toContainText('내보내기 준비됨');
}

test('export cancellation, clipboard fallback and Markdown use the same saved text',async ({page,baseURL})=>{
  await openDraft(page,baseURL!,'작성 전','private-source-marker');
  const text = '## 공개 본문\n\n한글 테스트';
  await page.locator('#title').fill('전달할 제목');
  await page.locator('#body').fill(text);
  await page.locator('#body').press('Control+s');
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  await page.locator('#open-export').click();
  await expect(page.getByRole('button',{name:'사본 만들기'})).toBeDisabled();
  await page.locator('#edit-again').click();
  await expect(page.locator('#review')).toBeHidden();
  await approveExport(page);
  await page.context().grantPermissions(['clipboard-read','clipboard-write']);
  await page.getByRole('button',{name:'본문 복사'}).click();
  await expect(page.locator('#review')).toContainText('본문 복사 완료');
  const clipboard = await page.evaluate(()=>navigator.clipboard.readText());
  expect(clipboard.replaceAll('\r\n','\n')).toBe(text);
  await page.evaluate(()=>Object.defineProperty(navigator,'clipboard',{value:undefined}));
  await page.getByRole('button',{name:'본문 복사'}).click();
  await expect(page.locator('#review')).toContainText('Ctrl+C');
  expect(await page.getByLabel('내보낼 본문').evaluate((node:HTMLTextAreaElement)=>
    node.value.slice(node.selectionStart,node.selectionEnd))).toBe(text);
  const saving = page.waitForEvent('download');
  await page.getByRole('button',{name:'Markdown 저장'}).click();
  const file = await saving;
  expect(file.suggestedFilename()).toBe('post.md');
  expect(await readFile(await file.path(),'utf8')).toBe(clipboard);
});

test('record a changed published version then withdraw without changing the saved draft',async ({page,baseURL})=>{
  await page.setViewportSize({width:1366,height:900});
  const external:string[] = [];
  await page.route('**/*',route=>{
    if (new URL(route.request().url()).origin === baseURL) return route.continue();
    external.push('blocked');
    return route.abort();
  });
  await openDraft(page,baseURL!,'기록 전','연결 원본');
  await page.locator('#title').fill('비교할 글');
  await page.locator('#body').fill('저장된 원고');
  await page.locator('#body').press('Control+s');
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  const editor = page.url();
  await approveExport(page);
  await page.getByRole('link',{name:'게시 결과 기록'}).click();
  const panel = page.locator('#publication');
  const second = await page.context().newPage();
  await second.goto(page.url());
  const stale = second.locator('#publication');
  await stale.getByLabel('실제 글 URL').fill('https://velog.io/@sample/unsaved');
  await stale.getByLabel(/직접 처리/).check();
  await page.bringToFront();
  await panel.getByLabel('실제 글 URL').fill('https://velog.io/@sample/article');
  await panel.getByLabel(/Velog에서 수정/).check();
  await panel.getByLabel('게시한 제목').fill('최종 결과');
  await panel.getByLabel('게시한 본문').fill('수정한 본문');
  await expect(panel.locator('mark').last()).toHaveText('수정한 본문');
  await panel.getByLabel(/직접 처리/).check();
  await panel.getByRole('button',{name:'결과 기록'}).click();
  await expect(panel.locator('summary')).toContainText('게시 확인');
  await stale.getByRole('button',{name:'결과 기록'}).click();
  await expect(stale.getByRole('link',{name:'새 창에서 최신 이력 확인'})).toBeVisible();
  await expect(stale.getByLabel('실제 글 URL')).toHaveValue('https://velog.io/@sample/unsaved');
  await second.close();
  await panel.getByLabel('기록할 작업').selectOption('withdraw');
  await panel.getByLabel(/직접 처리/).check();
  await panel.getByRole('button',{name:'결과 기록'}).click();
  await expect(panel.locator('summary').first()).toContainText('내림 확인');
  await page.goto(editor);
  await expect(page.locator('#body')).toHaveValue('저장된 원고');
  expect(external).toEqual([]);
});

test('manual import stays offline, supports cancellation and preserves the selected note',async ({page,baseURL})=>{
  const external:string[] = [];
  await page.route('**/*',route=>{
    if (new URL(route.request().url()).origin === baseURL) return route.continue();
    external.push('blocked');
    return route.abort();
  });
  const note = await seed(page,baseURL!,'과거글원본검사','수정 금지');
  await page.setViewportSize({width:390,height:844});
  await page.goto('/blog/');
  const form = page.locator('#velog-import');
  async function fill() {
    await form.locator('summary').press('Enter');
    await form.getByLabel('기존 글 URL').fill('https://velog.io/@user/imported');
    await form.getByLabel('기존 글 제목').fill('가져올 글');
    await form.getByLabel('기존 글 본문').fill('![설명](https://example.org/demo.png)');
    await form.getByLabel('제가 작성한 글입니다.').check();
    await form.getByRole('button',{name:'연결 미리보기'}).click();
    await expect(form.getByText('입력한 글',{exact:true})).toBeVisible();
  }
  await fill();
  await form.getByRole('button',{name:'입력 취소'}).click();
  await fill();
  await form.getByLabel('연결할 기록 · 최근 수정순').selectOption(note.id);
  await form.getByRole('button',{name:'선택한 기록에 연결'}).click();
  await expect(form).toContainText('연결 완료');
  await form.getByRole('link',{name:'게시 이력 보기'}).click();
  await expect(page.locator('#publication')).toContainText('과거글원본검사');
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
  const original = await (await page.request.get('/api/v1/documents/'+note.id)).json();
  expect(original.revision).toBe(note.revision);
  expect(external).toEqual([]);
});

test('Velog refresh keeps tags by default and discards an outdated preview', async ({page})=>{
  let remote = 0;
  await page.route('https://example.org/**',route=>{ remote++; return route.abort(); });
  await page.goto('/blog/');
  const form = page.locator('#velog-import');
  await form.locator('summary').click();
  const mode = form.getByLabel('게시 태그 처리');
  const preview = form.getByRole('button',{name:'연결 미리보기'});
  for (const first of [true,false]) {
    await form.getByLabel('기존 글 URL').fill('https://velog.io/@test/tags');
    await form.getByLabel('기존 글 제목').fill('재입력');
    await form.getByLabel('기존 글 본문').fill('![이미지](https://example.org/assets/test.png)');
    if (first) {
      await mode.selectOption('replace');
      await form.getByLabel('새 게시 태그').fill('태그1, 태그2');
    } else await expect(mode).toHaveValue('keep');
    await form.getByLabel('제가 작성한 글입니다.').check();
    await preview.click();
    await expect(form).toContainText('반영할 게시 태그 · 태그1, 태그2');
    if (first) {
      await form.getByRole('button',{name:'새 비공개 기록으로 저장'}).click();
      await expect(form).toContainText('연결 완료');
    }
  }
  const refresh = form.getByRole('button',{name:'게시본만 갱신'});
  await mode.selectOption('clear');
  await expect(refresh).toHaveCount(0);
  await preview.click();
  await expect(form).toContainText('반영할 게시 태그 · 없음');
  await refresh.click();
  await expect(form).toContainText('연결 완료');
  expect(remote).toBe(0);
});

test('connection check is separate from validation and never resends a save',async ({page})=>{
  await page.goto('/notes/edit/?mode=quick');
  const health = page.locator('#health');
  await expect(health).toHaveText('연결됨');
  let calls = 0, probes = 0;
  await page.route('**/api/v1/health',route=>++probes === 1 ? route.abort() : route.continue());
  await page.route('**/api/v1/documents',route=>{
    calls++;
    if (calls <= 2) return route.fulfill({status:calls===1 ? 422 : 409,json:{error:{code:'INVALID',message:'입력 확인'}}});
    if (calls === 3) return route.abort();
    return route.continue();
  });
  const body = page.locator('#body'), save = page.locator('#save');
  await body.fill('연결 테스트');
  for (let i=0;i<2;i++) {
    await save.click();
    await expect(page.locator('#message')).toContainText('입력 확인');
    await expect(health).toHaveText('연결됨');
  }
  expect(probes).toBe(0);
  await save.click();
  await expect(health).toHaveText('연결 실패');
  await page.locator('#retry').click();
  await expect(health).toHaveText('연결됨');
  await expect(body).toHaveValue('연결 테스트');
  expect(calls).toBe(3);
  await save.click();
  await expect(page).toHaveURL(/notes\/view/);
});

test('only unused new draft copies can be excluded before upload',async ({page,baseURL})=>{
  await openDraft(page,baseURL!,'이미지 보관','본문');
  const body = page.locator('#body'), row = page.locator('.asset-row');
  const exclude = page.getByRole('button',{name:'저장에서 제외'});
  let uploads = 0;
  await page.route('**/blog/drafts/*/images/*',route=>{
    if (route.request().method()==='PUT') uploads++;
    return route.continue();
  });
  await pasteImage(page);
  await expect(exclude).toHaveCount(0);
  await body.fill('본문만');
  await expect(row).toContainText('본문 미사용 · 저장 예정');
  await exclude.click();
  await expect(row).toHaveCount(0);
  await page.locator('#save').click();
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  expect(uploads).toBe(0);
  await pasteImage(page);
  await body.fill('보관할 그림');
  await page.locator('#save').click();
  await expect(row).toContainText('본문 미사용 · 보관됨');
  expect(uploads).toBe(1);
  await page.reload();
  await expect(row).toContainText('본문 미사용 · 보관됨');
  await expect(exclude).toHaveCount(0);
  await row.getByText('본문에 넣기').click();
  await expect(row).toContainText('본문에 경로 있음');
});

test('home deduplicates recent notes and retains a link to all inbox items',async ({page,baseURL})=>{
  for (let i=0;i<3;i++) await seed(page,baseURL!,'미정리 점검 '+i,'본문');
  await page.goto('/');
  const recent = page.locator('#recent .note-link');
  await expect(recent.first()).toBeVisible();
  await expect(page.locator('#organize')).toHaveText(/[0-9,]+개 정리하기/);
  const hrefs = await recent.evaluateAll(links=>links.map(link=>link.getAttribute('href')));
  for (const href of hrefs) await expect(page.locator('#inbox a[href="'+href+'"]')).toHaveCount(0);
  await expect(page.getByRole('link',{name:/빠른 기록/})).toHaveCount(1);
  await page.setViewportSize({width:320,height:720});
  await expect(page.getByRole('link',{name:/빠른 기록/})).toBeVisible();
  await page.locator('#organize').click();
  await expect(page).toHaveURL(/status=inbox/);
});

test('small screens keep draft actions visible and publication confirmations aligned',async ({page,baseURL})=>{
  await page.setViewportSize({width:320,height:720});
  await openDraft(page,baseURL!,'좁은 화면','원문');
  for (const width of [320,390]) {
    await page.setViewportSize({width,height:844});
    await page.evaluate(()=>window.scrollTo(0,0));
    expect((await page.locator('#body').boundingBox())!.y).toBeLessThan(640);
    expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
    await page.locator('#tags').scrollIntoViewIfNeeded();
    await expect(page.locator('#save')).toBeInViewport();
  }
  await page.locator('#title').fill('작업 구분 예시');
  await page.locator('#body').fill('게시 문장');
  await page.locator('#save').click();
  await expect(page.locator('#save-state')).toHaveText('저장됨');
  await approveExport(page);
  await page.getByRole('link',{name:'게시 결과 기록'}).click();
  await expect(page.getByRole('link',{name:'원고 편집 · 작업 구분 예시'})).toBeVisible();
  await expect(page.locator('#history').getByRole('link',{name:'게시 결과 기록 · 작업 구분 예시'})).toBeVisible();
  const check = page.getByLabel(/직접 처리/);
  await expect(check).toBeVisible();
  for (const width of [320,390]) {
    await page.setViewportSize({width,height:844});
    expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
    expect(await check.evaluate(input=>Math.abs(input.getBoundingClientRect().y -
      input.nextElementSibling!.getBoundingClientRect().y))).toBeLessThan(8);
  }
});
