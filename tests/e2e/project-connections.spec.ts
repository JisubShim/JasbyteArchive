import { test, expect } from '../fixture';

const report = {
  nodes:[{id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
    {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'}],
  edges:[],partial:false,unprocessed:0,reasons:[],connection_ticket:'scope',
};
const headers = {'X-Jasbyte-Connections':'1'};

test('leaves existing temporary connections alone, restores the last project, disconnects and forgets separately',async ({page})=>{
  await page.clock.install();
  let reads=0;
  const first = {id:'alpha',names:['Source','Manual'],registration:'a'};
  const second = {id:'beta',names:['Other'],registration:'b'};
  const entry = {id:'a',names:first.names,auto:true,watch:true};
  let projects = [second,{...first,registration:''}];
  let entries = [{id:'b',names:second.names,auto:true,watch:false}];
  let last = 'b';
  const calls:string[] = [];
  const state = ()=>({projects,entries,last,version:'current',remember:true});
  await page.route('**/api/v1/harness**',route=>{
    const req = route.request();
    const path = new URL(req.url()).pathname.split('/harness')[1];
    if (!path) return route.fulfill({json:projects,headers});
    if (path==='/alpha' && req.method()==='GET') reads++;
    if (path==='/alpha' && req.method()==='DELETE') {
      projects=[second];
      return route.fulfill({json:{removed:true}});
    }
    if (!path.startsWith('/connections/')) return route.fulfill({json:report});
    expect(req.method()).toEqual('POST');
    expect(req.postData()).toBeNull();
    const command = path.slice('/connections/'.length);
    if (command!=='open') calls.push(command);
    if (command==='save/current/alpha/scope/5') {
      projects=[second,first]; entries.push(entry); last='a';
    } else if (command==='restore/current/a') {
      projects.push(first); last='a';
      return route.fulfill({json:{...state(),focus:'alpha'}});
    } else if (command==='forget/current/a') {
      entries=entries.filter(e=>e.id!=='a'); projects=[second]; last='b';
    } else if (command==='last/current/beta') last='b';
    return route.fulfill({json:state()});
  });
  await page.goto('/harness/');
  const project = page.locator('#project');
  await project.selectOption('alpha');
  const panel = page.locator('#project-registrations');
  await panel.locator('summary').press('Enter');
  await expect(panel).toContainText('현재 연결은 임시');
  await expect(panel.getByLabel(/자동 확인/)).toHaveCount(0);
  expect(calls).toEqual([]);
  await panel.getByRole('button',{name:'프로젝트 등록 저장'}).press('Enter');
  await expect(panel).toContainText('연결 설정을 저장했어요');
  await page.reload();
  await expect(project).toHaveValue('alpha');
  await expect(page.locator('#project-history')).toContainText('첫 분석');
  await expect(panel).not.toContainText('자동 확인');
  const restoredReads=reads;
  await page.clock.fastForward(185000);
  await expect(page.locator('#project-history')).toContainText('첫 분석');
  expect(reads).toBe(restoredReads);
  await page.locator('#remove-project').click();
  await expect(project).toHaveValue('beta');
  await panel.locator('summary').press('Enter');
  const row = panel.locator('li').filter({hasText:'Source'});
  await expect(row).toContainText('연결 해제됨');
  await row.getByText('다시 연결').click();
  await expect(project).toHaveValue('alpha');
  await page.setViewportSize({width:360,height:780});
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  await project.selectOption('beta');
  await expect(panel.locator('li').filter({hasText:'Other'})).toContainText('마지막 선택');
  page.once('dialog',d=>d.dismiss());
  await row.getByText('등록 삭제').click();
  expect(calls).toEqual(['save/current/alpha/scope/5','restore/current/a','last/current/beta']);
  page.once('dialog',d=>d.accept());
  await row.getByText('등록 삭제').click();
  await expect(row).toHaveCount(0);
  await expect(panel).toContainText('등록을 삭제했어요');
  expect(calls.at(-1)).toBe('forget/current/a');
});

test('keeps a failed registration offline and permits temporary analysis during a storage failure',async ({page})=>{
  let damaged = false;
  await page.route('**/api/v1/harness**',route=>{
    const path = new URL(route.request().url()).pathname;
    if (path.endsWith('/harness')) return route.fulfill({headers,json:[{id:'live',names:['Temporary']}]});
    if (path.endsWith('/live')) return route.fulfill({json:report});
    if (damaged) return route.fulfill({status:503,json:{error:{code:'REGISTRY_UNAVAILABLE',message:'등록 파일 오류'}}});
    return route.fulfill({json:{version:'v',projects:[],entries:[
      {id:'gone',names:['Moved'],auto:true,watch:true,unavailable:true},
    ]}});
  });
  await page.goto('/harness/');
  const panel = page.locator('#project-registrations');
  await expect(panel.getByText(/재연결 필요/)).toBeVisible();
  await expect(page.locator('#project-controls')).toBeHidden();
  damaged=true;
  await page.reload();
  await expect(panel).toContainText('등록 파일 오류');
  await expect(page.locator('#project-message')).toContainText('Temporary');
  await expect(panel).not.toContainText('Moved');
});

test('picker saves by default, waits for role mapping and keeps options after restart', async ({page})=>{
  let attached=false, mapped=false, connected=false, version=0;
  let saved:string[]=[];
  const writes:string[]=[];
  const state=()=>({
    projects:connected ? [{id:'p',names:attached?['Demo','Guide']:['Demo'],registration:version?'book':undefined}]:[],
    entries:version?[{id:'book',names:saved,auto:true}]:[],
    last:'book',version:String(version),remember:version<2,
  });
  await page.route('**/api/v1/harness**',route=>{
    const req=route.request();
    const path=new URL(req.url()).pathname.split('/harness')[1];
    if (!path && req.method()==='GET') return route.fulfill({json:state().projects,headers});
    if (!path || path==='/p/attach') {
      connected=true;
      attached=!!path;
      return route.fulfill({json:{id:'p'}});
    }
    if (path==='/connections/open') return route.fulfill({json:state()});
    if (path.startsWith('/connections/save/')) {
      writes.push(path);
      saved=state().projects[0].names;
      version++;
      return route.fulfill({json:{...state(),focus:'p'}});
    }
    if (path==='/p/convention/1/0/1') mapped=true;
    return route.fulfill({json:attached?{...report,connection_ticket:mapped?'pair':undefined,
      convention:{status:'valid',selected:1,candidates:[1],items:[],links:[],roots:[
        {role:'source',alias:'app',root:mapped?0:undefined},{role:'documentation',alias:'docs',root:mapped?1:undefined},
      ]}}:report});
  });
  await page.goto('/harness/');
  const panel=page.locator('#project-registrations');
  await expect(page.locator('#project-save')).toBeChecked();
  await page.locator('#pick-project').click();
  await expect(panel).toContainText('현재 프로젝트 저장됨');
  await panel.locator('summary').click();
  await panel.getByLabel('마지막 등록 프로젝트 기억').uncheck();
  await expect(panel).toContainText('연결 설정을 저장했어요');
  await page.locator('#attach-project').click();
  await expect(panel).toContainText('현재 설정 저장 필요');
  expect(writes).toHaveLength(2);
  await page.getByLabel('app · 소스').selectOption('0');
  await page.getByLabel('docs · 문서').selectOption('1');
  await page.getByRole('button',{name:'폴더 대응 적용'}).click();
  await expect(panel).toContainText('현재 프로젝트 저장됨');
  await page.reload();
  await expect(page.locator('#project')).toContainText('Demo + Guide');
  await expect(panel.getByLabel('마지막 등록 프로젝트 기억')).not.toBeChecked();
  expect(writes).toEqual(['/connections/save/0/p/scope/5','/connections/save/1/p/scope/1','/connections/save/2/p/pair/1']);
});

test('temporary picker, cancel and failed auto-save never claim a durable registration',async ({page})=>{
  let n=0, writes=0;
  const projects:{id:string;names:string[]}[]=[];
  await page.route('**/api/v1/harness**',route=>{
    const req=route.request();
    const path=new URL(req.url()).pathname.split('/harness')[1];
    if (!path && req.method()==='GET') return route.fulfill({json:projects,headers});
    if (!path) {
      if (++n===2) return route.fulfill({json:{cancelled:true}});
      const project={id:'p'+n,names:['Test'+n]};
      projects.push(project);
      return route.fulfill({json:project});
    }
    if (path==='/connections/open')
      return route.fulfill({json:{projects,entries:[],version:'v',remember:true}});
    if (path.startsWith('/connections/save/')) {
      writes++;
      return route.fulfill({status:409,json:{error:{code:'REGISTRATION_CHANGED',message:'목록 확인 필요'}}});
    }
    return route.fulfill({json:report});
  });
  await page.goto('/harness/');
  const panel=page.locator('#project-registrations');
  const save=page.locator('#project-save');
  await save.uncheck();
  await page.locator('#pick-project').click();
  await expect(panel).toContainText('현재 연결은 임시');
  await save.check();
  await page.locator('#pick-project').click();
  await expect(page.locator('#pick-project')).toBeEnabled();
  await page.locator('#pick-project').click();
  await expect(panel).toContainText('자동 저장 실패');
  await expect(panel).not.toContainText('현재 프로젝트 저장됨');
  await expect(page.locator('#project-message')).toContainText('Test3');
  expect(writes).toBe(1);
});
