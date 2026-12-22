import { test, expect, type Page } from '../fixture';

async function seed(page:Page, origin:string) {
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const headers={Origin:origin,'X-CSRF-Token':csrf_token};
  async function create(title:string,body:string,category='Inbox') {
    const result=await page.request.post('/api/v1/documents',{headers,data:{title,body,category}});
    expect(result.status()).toBe(201);
    return result.json();
  }
  return {create,headers};
}

test('wiki suggestions disambiguate titles, keep IME input and insert only the selected range',async({page,baseURL})=>{
  const {create}=await seed(page,baseURL!);
  const first=await create('풀링 [기초]','문맥 A','Programming');
  await create('풀링 [기초]','문맥 B');
  await page.goto('/notes/edit/?mode=quick');
  const body=page.locator('#body');
  await expect(body).toBeFocused();
  const popup=page.locator('.wiki-picker');
  await body.fill('앞 뒤');
  await body.evaluate((n:HTMLTextAreaElement)=>n.setSelectionRange(2,2));
  await body.pressSequentially('[[');
  await expect(popup).toContainText('제목을 입력');
  await page.keyboard.insertText('풀링');
  const choices=popup.getByRole('option');
  await expect(choices).toHaveCount(2);
  await expect(popup).toContainText('폴더 없음');
  await expect(popup).toContainText('Programming');
  await body.dispatchEvent('compositionstart');
  await body.dispatchEvent('keydown',{key:'Enter',isComposing:true});
  await expect(body).toHaveValue('앞 [[풀링뒤');
  await body.dispatchEvent('compositionend');
  await expect(choices).toHaveCount(2);
  await body.press('ArrowDown');
  await expect(choices.nth(1)).toHaveAttribute('aria-selected','true');
  if (!(await choices.nth(1).textContent())?.includes('문맥 A')) await body.press('ArrowUp');
  await body.press('Enter');
  const inserted='앞 [풀링 \\[기초\\]](#jasbyte-note-'+first.id+')뒤';
  await expect(body).toHaveValue(inserted);
  await expect(popup).toBeHidden();
  await expect(page.locator('#render')).toContainText('풀링 [기초]');
  await expect(page.locator('#render a')).toHaveCount(0);
  await body.press('Control+z');
  await expect(body).toHaveValue('앞 [[풀링뒤');
  await body.press('Control+y');
  await expect(body).toHaveValue(inserted);
  await body.press('Control+s');
  await expect(page).toHaveURL(/notes\/view/);
  await expect(page.locator('h1')).toHaveText('앞 풀링 [기초]뒤');
});

test('code, escapes, paste and cancelled delayed queries cannot insert a link',async({page})=>{
  await page.goto('/notes/edit/?mode=quick');
  const body=page.locator('#body');
  const popup=page.locator('.wiki-picker');
  await expect(body).toBeFocused();
  for (const prefix of ['~~~\n','    ','\\','![사진](','[기존](']) {
    await body.fill(prefix);
    await body.pressSequentially('[[');
    await expect(popup).toBeHidden();
  }
  await body.fill('붙여넣은 [[내용');
  await expect(popup).toBeHidden();
  await body.fill('');
  let release!:()=>void;
  const wait=new Promise<void>(resolve=>{ release=resolve; });
  await page.route('**/api/v1/search?*',async route=>{ await wait; await route.continue(); },{times:1});
  const started=page.waitForRequest('**/api/v1/search?*');
  await body.pressSequentially('[[slow');
  await started;
  await body.press('Escape');
  release();
  await expect(body).toHaveValue('[[slow');
  await expect(body).toBeFocused();
  await expect(popup).toBeHidden();
  await body.press('Enter');
  await body.pressSequentially('[[none');
  await expect(popup).toContainText('일치하는 제목이 없습니다');
  await body.press('Escape');
  await expect(page.locator('#editor')).toHaveAttribute('data-dirty','true');
});

