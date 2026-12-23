import { test, expect } from '../fixture';

const report = {
  nodes:[{id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
    {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'}],
  edges:[],partial:false,unprocessed:0,reasons:[],connection_ticket:'scope',
};
const headers = {'X-Jasbyte-Connections':'1'};

test('saves only on request, restores the last project, disconnects and forgets separately',async ({page})=>{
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
    if (path==='/alpha' && req.method()==='DELETE') {
      projects=[second];
      return route.fulfill({json:{removed:true}});
    }
    if (!path.startsWith('/connections/')) return route.fulfill({json:report});
    expect(req.method()).toEqual('POST');
    expect(req.postData()).toBeNull();
    const command = path.slice('/connections/'.length);
    if (command!=='open') calls.push(command);
    if (command==='save/current/alpha/scope/7') {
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
  await expect(panel.getByLabel('선택 시 1분 자동 확인')).not.toBeChecked();
  await panel.getByLabel('선택 시 1분 자동 확인').check();
  expect(calls).toEqual([]);
  await panel.getByRole('button',{name:'프로젝트 등록 저장'}).press('Enter');
  await expect(panel).toContainText('연결 설정을 저장했어요');
  await page.reload();
  await expect(project).toHaveValue('alpha');
  await expect(page.getByRole('button',{name:'자동 확인 끄기'})).toBeVisible();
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
  await expect(page.getByRole('button',{name:'자동 확인 켜기'})).toBeVisible();
  await expect(panel.locator('li').filter({hasText:'Other'})).toContainText('마지막 선택');
  page.once('dialog',d=>d.dismiss());
  await row.getByText('등록 삭제').click();
  expect(calls).toEqual(['save/current/alpha/scope/7','restore/current/a','last/current/beta']);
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
