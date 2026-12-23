import { test, expect } from '../fixture';

test('reviews candidates per source without rebinding roots or changing the verdict', async ({page})=>{
  let reads = 0;
  const nodes = [
    {id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
    {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'},
    {id:2,root:0,path:'AGENTS.md',kind:'instruction',status:'found'},
    {id:3,root:0,path:'guide.md',kind:'scope',status:'ambiguous'},
    {id:4,root:0,path:'example.md',kind:'scope',status:'review'},
  ];
  const edges = [{from:0,to:2,reason:'지침',line:0},
    {from:2,to:3,reason:'경로 표기',line:7,candidates:[
      {root:0,path:'guide.md',present:true,basis:'문서 기준'},
      {root:1,path:'guide.md',present:true,basis:'다른 루트'}]},
    {from:2,to:4,reason:'경로 표기',line:8,candidates:[
      {root:1,path:'example.md',present:false,basis:'다른 루트'}]}];
  const convention = {status:'valid',candidates:[0],selected:0,
    roots:[{alias:'src',role:'source',root:0},{alias:'notes',role:'documentation',root:1}],
    items:[{index:0,kind:'rule',path:'guide.md',root:1,id:'docs',alias:'notes',line:16,status:'present'}],links:[]};
  const comparison = {files:[],relations:[1,2].map(discovery=>({state:'pending',reason:'참조 불명확',discovery}))};
  await page.route('**/api/v1/harness',route=>route.fulfill({json:[{id:'demo',names:['Demo','Manual']}]}));
  await page.route('**/api/v1/harness/demo**',route=>{
    reads++;
    return route.fulfill({json:{nodes,edges,convention,comparison,partial:false,reasons:[],unprocessed:0}});
  });
  await page.goto('/harness/');
  await page.getByRole('button',{name:'구조 비교'}).click();
  const panel = page.getByRole('region',{name:'하네스 구조 비교'});
  const pending = panel.getByRole('button',{name:/판단 보류/});
  await pending.press('Enter');
  const reasons = panel.getByRole('combobox',{name:'보류 사유'});
  await expect(reasons).toContainText('동명 후보 · 1');
  await reasons.selectOption('후보 없음');
  await panel.locator('summary').press('Enter');
  await expect(panel).toContainText('Manual / example.md');
  await expect(panel.locator('.hr-options button')).toHaveCount(0);
  await reasons.selectOption('동명 후보');
  await panel.getByRole('searchbox').fill('example.md');
  await expect(reasons).toHaveValue('동명 후보');
  await expect(panel.locator('.hc-entry')).toHaveCount(0);
  await panel.getByRole('searchbox').fill('Manual');
  await expect(panel).toContainText('7행');
  await panel.locator('summary').press('Enter');
  const options = panel.locator('.hr-options button');
  await options.first().press('Enter');
  await expect(panel.locator('.hr-preview')).toContainText('src:guide.md');
  await options.last().press('Enter');
  await expect(options.last()).toHaveAttribute('aria-pressed','true');
  await expect(panel.locator('.hr-preview')).toContainText('harness.yaml 16행');
  await expect(panel.locator('.hr-preview')).toContainText('notes:guide.md');
  await expect(pending).toContainText('2');
  await page.setViewportSize({width:360,height:760});
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  await panel.getByRole('button',{name:/발견.*7행/}).press('Enter');
  const map = page.getByRole('region',{name:'선택한 항목의 연결도'});
  await map.getByText('동명 후보 2개 대조').click();
  await map.getByRole('button',{name:/다른 루트.*Manual/}).click();
  await expect(map).toContainText('notes:guide.md');
  expect(reads).toBe(1);
});

test('dashboard switches windows, opens the indicated pair and clears stale diagnostics', async ({page})=>{
  const day = 86400000, now = Date.now();
  const times = [now-12*day,now-3*day,now-day];
  const trend = times.map((time,i)=>({time,totals:{missing:i===0?1:0},recovered:i===1?1:0}));
  const projects = [{id:'first',names:['Demo']},{id:'second',names:['Other']}];
  const report = (missing:boolean)=>({
    nodes:[
      {id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
      {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'},
      {id:2,root:0,path:'sample.md',kind:'document',status:missing?'missing':'found'},
    ],edges:[{from:0,to:2,reason:'문서 링크',line:1}],partial:false,reasons:[],unprocessed:0,
  });
  let status = 'held';
  await page.route('**/api/v1/harness**',route=>{
    const path = new URL(route.request().url()).pathname;
    if (path.endsWith('/harness')) return route.fulfill({json:projects});
    if (path.endsWith('/second')) return route.fulfill({json:{...report(false),partial:status==='held',
      archive:{status,enabled:false,current:{missing:0}}}});
    const state = {status:'ready',enabled:false,days:30,ticket:'v',times,trend,current:{missing:1}};
    if (path.endsWith('/first')) return route.fulfill({json:{...report(true),archive:state}});
    expect(path).toBe('/api/v1/harness/first/history/compare/v/'+times[0]+'/'+times[1]);
    return route.fulfill({json:{state,pair:[{time:times[0],report:report(true)},{time:times[1],report:report(false)}]}});
  });
  await page.goto('/harness/');
  const panel = page.locator('#project-dashboard');
  await panel.locator('summary').press('Enter');
  await panel.locator('[data-metric=missing]').press('Enter');
  await expect(panel.locator('li')).toContainText('Demo/sample.md');
  await expect(panel).toContainText('누락 복구 0건');
  await panel.getByText('최근 30일').press('Enter');
  await expect(panel).toContainText('누락 복구 1건');
  await expect(panel.locator('.hd-delta')).toHaveText('-1');
  await page.setViewportSize({width:360,height:800});
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  await panel.getByRole('button',{name:/변화 상세/}).first().press('Enter');
  await expect(page.locator('.ha-result')).toBeFocused();
  await page.locator('.ha-result').getByRole('button',{name:'해결 근거 1'}).click();
  await expect(page.locator('.ha-result li')).toContainText('sample.md');
  await page.locator('#project').selectOption('second');
  await expect(panel).toContainText('진단 보류');
  await expect(panel.locator('.hd-point')).toHaveCount(0);
  await expect(panel).not.toContainText('sample.md');
  status='unavailable';
  await page.getByRole('button',{name:'다시 읽기'}).click();
  await expect(panel).toContainText('보관 상태를 확인');
});

test('opts in, syncs, compares saved points and separately confirms clearing', async ({page})=>{
  const first = Date.now()-60000, second = first+30000;
  let times:number[] = [], enabled = false, changed = false, failed = false;
  const actions:string[] = [];
  const report = (missing:boolean)=>({
    nodes:[
      {id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
      {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'},
      {id:2,root:0,path:'AGENTS.md',kind:'instruction',status:missing?'missing':'found'},
    ],edges:[{from:0,to:2,reason:'지침',line:0}],partial:false,reasons:[],unprocessed:0,
  });
  const state = ()=>({status:'ready',enabled,days:90,times,ticket:'revision',due:enabled && changed && times.length===1,
    current:{missing:changed?1:0},trend:times.map(time=>({time,totals:{missing:time===first?0:1}}))});
  await page.route('**/api/v1/harness**',route=>{
    const path = new URL(route.request().url()).pathname;
    if (path.endsWith('/harness')) return route.fulfill({json:[{id:'demo',names:['Demo']}]});
    if (path.endsWith('/demo')) return route.fulfill({json:{...report(changed),archive:state()}});
    const [action,ticket,a,b] = path.split('/history/')[1].split('/');
    expect(route.request().method()).toBe('POST');
    expect(ticket).toBe('revision');
    actions.push(action);
    if (failed) return route.fulfill({status:409,json:{error:{code:'HISTORY_CHANGED',message:'보관 내역 변경'}}});
    if (action==='90') { enabled=true; times=[first]; }
    if (action==='sync') times.push(second);
    if (action==='off') enabled=false;
    if (action==='clear') times=[];
    if (action==='compare') {
      expect([Number(a),Number(b)]).toEqual(times);
      return route.fulfill({json:{state:state(),pair:[{time:first,report:report(false)},{time:second,report:report(true)}]}});
    }
    return route.fulfill({json:{state:state()}});
  });
  await page.setViewportSize({width:360,height:760});
  await page.goto('/harness/');
  const panel = page.locator('#project-archive');
  const button = (name:string)=>panel.getByRole('button',{name,exact:true});
  await panel.locator('summary').press('Enter');
  await expect(panel).toContainText('꺼짐');
  expect(actions).toEqual([]);
  await button('보관 켜기').press('Enter');
  await expect(panel).toContainText('90일 보관 중 · 1시점');
  await expect(page.locator('#project-dashboard')).toContainText('변화 확인에는 두 시점');
  changed=failed=true;
  const refresh = page.getByRole('button',{name:'다시 읽기'});
  await refresh.click();
  await expect(panel.getByRole('status')).toContainText('다시 읽기');
  await expect(page.locator('#project-report')).toContainText('AGENTS.md');
  failed=false;
  await refresh.click();
  await expect(panel).toContainText('2시점');
  await page.reload();
  await panel.locator('summary').press('Enter');
  await panel.getByLabel('이후 시점').selectOption(String(first));
  await expect(button('시점 비교')).toBeDisabled();
  await panel.getByLabel('이후 시점').selectOption(String(second));
  await button('시점 비교').press('Enter');
  await button('새 누락 1').click();
  await expect(panel.locator('li')).toContainText('현재 · 누락');
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  await button('보관 중지').click();
  await expect(panel).toContainText('보관 중지 · 2시점');
  page.once('dialog',d=>d.dismiss());
  await button('보관 기록 삭제').click();
  expect(actions).toEqual(['90','sync','sync','compare','off']);
  page.once('dialog',d=>d.accept());
  await button('보관 기록 삭제').click();
  await expect(panel).toContainText('꺼짐 · 0시점');
  await expect(page.locator('#project-dashboard .hd-point')).toHaveCount(0);
});

test('isolates structural history, holds partial results and forgets a removed project', async ({page})=>{
  let status = 'found', partial = false, denied = false;
  const projects = [{id:'alpha',names:['Demo']},{id:'beta',names:['Demo']}];
  await page.route('**/api/v1/harness',route=>route.fulfill({json:projects}));
  await page.route('**/api/v1/harness/*',route=>{
    if (denied) return route.fulfill({status:404,json:{error:{code:'NOT_FOUND',message:'연결 없음'}}});
    const a = route.request().url().endsWith('alpha');
    const nodes = [
      {id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
      {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'},
      {id:2,root:0,path:'AGENTS.md',kind:'instruction',status:'found'},
      {id:3,root:0,path:a?'alpha.ps1':'beta.ps1',kind:'check',status},
    ];
    const edges = [{from:0,to:2,reason:'지침',line:0},{from:2,to:3,reason:'경로 표기',line:4}];
    return route.fulfill({json:{nodes:partial?nodes.slice(0,3):nodes,edges:partial?edges.slice(0,1):edges,
      partial,reasons:['시간 제한'],unprocessed:0}});
  });
  await page.goto('/harness/');
  const history = page.getByRole('region',{name:'하네스 변경 이력'});
  const refresh = page.getByRole('button',{name:'다시 읽기'});
  await expect(history).toContainText('첫 분석');
  status = 'missing';
  await refresh.click();
  await history.getByRole('button',{name:'변경 이력 · 1회'}).press('Enter');
  await history.getByRole('button',{name:'새 누락 1',exact:true}).click();
  await expect(history.locator('li')).toContainText('현재 · 누락');
  await page.setViewportSize({width:360,height:760});
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  partial = true;
  await refresh.click();
  await expect(history).toContainText('부분 분석 · 비교 보류');
  await expect(history).toContainText('변경 이력 · 1회');
  partial = false;
  status = 'found';
  await refresh.click();
  await expect(history).toContainText('변경 이력 · 2회');
  await expect(history.locator('li')).toContainText('이전 · 누락');
  await history.locator('.hh-timeline button').last().click();
  await expect(history.locator('li')).toContainText('현재 · 누락');
  const select = page.locator('#project');
  await select.selectOption('beta');
  await expect(history).toContainText('변경 이력 · 0회');
  await expect(history).not.toContainText('alpha.ps1');
  await select.selectOption('alpha');
  await expect(history).toContainText('변경 이력 · 2회');
  denied = true;
  await refresh.click();
  await expect(history).toBeHidden();
  await expect(page.locator('#project-history')).not.toContainText('alpha.ps1');
  await expect(page.locator('.hh-entries')).toBeEmpty();
  denied = false;
  await refresh.click();
  await expect(history).toContainText('변경 이력 · 0회');
});

test('polls only when opted in and visible, preserves unchanged exploration and stops on failure',async ({page})=>{
  await page.clock.install();
  let reads = 0, fail = false;
  await page.route('**/api/v1/harness',route=>route.fulfill({json:[{id:'alpha',names:['Demo']},{id:'beta',names:['Demo']}]}));
  await page.route('**/api/v1/harness/*',async route=>{
    reads++;
    if (fail) return route.fulfill({status:409,json:{error:{code:'PROJECT_BUSY',message:'다시 확인하세요.'}}});
    return route.fulfill({json:{nodes:[
      {id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
      {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'},
      {id:2,root:0,path:'AGENTS.md',kind:'instruction',status:'found'},
    ],edges:[{from:0,to:2,reason:'지침',line:0}],partial:false}});
  });
  await page.goto('/harness/');
  const history = page.getByRole('region',{name:'하네스 변경 이력'});
  const on = history.getByRole('button',{name:'자동 확인 켜기'});
  await expect(on).toBeEnabled();
  const tick = ()=>page.clock.fastForward(61000);
  await tick();
  expect(reads).toBe(1);
  await page.getByLabel('항목 찾기').fill('AGENTS');
  await on.click();
  await tick();
  await expect(history).toContainText('구조 변화 없음');
  expect(reads).toBe(2);
  await expect(page.getByLabel('항목 찾기')).toHaveValue('AGENTS');
  const hide = (hidden:boolean)=>page.evaluate(value=>{
    Object.defineProperty(document,'hidden',{configurable:true,value});
    document.dispatchEvent(new Event('visibilitychange'));
  },hidden);
  await hide(true);
  await tick();
  expect(reads).toBe(2);
  await hide(false);
  fail = true;
  await tick();
  await expect(history).toContainText('읽기 실패 · 자동 확인 중지');
  await expect(on).toBeEnabled();
  await tick();
  expect(reads).toBe(3);
  fail = false;
  await on.click();
  await tick();
  await expect(page.getByLabel('항목 찾기')).toBeVisible();
  await history.getByText('자동 확인 끄기').click();
  await tick();
  expect(reads).toBe(4);
  await on.click();
  await page.locator('#project').selectOption('beta');
  await expect(on).toBeEnabled();
  await tick();
  expect(reads).toBe(5);
  await page.reload();
  await expect(history).toContainText('첫 분석');
});

test('switching projects cancels an outstanding automatic read',async ({page})=>{
  await page.clock.install();
  let calls = 0;
  let release!:()=>void;
  const delay = new Promise<void>(resolve=>{release=resolve;});
  await page.route('**/api/v1/harness',route=>route.fulfill({json:[{id:'alpha',names:['One']},{id:'beta',names:['Two']}]}));
  await page.route('**/api/v1/harness/*',async route=>{
    const alpha = route.request().url().endsWith('alpha');
    if (alpha && ++calls===2) await delay;
    await route.fulfill({json:{nodes:[
      {id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
      {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'},
      {id:2,root:0,path:alpha?'One.md':'Two.md',kind:'instruction',status:'found'},
    ],edges:[{from:0,to:2,reason:'지침',line:0}],partial:false}});
  });
  await page.goto('/harness/');
  await page.getByText('자동 확인 켜기').click();
  await page.clock.fastForward(61000);
  await expect.poll(()=>calls).toBe(2);
  const canceled = page.waitForEvent('requestfailed',request=>request.url().endsWith('/harness/alpha'));
  await page.locator('#project').selectOption('beta');
  release();
  await canceled;
  await expect(page.locator('#project-report')).toContainText('Two.md');
  await expect(page.locator('#project-report')).not.toContainText('One.md');
  await expect(page.getByText('자동 확인 켜기')).toBeEnabled();
});

test('compares files separately from relations and navigates both sources locally', async ({page}) => {
  let reads = 0;
  const nodes = [
    {id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
    {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'},
    {id:2,root:0,path:'AGENTS.md',kind:'instruction',status:'found'},
    ...Array.from({length:22},(_,i)=>({id:i+3,root:0,path:'docs/doc'+i+'.md',kind:'document',status:'found'})),
  ];
  const edges = [{from:0,to:2,line:0,reason:'지침 후보'},
    ...nodes.slice(3).map(n=>({from:2,to:n.id,line:n.id,reason:'문서 링크'}))];
  const convention = {status:'valid',candidates:[0],selected:0,items:[
    {index:0,kind:'agent',id:'codex',line:3,status:'declared'},
    {index:1,kind:'instruction',path:'AGENTS.md',root:0,line:4,status:'present'},
    {index:2,kind:'skill',id:'lint',line:9,status:'blocked'},
  ],links:[{from:0,to:1,field:'instructions',line:4},{from:0,to:2,field:'skills',line:5}]};
  const comparison = {
    relations:[{state:'matched',declaration:0,discovery:0},{state:'pending',declaration:1,reason:'접근 차단'},
      ...edges.slice(1).map((_,i)=>({state:'discovered',discovery:i+1}))],
    files:[{state:'matched',declaration:1,discovery:2},{state:'pending',declaration:2,reason:'접근 차단'},
      ...nodes.slice(3).map(n=>({state:'discovered',discovery:n.id}))],
  };
  await page.route('**/api/v1/harness', route=>route.fulfill({json:[{id:'demo',names:['Demo']}]}));
  await page.route('**/api/v1/harness/demo',route=>route.fulfill({json:{
    nodes,edges,partial:false,unprocessed:0,budget:{files:23,file_limit:256,probes:34,probe_limit:512,skipped_references:0},
    ...(++reads === 1 ? {comparison,convention} : {}),
  }}));
  await page.goto('/harness/');
  const compare = page.getByRole('button',{name:'구조 비교'});
  await compare.press('Enter');
  const panel = page.getByRole('region',{name:'하네스 구조 비교'});
  const query = panel.getByRole('searchbox');
  await expect(page.locator('#project-report')).toContainText('파일 항목 23/256');
  await expect(panel.locator('.hc-entry')).toHaveCount(20);
  await panel.getByText('다음 페이지').click();
  await expect(panel.locator('.hc-entry')).toHaveCount(4);
  await panel.getByText('판단 보류',{exact:true}).first().click();
  await expect(panel).toContainText('접근 차단');
  await query.fill('nothing');
  await expect(panel).toContainText('조건에 맞는 결과가 없어요');
  await query.clear();
  await panel.getByText('양쪽 일치',{exact:true}).first().click();
  await expect(panel).toContainText('폴더 탐색');
  await panel.getByRole('button',{name:/선언.*4행/}).press('Enter');
  await expect(page.getByRole('heading',{name:'Codex'})).toBeFocused();
  await compare.click();
  await panel.getByText('발견만',{exact:true}).first().click();
  await query.fill('doc21.md');
  await panel.getByRole('button',{name:/문서 링크.*24행/}).click();
  await expect(page.getByRole('heading',{name:'AGENTS.md'})).toBeFocused();
  await compare.click();
  await panel.getByText('파일 24').click();
  await expect(panel).toContainText('자동 분석 · 파일 경로');
  await page.setViewportSize({width:360,height:760});
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  expect(reads).toBe(1);
  await page.getByRole('button',{name:'다시 읽기'}).click();
  await expect(compare).toHaveCount(0);
  await expect(page.getByRole('region',{name:'선택한 항목의 연결도'})).toBeVisible();
});

test('chooses one declaration and maps distinct session folders explicitly', async ({ page }) => {
  const requests: string[] = [];
  const project = {id:'example', names:['App', 'Docs']};
  const base = '/api/v1/harness';
  await page.route('**/api/v1/harness**', async route => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    if (path === base) return route.fulfill({json:[project]});
    if (request.method() === 'POST') {
      expect(request.postData()).toBeNull();
      expect(request.headers()['x-csrf-token']).toBeTruthy();
      requests.push(path);
    }
    const bound = requests.length > 1;
    const convention = requests.length === 0 ? {status:'conflict', candidates:[0,1]} : {
      status:'valid', candidates:[0,1], selected:1, project_id:'notes',
      roots:[{alias:'app',role:'source',root:bound ? 0 : undefined},
        {alias:'internal',role:'documentation',root:bound ? 1 : undefined}],
      links:[{from:0,to:1,field:'instructions',line:3},{from:0,to:2,field:'skills',line:4}],
      items:[
        {index:0,kind:'agent',id:'codex',line:3,status:'declared'},
        {index:1,kind:'instruction',path:'AGENTS.md',alias:'app',line:3,status:bound?'present':'unbound'},
        {index:2,kind:'skill',id:'review',path:'skills/review.md',alias:'internal',line:7,status:bound?'missing':'unbound'},
      ],
    };
    return route.fulfill({json:{partial:false, nodes:[
      {id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
      {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'},
      {id:2,root:0,path:'AGENTS.md',kind:'instruction',status:'found'},
    ],edges:[{from:0,to:2,line:0,reason:'지침'}],convention}});
  });
  await page.goto('/harness/');
  const panel = page.getByRole('region',{name:'하네스 선언 연결'});
  await panel.getByRole('button',{name:'2 · Docs 선언 선택'}).click();
  await expect(panel).toContainText('미연결 2개');
  await expect(page.getByRole('region',{name:'하네스 선언 그래프'})).toContainText('미연결');
  await panel.getByLabel('app · 소스').selectOption('0');
  await panel.getByLabel('internal · 문서').selectOption('0');
  const apply = panel.getByRole('button',{name:'폴더 대응 적용'});
  await expect(apply).toBeDisabled();
  await panel.getByLabel('internal · 문서').selectOption('1');
  await apply.click();
  await expect(panel).toContainText('선언 연결 2개 · 파일 확인 1개 · 누락 1개');
  await expect(page.getByRole('region',{name:'하네스 선언 그래프'})).toContainText('누락');
  expect(requests).toEqual([base + '/example/convention/1/-/-', base + '/example/convention/1/0/1']);
  await page.getByRole('button',{name:'다시 읽기'}).click();
  await panel.getByText('폴더 대응 설정').click();
  await expect(panel.getByLabel('app · 소스')).toHaveValue('0');
  await page.getByRole('button',{name:'자동 분석',exact:true}).click();
  await expect(page.getByRole('region',{name:'선택한 항목의 연결도'})).toContainText('AGENTS.md');
  await page.setViewportSize({width:360,height:760});
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
});

test('follows shared declarations, keeps evidence directional and clears stale graph state', async ({page,baseURL}) => {
  let valid = true;
  const requests:string[] = [];
  const external:string[] = [];
  const items = [
    ['agent','codex','declared'], ['agent','claude-code','declared'], ['skill','review','present','skills/review.md'],
    ['rule','safe','blocked'], ['check','lint','present','tools/lint.ps1'], ['specification','find','present','specs/find/spec.md'],
    ['plan',undefined,'missing','specs/find/plan.md'], ['tasks',undefined,'unknown','specs/find/tasks.md'],
    ['rule','orphan','present','rules/orphan.md'],
  ].map(([kind,id,status,path],index)=>({kind,id,status,path,line:index+2,index}));
  const links = [
    [0,2,'skills',2],[1,2,'skills',3],[2,3,'requires',5],[2,4,'checks',5],
    [5,4,'checks',10],[5,6,'plan',8],[5,7,'tasks',9],
  ].map(([from,to,field,line])=>({from,to,field,line}));
  await page.route('**/*', route => {
    const url = new URL(route.request().url());
    if (url.origin !== new URL(baseURL!).origin) { external.push(url.origin); return route.abort(); }
    if (!url.pathname.startsWith('/api/v1/harness')) return route.continue();
    requests.push(url.pathname);
    if (url.pathname === '/api/v1/harness') return route.fulfill({json:[{id:'alpha',names:['Alpha']},{id:'beta',names:['Beta']}]});
    const convention = valid && url.pathname.endsWith('alpha')
      ? {status:'valid',selected:0,candidates:[0],links,items,roots:[]}
      : {status:'syntax',selected:0,candidates:[0],error:{message:'입력을 확인하세요.',line:14}};
    return route.fulfill({json:{partial:false,convention,captions:{8:{title:'독립 규칙',description:'검색 대상의 범위를 정해요.',source:'yaml'}},nodes:[
      {id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
      {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'},
      {id:2,root:0,path:'AGENTS.md',kind:'instruction',status:'found'},
    ],edges:[{from:0,to:2,line:0,reason:'지침'}]}});
  });
  await page.goto('/harness/');
  const graph = page.getByRole('region',{name:'하네스 선언 그래프'});
  const nodes = graph.getByRole('group',{name:'선언 항목과 방향선'});
  const heading = graph.getByRole('heading',{level:2});
  await expect(heading).toHaveText('review');
  await expect(nodes.getByRole('button')).toHaveCount(5);
  const card = nodes.getByRole('button',{name:/Claude Code/});
  await card.scrollIntoViewIfNeeded();
  const x = ()=>card.evaluate(el=>el.getBoundingClientRect().left);
  const start = await x();
  const pos = (await card.boundingBox())!;
  await page.mouse.move(pos.x+20,pos.y+24);
  await page.mouse.down();
  await page.mouse.move(pos.x+74,pos.y+52,{steps:10});
  await page.mouse.up();
  await expect.poll(x).toBeGreaterThan(start+30);
  await expect(heading).toHaveText('review');
  await graph.getByRole('button',{name:'다시 정렬'}).click();
  await expect.poll(x).toBeCloseTo(start,0);
  await nodes.getByRole('button',{name:/Claude Code/}).press('Enter');
  await expect(heading).toBeFocused();
  await expect(heading).toHaveText('Claude Code');
  await graph.getByRole('button',{name:/review.*스킬 사용.*3행/}).click();
  await nodes.getByRole('button',{name:/검사.*lint/}).click();
  await expect(graph).toContainText('검사를 실행하지 않았습니다');
  await graph.getByRole('button',{name:/연결된 명세 1개/}).click();
  const files = page.getByRole('region',{name:'하네스 산출물'});
  await expect(files.locator('summary')).toBeFocused();
  await expect(files.locator('summary')).toContainText('find');
  await expect(files).toContainText('harness.yaml · 7행');
  await expect(files.locator('[data-file="6"]')).toContainText('누락');
  await expect(files.locator('[data-file="7"]')).toContainText('확인 불가');
  for (const edge of links.slice(5))
    await expect(files.locator('[data-file="'+edge.to+'"]')).toContainText('harness.yaml · '+edge.line+'행');
  await files.getByRole('button',{name:/lint.*검사 지정.*10행/}).click();
  await expect(heading).toHaveText('lint');
  await graph.getByRole('button',{name:'← 이전'}).click();
  await expect(heading).toHaveText('review');
  await graph.getByRole('button',{name:'전체 구조'}).click();
  await expect(nodes.getByRole('button')).toHaveCount(6);
  await expect(nodes.locator('.react-flow__edge')).toHaveCount(4);
  for (const edge of links.slice(0,4))
    await expect(nodes.locator('.react-flow__edge[data-id="'+edge.from+'-'+edge.field+'-'+edge.to+'"] path.react-flow__edge-path')).toHaveAttribute('marker-end',/url/);
  await graph.getByRole('button',{name:'그래프 확대'}).click();
  await expect(graph).toContainText('115%');
  await graph.getByRole('button',{name:'그래프 축소'}).click();
  await page.setViewportSize({width:360,height:740});
  await expect.poll(async () => nodes.evaluate(view => {
    const box = view.getBoundingClientRect();
    const card = view.querySelector('[aria-pressed=true]')!.getBoundingClientRect();
    return card.left >= box.left && card.right <= box.right;
  })).toBe(true);
  const query = graph.getByLabel('선언 항목 검색');
  await query.fill('nothing');
  await expect(graph).toContainText('일치하는 선언 항목이 없습니다');
  await query.fill('차단');
  await query.press('Enter');
  await expect(heading).toHaveText('safe');
  await graph.getByRole('button',{name:'주변 연결'}).click();
  await expect.poll(()=>nodes.evaluate(el=>{
    const view=el.getBoundingClientRect();
    return [...el.querySelectorAll('.hg-node')].every(card=>{
      const box=card.getBoundingClientRect();
      return box.left>=view.left && box.right<=view.right;
    });
  })).toBe(true);
  const active = nodes.locator('button[aria-pressed=true]');
  await active.scrollIntoViewIfNeeded();
  const bounds = (await active.boundingBox())!;
  const touch = await page.context().newCDPSession(page);
  await touch.send('Emulation.setTouchEmulationEnabled',{enabled:true,maxTouchPoints:5});
  const fingers = (d:number)=>[-1,1].map((v,i)=>({
    x:bounds.x+bounds.width/2+v*d, y:bounds.y+45, id:i+1,
  }));
  await touch.send('Input.dispatchTouchEvent',{type:'touchStart',touchPoints:fingers(28)});
  for (const d of [34,42,50]) await touch.send('Input.dispatchTouchEvent',{type:'touchMove',touchPoints:fingers(d)});
  await touch.send('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]});
  await expect.poll(()=>active.evaluate(card=>card.getBoundingClientRect().width)).toBeGreaterThan(bounds.width*1.2);
  await touch.detach();
  await graph.getByRole('button',{name:'다시 정렬'}).click();
  await query.fill('대상의 범위');
  await expect(graph.locator('.hg-results')).toContainText('독립 규칙');
  await query.fill('orphan');
  await query.press('Enter');
  await expect(graph).toContainText('이 항목에 선언된 연결이 없습니다.');
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  await page.getByRole('button',{name:'자동 분석',exact:true}).click();
  await expect(graph).toBeHidden();
  await page.getByRole('button',{name:'구성 요소 6',exact:true}).click();
  await expect(heading).toHaveText('독립 규칙');
  await graph.getByText('상세 보기',{exact:true}).click();
  await expect(graph.getByText('rules/orphan.md',{exact:true})).toBeVisible();
  await expect(graph.getByText(/설명 출처 · 선언 주석/)).toBeVisible();
  expect(requests).toHaveLength(2);
  await page.getByLabel('연결된 프로젝트').selectOption('beta');
  await expect(page.getByText(/입력을 확인하세요.*14행/)).toBeVisible();
  await expect(graph).toHaveCount(0);
  await page.getByLabel('연결된 프로젝트').selectOption('alpha');
  await expect(heading).toHaveText('review');
  valid = false;
  await page.getByRole('button',{name:'다시 읽기'}).click();
  await expect(graph).toHaveCount(0);
  await expect(page.getByRole('region',{name:'선택한 항목의 연결도'})).toContainText('AGENTS.md');
  expect(external).toEqual([]);
});

test('standalone host explains that a Windows picker is required', async ({ page }) => {
  await page.goto('/harness/');
  await expect(page.getByRole('status').filter({hasText:'Windows용'})).toBeVisible();
  await expect(page.locator('#pick-project')).toBeDisabled();
});

test('switch, isolate stale responses, follow evidence and remove without external requests', async ({ page, baseURL }) => {
  const external: string[] = [];
  const projects = [{id:'aaaaaa', names:['Orbit']}, {id:'bbbbbb', names:['Relay']}];
  const report = {
    partial:false,
    nodes:[
      {id:0,root:-1,path:'Codex',kind:'tool',status:'entry'},
      {id:1,root:-1,path:'Claude Code',kind:'tool',status:'entry'},
      {id:2,root:0,path:'AGENTS.md',kind:'instruction',status:'found'},
      {id:3,root:0,path:'scripts/check.ps1',kind:'check',status:'missing'},
      {id:4,root:0,path:'CLAUDE.md',kind:'instruction',status:'found'},
    ],
    edges:[
      {from:0,to:2,line:0,reason:'지침'}, {from:1,to:4,line:0,reason:'지침'},
      {from:2,to:3,line:7,reason:'문서 링크'}, {from:2,to:2,line:8,reason:'순환'},
    ],
  };
  let count = 0;
  let release!: () => void;
  const delay = new Promise<void>(resolve => { release = resolve; });
  await page.route('**/*', async route => {
    const url = new URL(route.request().url());
    if (url.origin !== new URL(baseURL!).origin) {
      external.push(url.origin);
      return route.abort();
    }
    if (url.pathname === '/api/v1/harness') {
      if (route.request().method() === 'POST') {
        projects.push({id:'cccccc',names:['Pocket']});
        return route.fulfill({json:projects.at(-1)});
      }
      return route.fulfill({json:projects});
    }
    if (url.pathname.startsWith('/api/v1/harness/')) {
      if (route.request().method() === 'DELETE') {
        projects.pop();
        return route.fulfill({json:{removed:true}});
      }
      if (url.pathname.endsWith('aaaaaa')) {
        count++;
        if (count === 2) await delay;
        return route.fulfill({json:report});
      }
      return route.fulfill({json:{nodes:report.nodes.slice(0,2), edges:[], partial:false}});
    }
    return route.continue();
  });
  await page.goto('/harness/');
  const map = page.getByRole('region',{name:'선택한 항목의 연결도'});
  await expect(map.getByRole('heading',{name:'check.ps1'})).toBeVisible();
  await expect(page.getByRole('group',{name:'대표 연결 경로'})).toHaveText('Codex→AGENTS.md→check.ps1');
  await map.getByRole('button',{name:/7행/}).press('Enter');
  await expect(map.getByRole('heading',{name:'AGENTS.md'})).toBeFocused();
  await page.getByRole('group',{name:'도구 선택'}).getByRole('button',{name:'Claude Code'}).click();
  await expect(map.getByRole('heading',{name:'CLAUDE.md'})).toBeVisible();
  await expect(page.locator('#project-report')).not.toContainText('check.ps1');
  await page.setViewportSize({width:360,height:760});
  await expect(page.getByLabel('항목 찾기')).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  const select = page.getByLabel('연결된 프로젝트');
  await page.getByText('다시 읽기',{exact:true}).click();
  await expect.poll(() => count).toBe(2);
  await select.selectOption('bbbbbb');
  await expect(page.getByText(/지침이나 스킬을 찾지/)).toBeVisible();
  const late = page.waitForResponse(response => response.url().endsWith('aaaaaa'));
  release();
  await late;
  await expect(page.getByText(/지침이나 스킬을 찾지/)).toBeVisible();
  await page.getByText('＋ 프로젝트 연결').click();
  await expect(select).toHaveValue('cccccc');
  await expect(page.locator('#project-report')).not.toContainText('AGENTS.md');
  await page.getByText('연결 해제',{exact:true}).click();
  await expect(select).toHaveValue('aaaaaa');
  await expect(map.getByRole('heading',{name:'check.ps1'})).toBeVisible();
  expect(external).toEqual([]);
});

test('reports incomplete work, uncertain references and project skill locations separately', async ({page}) => {
  const nodes = [
    {path:'Codex',kind:'tool',status:'entry'},
    {path:'Claude Code',kind:'tool',status:'entry'},
    {path:'skills/check/SKILL.md',kind:'skill',status:'found',skill_location:'참조 원본'},
    {path:'.agents/skills/check/SKILL.md',kind:'skill',status:'found',skill_location:'Codex 설치 위치'},
    {path:'rules.md',kind:'scope',status:'ambiguous'},
    {path:'example.md',kind:'scope',status:'review'},
    {path:'docs/log.md',kind:'document',status:'found',incomplete:true},
  ].map((item,id) => ({id,root:id < 2 ? -1 : 0,...item}));
  const edges = nodes.slice(2).map(n => ({from:0,to:n.id,reason:'경로 표기',line:n.id}));
  await page.route('**/api/v1/harness', route => route.fulfill({json:[{id:'example',names:['Demo']}]}));
  await page.route('**/api/v1/harness/example', route => route.fulfill({
    json:{nodes,edges,partial:true,unprocessed:1,reasons:['연결 1,600개']},
  }));
  await page.goto('/harness/');
  const report = page.locator('#project-report');
  await expect(report).toContainText('연결 1,600개 · 연결 분석 미완료 1개 (대기 문서 1개 포함)');
  await expect(report).toContainText('누락 0');
  const map = page.getByRole('region',{name:'선택한 항목의 연결도'});
  await expect(map).toContainText('참조 원본');
  await expect(map).toContainText('같은 이름의 설치 파일 · .agents/skills/check/SKILL.md');
  await expect(map).toContainText('세션 적용 미확인');
  await page.getByRole('button',{name:'확인 필요 2'}).click();
  await expect(map).toContainText('후보 여러 개');
  await expect(page.getByRole('searchbox',{name:'항목 찾기'})).toHaveValue('확인 필요');
  await page.getByRole('button',{name:/경로 불명확.*example/}).click();
  await expect(map).toContainText('예시나 설치 예정 경로');
});

test('walks declared conditions without executing anything and separates outputs on every entry path',async({page})=>{
  const items = [
    {kind:'agent',id:'codex'},{kind:'instruction',path:'AGENTS.md'},
    {kind:'agent',id:'claude-code'},{kind:'check',id:'review',path:'test.ps1'},
    {kind:'specification',id:'demo',path:'docs/spec.md'},{kind:'plan',path:'docs/plan.md'},
  ].map((item,index)=>({...item,index,line:index+1,status:index===5?'missing':'present'}));
  const links = [{from:0,to:1,field:'instructions',line:2},{from:4,to:5,field:'plan',line:6},
    {from:4,to:3,field:'checks',line:7}];
  const step = {id:'start',title:'시작',summary:'승인 확인',description:'범위를 확인해요.',line:4,
    refs:[{index:1,line:12}],options:[]};
  const testStep = {...step,id:'check',title:'변경 검사',branch:{when:'실패',title:'수정',description:'수정 후 재검사',resume:'start'},
    options:[{label:'낮음',description:'선택 검사',check:3},{label:'높음',description:'전체 검사',check:3}]};
  const routes = [{id:'app',agent:'codex',title:'구현',focus:'check',steps:[step,testStep]},
    {id:'audit',agent:'claude-code',title:'검토',focus:'check',steps:[{...testStep,
      branch:{when:'실패',title:'오류 보고',description:'수정 없이 종료'}}]}];
  let reads=0;
  await page.route('**/api/v1/harness', r=>r.fulfill({json:[{id:'demo',names:['App']}]}));
  await page.route('**/api/v1/harness/demo',r=>{
    expect(r.request().method()).toBe('GET');
    return r.fulfill({json:{partial:false,nodes:[],edges:[],unprocessed:0,
      convention:{status:'valid',selected:0,candidates:[0],items,links},
      comparison:{files:[{state:'declared',declaration:5}],relations:[{state:'declared',declaration:1}]},
      workflow:++reads===1?{status:'valid',routes}:{status:'invalid',error:{message:'잘못된 참조',line:13}}}});
  });
  await page.goto('/harness/');
  const flow=page.getByRole('region',{name:'하네스 워크플로우'});
  const graph=page.getByRole('region',{name:'하네스 선언 그래프'});
  const files=page.getByRole('region',{name:'하네스 산출물'});
  await expect(flow.locator('h2')).toHaveText('변경 검사');
  await expect(graph).toBeHidden();
  await flow.getByRole('button',{name:'높음'}).press('Enter');
  await expect(flow).toContainText('전체 검사');
  await flow.locator('summary').click();
  await expect(flow).toContainText('지정한 12행');
  await flow.getByRole('button',{name:/실패.*수정/}).click();
  await flow.getByRole('button',{name:/복귀.*시작/}).click();
  await expect(flow.locator('h2')).toHaveText('시작');
  await flow.getByLabel('요청 유형').selectOption('audit');
  await flow.getByRole('button',{name:/실패.*오류 보고/}).click();
  await expect(flow).toContainText('수정 없이 종료');
  await expect(flow.getByRole('button',{name:/복귀/})).toHaveCount(0);
  await page.setViewportSize({width:360,height:740});
  await expect.poll(()=>page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  await flow.getByRole('button',{name:/변경 검사/}).click();
  await flow.getByRole('button',{name:'검사 파일 보기 →'}).click();
  await expect(graph.locator('h2')).toHaveText('review');
  await page.getByRole('button',{name:'구조 비교'}).click();
  await page.getByRole('button',{name:'파일 1'}).click();
  await page.getByRole('button',{name:/선언.*계획.*6행/}).click();
  await expect(files.locator('summary')).toBeFocused();
  await expect(files.locator('[data-file="5"]')).toContainText('누락');
  await files.getByLabel('산출물 검색').fill('missing');
  await expect(files.locator('summary')).toHaveCount(1);
  await files.getByLabel('산출물 검색').fill('nothing');
  await expect(files).toContainText('일치하는 산출물이 없습니다');
  expect(reads).toBe(1);
  await page.getByRole('button',{name:'다시 읽기'}).click();
  await expect(graph).toBeVisible();
  await page.getByRole('button',{name:/워크플로우.*확인 필요/}).click();
  await expect(flow).toContainText('잘못된 참조');
  await expect(flow.getByLabel('요청 유형')).toHaveCount(0);
});
