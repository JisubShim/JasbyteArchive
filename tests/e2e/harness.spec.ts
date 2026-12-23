import { test, expect } from '../fixture';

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
