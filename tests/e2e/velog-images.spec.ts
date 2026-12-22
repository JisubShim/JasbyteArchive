import { test,expect } from '../fixture';
import { existsSync,readdirSync,renameSync } from 'node:fs';
import { join } from 'node:path';

const url='https://velog.velcdn.com/images/fixture/post/test/image.png';
const html='<p align="center">\n  <img src="'+url+'" width="500">\n</p>';
const markdown='![다른 위치]('+url+')';

test('only selected positions are converted once, preserve layout after save and report a missing PNG',async({page,baseURL,archiveRoot})=>{
  const requests:string[]=[];
  let calls=0;
  await page.route('**/*',route=>{
    const uri=new URL(route.request().url());
    if(uri.origin!==baseURL) {requests.push(uri.host);return route.abort();}
    if(uri.pathname.endsWith('/image-imports/fetch')) calls++;
    return route.continue();
  });
  const text=['그림 점검 😀',html,html.replace('500','60%'),markdown,'~~~',html,'~~~'].join('\n\n');
  await page.goto('/notes/edit/?mode=quick');
  const body=page.locator('#body');
  await body.fill(text);
  await expect(page.locator('#render .remote-slot')).toHaveCount(3);
  const open=page.locator('#import-images');
  await open.click();
  const dialog=page.getByRole('dialog');
  const items=dialog.getByRole('checkbox');
  await expect(items).toHaveCount(3);
  await expect(items.first()).not.toBeChecked();
  await items.nth(0).check();
  await items.nth(1).check();
  const click=(name:string)=>dialog.getByRole('button',{name,exact:true}).click();
  await click('선택 확인');
  await expect(dialog).toContainText('2곳의 이미지 주소 1개');
  expect(calls).toBe(0);
  await click('선택한 주소 1개 가져오기');
  await expect(dialog).toContainText('준비 완료 2곳');
  await click('2곳 본문에 적용');
  const applied=await body.inputValue();
  expect(applied).toContain('jasbyte-image-v1 center 500px');
  expect(applied).toContain('jasbyte-image-v1 center 60%');
  expect(applied).toContain(markdown);
  expect(applied).toContain('~~~\n\n'+html);
  expect(calls).toBe(1);
  const folder=join(archiveRoot,'vault','jasbyte-images');
  expect(existsSync(folder)&&readdirSync(folder).length>0).toBe(false);
  await body.press('Control+z');
  await expect(body).toHaveValue(text);
  await body.press('Control+y');
  await expect(body).toHaveValue(applied);
  await page.locator('#save').click();
  const imgs=page.locator('#document .markdown img');
  await expect(imgs).toHaveCount(2);
  await page.reload();
  await expect(imgs).toHaveCount(2);
  for(const [width,height] of [[1366,768],[1024,768],[390,844],[320,700]]){
    await page.setViewportSize({width,height});
    await expect.poll(()=>imgs.first().evaluate(n=>(n as HTMLImageElement).naturalWidth)).toBe(1);
    for (const [i,ratio] of [[0,1],[1,0.6]]) {
      const rect=await imgs.nth(i).evaluate(n=>{
        const parent=n.parentElement!.getBoundingClientRect(),img=n.getBoundingClientRect();
        return {offset:Math.abs(parent.x+parent.width/2-img.x-img.width/2),width:img.width,parent:parent.width};
      });
      expect(rect.offset).toBeLessThanOrEqual(1);
      expect(Math.abs(rect.width-(i?rect.parent*ratio:Math.min(500,rect.parent)))).toBeLessThanOrEqual(1);
    }
  }
  const files=readdirSync(folder);
  expect(files).toHaveLength(1);
  expect(calls).toBe(1);
  expect(requests).toEqual([]);
  renameSync(join(folder,files[0]),join(archiveRoot,'missing.png'));
  await page.goto('/settings/');
  await page.getByRole('button',{name:'백업 만들기'}).click();
  await expect(page.locator('#report')).toContainText('검토 필요');
});

test('existing note keeps failed URLs and cancellation never writes',async({page,baseURL})=>{
  const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
  const failed='![불러올 수 없음](https://velog.velcdn.com/images/missing/a.png)';
  const text=html+'\n\n'+failed+'\n\n![기타](https://example.invalid/a.png)';
  const result=await page.request.post('/api/v1/documents',{headers:{Origin:baseURL!,'X-CSRF-Token':csrf_token},data:{title:'기존 메모',body:text}});
  const {id}=await result.json();
  await page.goto('/notes/view/?id='+id);
  await page.getByRole('link',{name:'외부 이미지 가져오기'}).click();
  const box=page.getByRole('dialog');
  const click=(name:string)=>box.getByRole('button',{name,exact:true}).click();
  await expect(box.getByRole('checkbox').last()).toBeDisabled();
  await click('전체 선택');
  await click('선택 해제');
  await click('취소');
  await expect(page.locator('#body')).toHaveValue(text);
  await page.locator('#import-images').click();
  await click('전체 선택');
  await click('선택 확인');
  await click('선택한 주소 2개 가져오기');
  await expect(box).toContainText('준비 완료 1곳 · 실패 또는 중단 1곳');
  await click('실패·중단 항목 다시 확인');
  await click('선택한 주소 1개 가져오기');
  await click('1곳 본문에 적용');
  await expect(page.locator('#body')).toHaveValue(/jasbyte-image-v1/);
  expect((await (await page.request.get('/api/v1/documents/'+id)).json()).body).toBe(text);
  await page.locator('#save').click();
  await expect(page.locator('#document .markdown img')).toHaveCount(1);
  const saved=await (await page.request.get('/api/v1/documents/'+id)).json();
  expect(saved.body).toContain(failed);
  expect(saved.body).toContain('https://example.invalid/a.png');
});

