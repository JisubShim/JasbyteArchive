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
