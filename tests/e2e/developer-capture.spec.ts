import { test, expect } from '../fixture';

test('review confirms a lost PUT once, preserves fields and restores the next inbox row',async({page,baseURL})=>{
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
  const create=async(data:object)=>(await page.request.post('/api/v1/documents',{headers,data})).json();
  const other=await create({title:'이전',body:'기존',type:'decision'});
  const fields={title:'검토할 글',body:'기록 [개념](#jasbyte-note-'+other.id+')',tags:['기술 선택'],
    type:'decision',category:'Programming',ai_policy:'allow_external',related_ids:[other.id]};
  const a=await create(fields);
  let writes=0;
  await page.route('**/documents/'+a.id,async route=>{
    if (route.request().method()!=='PUT') return route.continue();
    writes++;
    expect(route.request().headers()['if-match']).toBe('"'+a.revision+'"');
    expect(route.request().postDataJSON()).toEqual({...fields,status:'reviewed'});
    await route.fetch();
    await route.abort();
  });
  await page.goto('/notes/?status=inbox');
  await page.locator('#type').selectOption('decision');
  const rows=page.locator('#results .note-link');
  await expect(rows).toHaveCount(2);
  await rows.first().click();
  const complete=page.getByRole('button',{name:'정리 완료',exact:true});
  page.once('dialog',d=>d.dismiss());
  await complete.click();
  expect(writes).toBe(0);
  page.once('dialog',d=>d.accept());
  await complete.click();
  await expect(page.locator('.action-result')).toContainText('검토 완료 상태');
  await expect(complete).toHaveCount(0);
  expect(writes).toBe(1);
  expect(await (await page.request.get('/api/v1/documents/'+a.id)).json()).toMatchObject({...fields,status:'reviewed'});
  await page.getByRole('button',{name:'미정리로 돌아가기'}).click();
  await expect(page.locator('#type')).toHaveValue('decision');
  await expect(rows).toHaveCount(1);
  await expect(rows.first()).toBeFocused();
  await rows.first().click();
  page.once('dialog',d=>d.accept());
  await complete.click();
  await expect(page.locator('.action-result')).toContainText('정리를 마쳤어요');
  await page.getByRole('button',{name:'미정리로 돌아가기'}).click();
  await expect(page.locator('#results')).toBeFocused();
  await expect(page.locator('#results')).toContainText('전체 기록 보기');
});

test('reviewing the only row on the last inbox page focuses the preceding record',async({page,baseURL})=>{
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
  for (let i=0;i<21;i++) {
    const response=await page.request.post('/api/v1/documents',{headers,data:{body:'sample '+i}});
    expect(response.status()).toBe(201);
  }
  await page.goto('/notes/?status=inbox');
  const rows=page.locator('#results .note-link');
  await expect(rows).toHaveCount(20);
  const prior=await rows.last().textContent();
  await page.getByRole('button',{name:'다음',exact:true}).click();
  await expect(rows).toHaveCount(1);
  await rows.first().click();
  page.once('dialog',d=>d.accept());
  await page.getByRole('button',{name:'정리 완료',exact:true}).click();
  await expect(page.locator('.action-result')).toContainText('정리를 마쳤어요');
  await page.getByRole('button',{name:'미정리로 돌아가기'}).click();
  await expect(rows).toHaveCount(20);
  await expect(rows.last()).toBeFocused();
  await expect(rows.last()).toHaveText(prior!);
});

test('review will not overwrite a newer revision',async({page,baseURL})=>{
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
  const path='/api/v1/documents';
  const note=await (await page.request.post(path,{headers,data:{body:'기존'}})).json();
  await page.goto('/notes/view/?id='+note.id);
  const complete=page.getByRole('button',{name:'정리 완료',exact:true});
  await expect(complete).toBeVisible();
  const other=await page.request.put(path+'/'+note.id,{headers:{...headers,'If-Match':'"'+note.revision+'"'},
    data:{title:'기존',body:'다른 탭',tags:[],category:'Inbox',status:'inbox',type:'knowledge',related_ids:[],ai_policy:'local_only'}});
  expect(other.ok()).toBeTruthy();
  page.once('dialog',d=>d.accept());
  await complete.click();
  await expect(page.getByText('최신 원본 확인',{exact:true})).toBeVisible();
  expect(await (await page.request.get(path+'/'+note.id)).json()).toMatchObject({body:'다른 탭',status:'inbox'});
});

