import {test,expect} from '../fixture';

test('recent keeps ten explicit visits, reads current summaries and isolates server changes',async({page,baseURL})=>{
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
  const ids:string[]=[];
  for(let i=0;i<11;i++) {
    const created=await page.request.post('/api/v1/documents',{headers,data:{title:'합성 '+i,body:'본문'}});
    ids.push((await created.json()).id);
    await page.goto('/notes/view/?id='+ids[i]);
    await expect(page.locator('#document h1')).toHaveText('합성 '+i);
  }
  await page.goto('/notes/view/?id='+ids[2]);
  await expect(page.locator('#document h1')).toHaveText('합성 2');
  await page.goto('/notes/?recent=true');
  const rows=page.locator('#results .note-link');
  await expect(rows).toHaveCount(10);
  await expect(rows.first()).toHaveText('합성 2');
  await expect(rows.nth(1)).toHaveText('합성 10');
  await page.evaluate(()=> {
    const stored=JSON.parse(sessionStorage.getItem('archive.recent')!);
    stored.items[0].viewedAt-=1800001;
    sessionStorage.setItem('archive.recent',JSON.stringify(stored));
  });
  await page.reload();
  await expect(rows).toHaveCount(9);
  await expect(rows.first()).toHaveText('합성 10');
  let queries=0;
  await page.route('**/navigation/recent',async route=>{queries++;await route.abort();});
  const changed=crypto.randomUUID();
  await page.route('**/api/v1/session',async route=>{
    const response=await route.fetch();
    await route.fulfill({response,json:{...await response.json(),instance_id:changed}});
  });
  await page.reload();
  await expect(page.locator('#results')).toContainText('최근 열람한 기록이 없어요.');
  expect(queries).toBe(0);
  expect(await page.evaluate(()=>sessionStorage.getItem('archive.recent'))).toBeNull();
});

test('recent tolerates damaged or blocked storage and can be cleared independently',async({page,baseURL})=>{
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const created=await page.request.post('/api/v1/documents',{headers:{Origin:baseURL!,'X-CSRF-Token':csrf_token},
    data:{title:'열람 테스트',body:'본문'}});
  const {id}=await created.json();
  await page.goto('/notes/view/?id='+id);
  await expect(page.locator('#document h1')).toHaveText('열람 테스트');
  await page.goto('/notes/?recent=true');
  await page.getByRole('button',{name:'최근 열람 비우기'}).click();
  await expect(page.locator('#results')).toContainText('최근 열람한 기록이 없어요.');
  await page.evaluate(()=>sessionStorage.setItem('archive.recent','{'));
  await page.reload();
  await expect(page.locator('#results')).toContainText('최근 열람한 기록이 없어요.');
  await page.addInitScript(()=>Object.defineProperty(window,'sessionStorage',{get(){throw new Error('blocked');}}));
  await page.reload();
  await expect(page.locator('#results')).toContainText('최근 열람한 기록이 없어요.');
  await page.locator('#results a').click();
  await expect(page.locator('#results .note-link')).toHaveText('열람 테스트');
});

test('an older title response cannot replace a new selection or reopen a closed picker',async({page,baseURL})=>{
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
  for (const title of ['old','current']) await page.request.post('/api/v1/documents',{headers,data:{title,body:'text'}});
  let release!:()=>void;
  const pending=new Promise<void>(resolve=>{release=resolve;});
  let started!:()=>void;
  const seen=new Promise<void>(resolve=>{started=resolve;});
  await page.route('**/navigation/titles',async route=>{
    if(route.request().postDataJSON().q!=='old') return route.continue();
    const response=await route.fetch();
    started();
    await pending;
    await route.fulfill({response});
  });
  await page.goto('/');
  await page.getByRole('button',{name:'빠른 열기',exact:true}).click();
  const input=page.getByLabel('기록 제목 검색');
  await input.fill('old');
  await seen;
  await input.fill('current');
  await expect(page.locator('.match strong')).toHaveText('current');
  release();
  await input.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await expect(page).toHaveURL(new URL('/',baseURL!).href);
});