test('visit the original citation, handle a changed source and hide a deleted target',async({page,baseURL})=>{
  const {create,headers}=await seed(page,baseURL!);
  const b=await create('개념 문서','개념 설명');
  const link='[개념 문서](#jasbyte-note-'+b.id+')';
  const a=await create('재사용 사례','## 개요\n\n'+'도입부\n\n'.repeat(28)+'## 적용\n\n첫 인용 '+link+'\n\n다음 '+link);
  const url='/notes/view/?id=';
  const content=page.locator('#document .markdown');
  const links=content.locator('.wiki-link');
  const panel=page.locator('#backlinks');
  await page.goto(url+a.id);
  await expect(links).toHaveCount(2);
  await expect(page.locator('.connections')).toContainText('본문 2곳');
  for(const width of [1366,1024,390,320]){
    await page.setViewportSize({width,height:768});
    await expect(page.locator('.connections')).toBeVisible();
    expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1)).toBeTruthy();
    const side=await page.locator('.connections').boundingBox();
    const main=await content.boundingBox();
    expect(width===1366?side!.x>=main!.x+main!.width-1:side!.y>=main!.y+main!.height-1).toBeTruthy();
  }
  await links.last().click();
  await expect(panel.locator('.connection-item')).toHaveCount(1);
  await expect(panel).toContainText('첫 인용');
  await expect(panel).not.toContainText(b.id);
  await panel.locator('.citation').press('Enter');
  await expect(links.first()).toBeFocused();
  await expect(links.first()).toBeInViewport();
  await expect(page).toHaveURL(new RegExp(a.id+'$'));
  await links.first().click();
  await expect(panel.locator('.citation')).toBeVisible();
  const changed=await page.request.put('/api/v1/documents/'+a.id,{
    headers:{...headers,'If-Match':'"'+a.revision+'"'},
    data:{title:'재사용 사례',type:'knowledge',category:'Inbox',tags:[],status:'inbox',ai_policy:'local_only',
      related_ids:[],body:'바뀐 위치 '+link}});
  expect(changed.ok()).toBeTruthy();
  await panel.locator('.citation').click();
  await expect(page.locator('.action-result')).toContainText('기록이 바뀌어');
  await expect(links.first()).not.toBeFocused();
  const deleted=await page.request.delete('/api/v1/documents/'+b.id,{headers:{...headers,'If-Match':'"'+b.revision+'"'}});
  expect(deleted.ok()).toBeTruthy();
  await page.reload();
  await expect(content).toContainText('열 수 없는 문서');
  await expect(content).not.toContainText('개념 문서');
  await expect(links).toHaveCount(0);
  expect((await page.request.post('/api/v1/trash/'+b.id+'/restore',{headers})).ok()).toBeTruthy();
  await page.reload();
  await expect(links).toHaveCount(1);
});

test('inline links ignore code, images and ordinary fragments, including a table with escaped label',async({page,baseURL})=>{
  const {create}=await seed(page,baseURL!);
  const target=await create('목표','본문');
  const ref='[표시 \\[A\\]](#jasbyte-note-'+target.id+')';
  const a=await create('표본','😀 '+ref+'\n\n> '+ref+'\n\n- '+ref+'\n\n| 개념 |\n|---|\n| '+ref+' |\n\n`'+ref+'`\n\n!'+ref+'\n\n[절](#section-1)\n\n~~~\n'+ref+'\n~~~');
  await page.goto('/notes/view/?id='+a.id);
  const links=page.locator('.markdown .wiki-link');
  await expect(links).toHaveCount(4);
  await expect(links.first()).toHaveText('표시 [A]');
  await expect(links.first()).toHaveAccessibleName('표시 [A] · 현재 제목 목표');
  await expect(page.locator('.markdown a[href="#section-1"]')).toHaveCount(1);
});

test('mobile selection after lookup failure inserts a link without submitting',async({browser,baseURL})=>{
  const page=await browser.newPage({baseURL,hasTouch:true,viewport:{width:320,height:710}});
  try {
    const {create}=await seed(page,baseURL!);
    const b=await create('인용','source');
    await page.route('**/api/v1/search?*',route=>route.abort(),{times:1});
    await page.goto('/notes/edit/?mode=quick');
    const body=page.locator('#body');
    await expect(body).toBeFocused();
    await body.pressSequentially('[[');
    await page.keyboard.insertText('인용');
    await page.locator('.wiki-picker').getByRole('button',{name:'다시 시도'}).tap();
    await page.getByRole('option',{name:/인용/}).tap();
    await expect(body).toHaveValue('[인용](#jasbyte-note-'+b.id+')');
    await expect(body).toBeFocused();
    await expect(page.locator('#save-state')).toHaveText('미저장');
    expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1)).toBeTruthy();
  } finally { await page.close(); }
});
