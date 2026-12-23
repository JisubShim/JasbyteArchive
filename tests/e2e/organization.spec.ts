import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { test, expect, type Page } from '../fixture';

async function addFolder(page:Page, name:string, parent?:string) {
  await page.getByRole('button',{name:'폴더 만들기',exact:true}).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('폴더 이름').fill(name);
  if (parent) await dialog.getByLabel('상위 폴더').selectOption({label:parent});
  await dialog.getByRole('button',{name:'확인'}).click();
  await expect(dialog).toHaveCount(0);
}

test('folder creation, keyboard disclosure and nonempty deletion protect the tree',async({page})=>{
  await page.setViewportSize({width:1366,height:768});
  await page.goto('/');
  const rail=page.locator('#folders');
  await addFolder(page,'프로젝트');
  await addFolder(page,'별빛 탐험','프로젝트');
  const child=rail.getByRole('link',{name:'별빛 탐험'});
  await expect(child).toBeVisible();
  await rail.getByRole('button',{name:'프로젝트 접기'}).press('Enter');
  await expect(child).toHaveCount(0);
  const open=rail.getByRole('button',{name:'프로젝트 펼치기'});
  await expect(open).toBeFocused();
  await open.press('Enter');
  await rail.getByRole('button',{name:'프로젝트 폴더 관리'}).click();
  const dialog=page.getByRole('dialog');
  await expect(dialog.locator('option:disabled')).toHaveCount(2);
  page.once('dialog',d=>d.accept());
  await dialog.getByRole('button',{name:'폴더 삭제'}).click();
  await expect(dialog.getByRole('alert')).toContainText('먼저 옮겨');
  await page.keyboard.press('Escape');
  await expect(rail.getByRole('button',{name:'프로젝트 폴더 관리'})).toBeFocused();
  await child.click();
  await expect(page).toHaveURL(/folder=/);
  await expect(page.locator('#results')).toContainText('문서 0개');
  await rail.getByRole('button',{name:'별빛 탐험 폴더 관리'}).click();
  const name=dialog.getByLabel('폴더 이름');
  await name.fill('가'.repeat(60));
  const prevented = await name.evaluate(n=>!n.dispatchEvent(new KeyboardEvent('keydown',{
    key:'Enter',isComposing:true,bubbles:true,cancelable:true
  })));
  expect(prevented).toBe(true);
  await expect(dialog).toBeVisible();
  await name.press('Enter');
  await expect(dialog).toHaveCount(0);
  for(const width of [1024,390,320]){
    await page.setViewportSize({width,height:844});
    if(width<=800 && await page.locator('#menu').getAttribute('aria-expanded')==='false')
      await page.locator('#menu').click();
    await expect(rail.getByRole('link',{name:'가'.repeat(60)})).toBeVisible();
    expect(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1)).toBeTruthy();
  }
});

test('folder placement keeps inbox and file identity, favorites restore filters',async({page,baseURL,archiveRoot})=>{
  const { csrf_token } = await (await page.request.get('/api/v1/session')).json();
  const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
  const result = await page.request.post('/api/v1/documents',{ headers,data:{title:'별빛 점검',body:'기록 본문'} });
  const note = await result.json();
  const file=join(archiveRoot,'vault','notes','별빛 점검.md');
  const source=readFileSync(file);
  await page.goto('/notes/?status=inbox');
  await addFolder(page,'게임');
  await addFolder(page,'테스트','게임');
  await page.getByRole('button',{name:'별빛 점검 폴더 이동'}).click();
  const dialog=page.getByRole('dialog');
  await dialog.getByLabel('이동할 폴더').selectOption({label:'게임 › 테스트'});
  await dialog.getByRole('button',{name:'확인'}).click();
  const results=page.locator('#results');
  await expect(results).toContainText('게임 › 테스트');
  await expect(results).toContainText('미정리');
  await results.getByRole('button',{name:'별빛 점검 즐겨찾기'}).click();
  await expect(results.locator('.note-star')).toHaveAttribute('aria-pressed','true');
  await page.getByLabel('폴더 범위').selectOption({label:'게임'});
  await expect(results).toContainText('문서 0개');
  await expect(page.locator('#folders [aria-current]')).toHaveText('게임');
  await page.getByLabel('하위 폴더 포함').check();
  await page.getByLabel('즐겨찾기만').check();
  await results.locator('.note-link').click();
  await expect(page.locator('#document')).toContainText('게임 › 테스트');
  await expect(page).toHaveURL(new RegExp(note.id));
  await page.getByRole('button',{name:'미정리로 돌아가기',exact:true}).click();
  await expect(results.locator('.note-link')).toBeFocused();
  await expect(page.getByLabel('즐겨찾기만')).toBeChecked();
  await expect(page.getByLabel('하위 폴더 포함')).toBeChecked();
  expect(readFileSync(file)).toEqual(source);
  const latest=await (await page.request.get('/api/v1/documents/'+note.id)).json();
  expect(latest.revision).toBe(note.revision);
  await results.locator('.note-star').click();
  await expect(results).toContainText('문서 0개');
  await page.getByRole('button',{name:'초기화'}).click();
  await expect(results).toContainText('별빛 점검');
  await expect(page.getByLabel('폴더 범위')).toHaveValue('');
  await expect(page.getByLabel('하위 폴더 포함')).not.toBeChecked();
  await expect(page.getByLabel('즐겨찾기만')).not.toBeChecked();
});