test('Velog connection retains original HTML while the local note changes, including narrow touch screens',async({browser,baseURL})=>{
  const page=await browser.newPage({baseURL,hasTouch:true,viewport:{width:320,height:700}});
  try {
    const raw='<p align="center"> <img src="'+url+'" width="500"> </p>';
    const post={title:'공개된 글',url:'https://velog.io/@sample/images',body:raw,owner_checked:true};
    let requests=0;
    page.on('request',r=>{if(r.url().endsWith('/image-imports/fetch')) requests++;});
    await page.goto('/blog/');
    const form=page.locator('#velog-import');
    await form.locator('summary').tap();
    await form.getByLabel('기존 글 URL').fill(post.url);
    await form.getByLabel('기존 글 제목').fill(post.title);
    await form.getByLabel('기존 글 본문').fill(raw);
    await form.getByLabel('제가 작성한 글입니다.').check();
    await form.getByRole('button',{name:'연결 미리보기'}).tap();
    await form.getByRole('button',{name:'새 비공개 기록으로 저장'}).tap();
    await form.getByRole('link',{name:'연결한 기록 열기'}).tap();
    await page.getByRole('link',{name:'외부 이미지 가져오기'}).tap();
    const box=page.getByRole('dialog');
    await box.getByRole('checkbox').tap();
    await box.getByRole('button',{name:'선택 확인'}).tap();
    await expect(box).toContainText('주소 1개');
    expect(await box.evaluate(n=>n.scrollWidth<=n.clientWidth+1)).toBe(true);
    expect(requests).toBe(0);
    await box.getByRole('button',{name:'선택한 주소 1개 가져오기'}).tap();
    await expect(box).toContainText('준비 완료 1곳');
    await box.getByRole('button',{name:'1곳 본문에 적용'}).tap();
    await page.locator('#save').tap();
    await expect(page.locator('#document img.note-centered')).toHaveCount(1);
    const {csrf_token}=await (await page.request.get('/api/v1/session')).json();
    const headers={Origin:baseURL!,'X-CSRF-Token':csrf_token};
    const previous=await page.request.post('/api/v1/blog/velog/import-preview',{headers,data:post});
    expect((await previous.json()).previous.body).toBe(raw);
    expect(requests).toBe(1);
  } finally {await page.close();}
});

test('a failed image write leaves the editor retryable without a second external request',async({page,archiveRoot})=>{
  await page.goto('/');
  await page.locator('#body').fill('재시도\n\n'+markdown);
  await page.locator('#open-editor').click();
  let reads=0, writes=0;
  page.on('request',r=>{if(r.url().endsWith('/image-imports/fetch')) reads++;});
  await page.locator('#import-images').click();
  const box=page.getByRole('dialog');
  await box.getByRole('checkbox').check();
  await box.getByRole('button',{name:'선택 확인'}).click();
  await box.getByRole('button',{name:'선택한 주소 1개 가져오기'}).click();
  await expect(box).toContainText('준비 완료 1곳');
  await box.getByRole('button',{name:'1곳 본문에 적용'}).click();
  await page.route('**/api/v1/images/*',route=>{
    if(route.request().method()==='PUT' && writes++===0) return route.abort();
    return route.continue();
  });
  await page.locator('#save').click();
  await expect(page.locator('#save-state')).toHaveText('저장 실패');
  await expect(page.locator('#body')).toHaveValue(/jasbyte-images/);
  expect(readdirSync(join(archiveRoot,'vault','notes'))).toHaveLength(0);
  await page.locator('#save').click();
  await expect(page.getByRole('link',{name:'기록 열기',exact:true})).toBeVisible();
  expect(reads).toBe(1);
  expect(readdirSync(join(archiveRoot,'vault','notes'))).toHaveLength(1);
});

test('closing during transfer stops the queue and a broken PNG cannot be applied',async({page})=>{
  await page.goto('/notes/edit/?mode=quick');
  const source=html+'\n\n'+markdown.replace('image.png','second.png');
  const body=page.locator('#body');
  await body.fill(source);
  const box=page.getByRole('dialog');
  const start=async()=>{
    await page.locator('#import-images').click();
    await expect(box.getByRole('checkbox')).toHaveCount(2);
    for (const c of await box.getByRole('checkbox').all()) await c.check();
    await box.getByRole('button',{name:'선택 확인'}).click();
    await box.getByRole('button',{name:'선택한 주소 2개 가져오기'}).click();
  };
  let reads=0;
  const gate=Promise.withResolvers<void>();
  await page.route('**/image-imports/fetch',async route=>{
    reads++;
    await gate.promise;
    await route.fulfill({contentType:'image/png',body:'corrupt'});
  });
  await expect(page.locator('#import-images')).toBeVisible();
  await expect(page.locator('#body')).toHaveValue(source);
  await start();
  await expect.poll(()=>reads).toBe(1);
  await page.keyboard.press('Control+s');
  await page.keyboard.press('Escape');
  await expect(box).toHaveCount(0);
  gate.resolve();
  await expect(body).toHaveValue(source);
  await start();
  await expect(box).toContainText('준비 완료 0곳 · 실패 또는 중단 2곳');
  await expect(box.getByRole('button',{name:'0곳 본문에 적용'})).toBeDisabled();
  expect(reads).toBe(3);
  await box.getByRole('button',{name:'취소'}).click();
  await expect(body).toHaveValue(source);
});