test('source notes keep hostile Markdown literal in preview and after save',async({page,baseURL})=>{
  const leaks:string[]=[];
  await page.route('**/*',route=>{
    const request=route.request();
    if (new URL(request.url()).origin!==baseURL || request.url().includes('/images/')) {
      leaks.push('unexpected');
      return route.abort();
    }
    return route.continue();
  });
  await page.goto('/notes/edit/?mode=quick');
  const body=page.locator('#body');
  await expect(body).toBeFocused();
  await body.fill('측정 결과');
  const memo='![x](https://example.invalid/a.png) <b>x</b> [내부](#jasbyte-note-20000000-0000-4000-8000-000000000002)';
  const open=page.locator('#add-source');
  await open.click();
  const input=page.getByLabel('출처 한 줄');
  await input.fill('실험\n03');
  const add=page.getByRole('button',{name:'본문 끝에 추가'});
  await add.click();
  await expect(page.getByRole('dialog')).toContainText('줄바꿈');
  await page.keyboard.press('Escape');
  await expect(body).toHaveValue('측정 결과');
  await open.click();
  await input.fill(memo);
  await add.click();
  await expect(page.locator('#render code')).toHaveText(memo);
  await expect(page.locator('#render img,#render a')).toHaveCount(0);
  await body.press('Control+s');
  await expect(page.locator('#document .markdown code')).toHaveText(memo);
  await expect(page.locator('#document .markdown img,#document .markdown a,.connections .connection-item')).toHaveCount(0);
  expect(leaks).toEqual([]);
});

test('templates require confirmation and undo restores both selection and type',async({page})=>{
  await page.goto('/notes/edit/?mode=quick');
  const body=page.locator('#body');
  const type=page.locator('#type');
  const open=page.locator('#add-template');
  const add=page.getByRole('button',{name:'본문 끝에 추가'});
  await expect(body).toBeFocused();
  await open.click();
  await page.getByLabel('양식 선택').selectOption('decision');
  await add.click();
  await expect(page.getByRole('dialog')).toContainText('요약');
  await page.getByLabel('한 줄 요약').fill('구독 관리');
  await add.click();
  await expect(body).toHaveValue(/^구독 관리\n\n## 문제와 제약/);
  await expect(type).toHaveValue('decision');
  await page.getByRole('button',{name:'추가 취소'}).click();
  await expect(body).toHaveValue('');
  await expect(type).toHaveValue('knowledge');
  await expect(page.locator('#editor')).not.toHaveAttribute('data-dirty','true');
  await body.fill('원래 내용');
  await body.evaluate((n:HTMLTextAreaElement)=>n.setSelectionRange(1,3));
  await open.click();
  await page.getByLabel('양식 선택').selectOption('devlog');
  await page.keyboard.press('Escape');
  await expect(open).toBeFocused();
  expect(await body.evaluate((n:HTMLTextAreaElement)=>[n.selectionStart,n.selectionEnd])).toEqual([1,3]);
  await open.click();
  await page.getByLabel('양식 선택').selectOption('devlog');
  await add.click();
  await expect(body).toHaveValue(/^원래 내용\n\n## 프로젝트와 목표/);
  await expect(type).toHaveValue('devlog');
  await body.pressSequentially('test');
  await expect(page.locator('#undo-addition')).toBeHidden();
  await body.press('Control+s');
  await expect(page.locator('#document h1')).toHaveText('원래 내용');
});

test('inline capture keeps the attempt through expansion and resets only after success',async({page})=>{
  const keys:string[]=[];
  await page.route('**/api/v1/documents',async route=>{
    const req=route.request();
    keys.push(req.headers()['idempotency-key']);
    const response=await route.fetch();
    if(keys.length===1) return route.abort();
    await route.fulfill({response});
  });
  await page.goto('/?mode=archive&id=invalid');
  const body=page.locator('#body');
  const save=page.locator('#save');
  await body.fill('   ');
  await save.click();
  await expect(page.locator('#message')).toContainText('본문을 입력');
  expect(keys).toHaveLength(0);
  await body.fill('OnHit 중복');
  await save.click();
  await expect(page.locator('#save-state')).toHaveText('저장 확인 필요');
  await body.evaluate((n:HTMLTextAreaElement)=>n.setSelectionRange(1,4));
  await page.locator('#open-editor').click();
  await expect(body).toHaveValue('OnHit 중복');
  expect(await body.evaluate((n:HTMLTextAreaElement)=>[n.selectionStart,n.selectionEnd])).toEqual([1,4]);
  await page.locator('#home-actions a').click();
  await expect(body).toHaveValue('OnHit 중복');
  await body.press('Control+s');
  await expect(page.locator('#message a')).toHaveText('기록 열기');
  expect(keys).toEqual([keys[0],keys[0]]);
  await expect(body).toHaveValue('');
  await expect(page.locator('#summary')).toContainText('1개');
  await expect(page.locator('#organize')).toContainText('1개');
  await expect(page.locator('#recent .note-link,#inbox .note-link')).toHaveCount(1);
  const note=await (await page.request.get('/api/v1/documents/'+keys[0])).json();
  expect(note).toMatchObject({title:'OnHit 중복',category:'Inbox',status:'inbox',type:'knowledge',ai_policy:'local_only'});
  await body.fill('다음 기록');
  await body.press('Control+s');
  await expect(page.locator('#summary')).toContainText('2개');
  expect(keys).toHaveLength(3);
  expect(keys[2]).not.toBe(keys[0]);
  await expect(page.locator('.wiki-picker')).toHaveCount(1);
});
