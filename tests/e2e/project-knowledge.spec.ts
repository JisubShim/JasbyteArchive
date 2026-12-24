import {expect,test} from '../fixture';

test('links locally, preserves queries on failure, isolates selection and ignores late results',async ({page})=>{
  const projects=[{id:'one',registration:'alpha',names:['Alpha']},{id:'two',registration:'beta',names:['Beta']},
    {id:'temp',names:['Temporary']}];
  const note={id:'n',title:'캐시 설정 <b>raw</b>',type:'decision',ai_policy:'local_only'};
  let version=1,linked=false,reads=0,fail=true,stale=false,delay=false;
  let release!:()=>void;
  const wait=new Promise<void>(r=>{release=r;});
  await page.route('**/api/v1/harness**',async route=>{
    const req=route.request();
    const path=new URL(req.url()).pathname.split('/harness')[1];
    if (!path) return route.fulfill({json:projects,headers:{'X-Jasbyte-Connections':'1'}});
    if (path==='/connections/open') return route.fulfill({json:{
      version:String(version),remember:false,projects,
      entries:projects.slice(0,2).map(p=>({id:p.registration,names:p.names,auto:true})),
    }});
    if (!path.includes('/knowledge/')) return route.fulfill({json:{
      nodes:[],edges:[],partial:false,connection_ticket:'ok',convention:{status:'absent',candidates:[]},
    }});
    expect(req.method()).toBe('POST');
    const body=req.postDataJSON();
    reads++;
    if (delay && path.endsWith('/one')) await wait;
    if (stale) return route.fulfill({status:409,json:{error:{code:'REGISTRATION_CHANGED',message:'등록이 변경됐어요.'}}});
    expect(body.version).toBe(String(version));
    if (path.endsWith('/two')) return route.fulfill({json:{version:String(version),linked:[],candidates:[],total:0,offset:0}});
    if (body.action!=='list') {
      expect(body.note).toBe(note.id);
      if (fail) {
        fail=false;
        return route.fulfill({status:503,json:{error:{code:'ERROR',message:'저장 실패'}}});
      }
      linked=body.action==='link';
      version++;
    }
    const candidates=linked || body.query==='없는 문서'?[]:[note];
    return route.fulfill({json:{version:String(version),linked:linked?[note]:[],candidates,total:candidates.length,offset:0}});
  });
  await page.goto('/harness/');
  const panel=page.locator('#project-knowledge');
  await expect(panel).toBeVisible();
  expect(reads).toBe(0);
  await panel.locator('summary').click();
  await expect(panel).toContainText('로컬 전용');
  await expect(panel.locator('a')).toHaveAttribute('href','/notes/view/?id=n');
  await expect(panel.locator('b')).toHaveCount(0);
  const input=panel.getByLabel('연결할 기록 찾기');
  await input.fill('없는 문서');
  await input.press('Enter');
  await expect(panel).toContainText('일치하는 새 기록이 없어요');
  await input.fill('캐시');
  await input.press('Enter');
  const add=panel.getByRole('button',{name:note.title+' 연결',exact:true});
  await add.click();
  await expect(panel).toContainText('저장 실패');
  await expect(input).toHaveValue('캐시');
  await panel.getByText('다시 시도').click();
  await add.click();
  await expect(panel).toContainText('Alpha · 1개');
  await page.setViewportSize({width:360,height:780});
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  await panel.getByRole('button',{name:note.title+' 연결 해제'}).click();
  await expect(panel).toContainText('Alpha · 0개');
  const before=reads;
  delay=true;
  await input.press('Enter');
  await expect.poll(()=>reads).toBe(before+1);
  const project=page.locator('#project');
  await project.selectOption('two');
  await expect(panel).toContainText('Beta · 0개');
  const late=page.waitForEvent('requestfinished',req=>req.url().endsWith('/knowledge/one'));
  release();
  await late;
  await expect(panel).not.toContainText(note.title);
  await expect(input).toHaveValue('');
  await project.selectOption('temp');
  await expect(panel).toContainText('등록과 폴더 설정을 저장');
  stale=true;
  await project.selectOption('one');
  await expect(panel).toContainText('등록 다시 불러오기');
});