test('shortcut survives a pending folder request and two tabs detect a stale tree',async({page, context})=>{
  let release!:()=>void;
  const gate=new Promise<void>(resolve=>{release=resolve;});
  await page.route('**/api/v1/organization',async route=>{await gate;await route.continue();});
  await page.goto('/notes/');
  await page.keyboard.press('Control+k');
  release();
  await expect(page.getByLabel('검색어')).toBeFocused();
  const other=await context.newPage();
  await other.goto(new URL('/',page.url()).href);
  const create=other.getByRole('button',{name:'폴더 만들기',exact:true});
  await create.click();
  await addFolder(page,'먼저 생성');
  const dialog=other.getByRole('dialog');
  await dialog.getByLabel('폴더 이름').fill('다른 창');
  await dialog.getByRole('button',{name:'확인'}).click();
  await expect(dialog.getByRole('alert')).toContainText('다른 창에서');
  await dialog.getByRole('button',{name:'최신 상태 확인'}).click();
  await expect(dialog.getByRole('alert')).toContainText('먼저 생성');
  await expect(dialog.getByLabel('폴더 이름')).toHaveValue('다른 창');
  await dialog.getByRole('button',{name:'확인'}).click();
  await expect(other.locator('#folders .folder-row')).toHaveCount(2);
});

test('lost response is reconciled without a second toggle and a new session drops old queries',async({page,baseURL})=>{
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
  const doc=await page.request.post('/api/v1/documents',{headers,data:{title:'응답 유실',body:'복귀 검사'}});
  expect(doc.status()).toBe(201);
  let writes=0;
  await page.route('**/api/v1/organization/documents/*/favorite',async route=>{
    writes++;
    const saved=await route.fetch();
    expect(saved.ok()).toBeTruthy();
    await route.abort();
  });
  await page.goto('/notes/');
  const results=page.locator('#results');
  await results.locator('.note-star').click();
  await results.getByRole('button',{name:'최신 상태 확인'}).click();
  await expect(results.locator('.note-star')).toHaveAttribute('aria-pressed','true');
  expect(writes).toBe(1);
  const query=page.getByLabel('검색어');
  await query.fill('복귀 검사');
  await query.press('Enter');
  await expect(results.locator('.note-link')).toHaveText('응답 유실');
  // The input is restored before the old session's search finishes. Observe the next session only.
  const restored = page.waitForResponse(response=>{
    const url = new URL(response.url());
    return url.pathname==='/api/v1/search' && url.searchParams.get('q')==='복귀 검사';
  });
  await page.reload();
  await expect(query).toHaveValue('복귀 검사');
  expect((await restored).ok()).toBeTruthy();
  await expect(results.locator('.note-link')).toHaveText('응답 유실');
  const seen:string[]=[];
  await page.route('**/api/v1/search?*',async route=>{seen.push('search');await route.abort();});
  await page.route('**/api/v1/session',async route=>{
    const response=await route.fetch();
    await route.fulfill({response,json:{...await response.json(),instance_id:crypto.randomUUID()}});
  });
  await page.reload();
  await expect(results.locator('.note-link')).toHaveText('응답 유실');
  await expect(query).toHaveValue('');
  expect(seen).toEqual([]);
});

test('unchecking the final favorite on page two corrects the page and shortcut',async({page,baseURL})=>{
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
  const api=page.request;
  let tree=await (await api.get('/api/v1/organization')).json();
  for(let i=0;i<21;i++){
    const note=await (await api.post('/api/v1/documents',{headers,data:{body:'즐겨찾기 '+i}})).json();
    const result=await api.put('/api/v1/organization/documents/'+note.id+'/favorite',{
      headers:{...headers,'If-Match':'"'+tree.revision+'"'},data:{document_revision:note.revision,favorite:true},
    });
    expect(result.status()).toBe(200);
    tree=await result.json();
  }
  await page.goto('/notes/?favorite=true');
  const results=page.locator('#results');
  await results.getByRole('button',{name:'다음'}).click();
  await expect(results.locator('.note-link')).toHaveCount(1);
  await results.locator('.note-star').click();
  await expect(results).toContainText('문서 20개');
  await expect(results.locator('.note-link').first()).toBeFocused();
  await page.getByLabel('즐겨찾기만').uncheck();
  await expect(results).toContainText('문서 21개');
  await page.reload();
  await expect(results).toContainText('문서 21개');
});
