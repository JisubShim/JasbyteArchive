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