for(const url of ['/', '/notes/edit/?mode=quick']) {
  test('reading a candidate leaves the unsaved selection and clipboard intact on '+url,async({page,baseURL})=>{
    const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
    const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
    await page.request.post('/api/v1/documents',{headers,data:{title:'풀링',body:'실험 [예시](https://example.org)'}});
    await page.request.post('/api/v1/documents',{headers,data:{title:'제외',body:'풀링'}});
    let writes=0;
    page.on('request',r=>{if (r.method()!=='GET' && !r.url().includes('/navigation/')) writes++;});
    await page.goto(url);
    const body=page.locator('#body');
    await body.fill('임시 입력');
    await body.evaluate(async node=>{
      const canvas=document.createElement('canvas');
      const data=new DataTransfer();
      const blob=await new Promise<Blob>(resolve=>canvas.toBlob(value=>resolve(value!)));
      data.items.add(new File([blob],'sample.png',{type:'image/png'}));
      node.dispatchEvent(new ClipboardEvent('paste',{clipboardData:data,bubbles:true,cancelable:true}));
    });
    await expect(body).toHaveValue(/이미지/);
    const original=await body.inputValue();
    await body.focus();
    await body.evaluate((field:HTMLTextAreaElement)=>field.setSelectionRange(1,4,'backward'));
    await page.getByRole('button',{name:'빠른 열기',exact:true}).click();
    const input=page.getByLabel('기록 제목 검색');
    await input.dispatchEvent('compositionstart');
    await input.fill('풀');
    await input.press('Enter');
    await expect(page.locator('.match')).toHaveCount(0);
    await input.dispatchEvent('compositionend');
    await input.fill('풀링');
    await expect(page.locator('.match')).toHaveCount(1);
    await input.press('ArrowDown');
    await page.keyboard.press('Enter');
    await expect(page.locator('.quick-reader')).toContainText('실험');
    await expect(page.locator('.quick-reader a')).toHaveCount(0);
    await page.keyboard.press('Escape');
    await expect(input).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(body).toBeFocused();
    await expect(body).toHaveValue(original);
    expect(await body.evaluate((field:HTMLTextAreaElement)=>[field.selectionStart,field.selectionEnd,field.selectionDirection]))
      .toEqual([1,4,'backward']);
    expect(writes).toBe(0);
    expect(await page.evaluate(()=>sessionStorage.getItem('archive.recent'))).toBeNull();
  });
}

test('opening an unrelated note returns to the filtered page and selected row',async({page,baseURL})=>{
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
  for(let i=0;i<23;i++)
    await page.request.post('/api/v1/documents',{headers,data:{title:'사례 '+i,body:'필터 확인'}});
  await page.request.post('/api/v1/documents',{headers,data:{title:'결정',body:'대안'}});
  await page.goto('/search/');
  const q=page.locator('#query');
  await q.fill('필터');
  await q.press('Enter');
  await page.getByRole('button',{name:'다음',exact:true}).click();
  await expect(page.locator('#results')).toContainText('2 / 2');
  const row=page.locator('#results .note-link').nth(1);
  const expected=await row.getAttribute('href');
  await row.focus();
  await page.getByRole('button',{name:'빠른 열기',exact:true}).click();
  await page.getByLabel('기록 제목 검색').fill('결정');
  await page.locator('.match').click();
  await expect(page.locator('#document h1')).toHaveText('결정');
  await page.goBack();
  await expect(row).toBeFocused();
  await expect(row).toHaveAttribute('href',expected!);
  await expect(q).toHaveValue('필터');
  await page.getByRole('button',{name:'초기화'}).click();
  await page.reload();
  await expect(q).toHaveValue('');
  await expect(page.locator('#results .note-link')).toHaveCount(0);
});
