import {test,expect} from '../fixture';

test('read a relation in reverse, recover lost response and keep both ordinary links',async({page,baseURL})=>{
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
  const create=async(data:object)=>(await page.request.post('/api/v1/documents',{headers,data})).json();
  const b=await create({title:'풀링',body:'개념'});
  const inline='[풀링](#jasbyte-note-'+b.id+')';
  const a=await create({title:'재사용',body:inline+' '+inline,related_ids:[b.id]});
  await page.goto('/notes/view/?id='+a.id);
  const actions=page.locator('#relations');
  const click=(name:string)=>page.getByRole('button',{name,exact:true}).click();
  let writes=0;
  await page.route('**/organization/relations',async route=>{
    writes++;
    const response=await route.fetch();
    if(writes===1) return route.abort();
    await route.fulfill({response});
  });
  async function pick(value:string,query=false){
    await click('관계 추가');
    if(query) await page.getByLabel('기록 제목 검색').fill('풀링');
    await page.locator('.match').filter({hasText:'풀링'}).click();
    await page.getByLabel('관계 종류').selectOption(value);
  }
  await pick('applies');
  await click('방향 바꾸기');
  await expect(page.getByRole('dialog').locator('p')).toContainText(/풀링.*적용함.*재사용/);
  await click('취소');
  expect(writes).toBe(0);
  await pick('applies',true);
  await click('관계 저장');
  await expect(actions).toContainText('적용함');
  expect(writes).toBe(1);
  await pick('verifies');
  await click('관계 저장');
  await expect(actions).toContainText('검증함');
  await actions.locator('.note-link').click();
  await expect(actions).toContainText('적용 사례');
  await expect(actions).toContainText('검증 근거');
  await click('재사용 적용 사례 해제');
  await click('관계 해제');
  await expect(actions).not.toContainText('적용 사례');
  await expect(actions).toContainText('검증 근거');
  expect(writes).toBe(3);
  await expect(page.locator('#backlinks')).toContainText('직접 연결 · 본문 2곳');
  await page.locator('.citation').click();
  await expect(page.locator('.wiki-link').first()).toBeFocused();
  const fresh=await (await page.request.get('/api/v1/documents/'+a.id)).json();
  expect(fresh.revision).toBe(a.revision);
  await actions.locator('[data-peer]').click();
  await expect(page.locator('#document h1')).toHaveText('풀링');
  await page.goBack();
  await expect(actions.locator('[data-peer]')).toBeFocused();
});

test('touch navigation supports all four widths without writing a draft',async({browser,baseURL})=>{
  const page=await browser.newPage({baseURL,hasTouch:true});
  try {
    const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
    const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
    const title='모의 검증 '+ '가'.repeat(70);
    await page.request.post('/api/v1/documents',{headers,data:{title,body:'상세 확인'}});
    await page.goto('/');
    const body=page.locator('#body');
    await body.fill('홈 입력');
    for(const [width,height] of [[1366,768],[1024,768],[390,844],[320,700]]) {
      await page.setViewportSize({width,height});
      await body.focus();
      if (!await page.locator('#quick-open').isVisible()) await page.locator('#menu').tap();
      await page.locator('#quick-open').tap();
      await page.getByLabel('기록 제목 검색').fill('모의');
      await page.locator('.match').tap();
      const reader=page.locator('.quick-reader');
      await expect(reader).toContainText('상세 확인');
      expect(await reader.evaluate(e=>e.scrollWidth<=e.clientWidth+1)).toBe(true);
      await page.getByText('후보로 돌아가기',{exact:true}).tap();
      await page.getByRole('button',{name:'닫기',exact:true}).tap();
      await expect(body).toHaveValue('홈 입력');
    }
  } finally {await page.close();}
});
