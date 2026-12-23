import {test,expect} from '../fixture';

test('enables MCP explicitly and keeps its project visible when browsing another', async ({page})=>{
  let id = '';
  const projects=[{id:'a',names:['Example']},{id:'b',names:['Next']}];
  await page.route('**/api/v1/harness',route=>route.fulfill({json:projects}));
  await page.route('**/api/v1/harness/*',route=>route.fulfill({json:{
    nodes:[],edges:[],documents:[],partial:false,convention:{status:'absent',candidates:[]},
  }}));
  await page.route('**/api/v1/mcp**',route=>{
    const req=route.request();
    if (req.method()==='POST') id=req.url().split('/').pop()!;
    if (req.method()==='DELETE') id='';
    return route.fulfill({json:{active:!!id,id,until:'2030-01-01T12:00:00Z'}});
  });
  await page.goto('/harness/');
  const panel=page.locator('#mcp-panel');
  await expect(panel).toContainText('조회 꺼짐');
  await panel.locator('summary').first().click();
  await panel.getByRole('button',{name:/30분/}).click();
  await expect(panel).toContainText('켜짐 · Example');
  await page.locator('#project').selectOption('b');
  await expect(panel.getByRole('button',{name:/변경/})).toBeVisible();
  expect(id).toBe('a');
  await panel.getByRole('button',{name:/변경/}).click();
  await expect(panel).toContainText('켜짐 · Next');
  await panel.getByRole('button',{name:'조회 끄기'}).click();
  await expect(panel).toContainText('조회 꺼짐');
  expect(id).toBe('');
});
