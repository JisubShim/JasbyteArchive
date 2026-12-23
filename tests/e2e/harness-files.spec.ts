import {test,expect} from '../fixture';

test('opens linked Markdown without YAML, keeps duplicate skill paths and protects unsaved edits', async ({page})=>{
  const files=['AGENTS.md','.claude/rules/workflow.md','.claude/skills/test/SKILL.md','.agents/skills/test/SKILL.md'];
  const documents=files.map((path,i)=>({key:String(i),root:0,path,kind:['instruction','rule','skill','skill'][i]}));
  const nodes=[{kind:'tool',path:'Codex',id:0,root:-1,status:'entry'},
    ...documents.map((file,i)=>({...file,id:i+1,status:'found'}))];
  const edges=[{from:0,to:1,line:0,reason:'지침'},{from:1,to:2,line:4,reason:'문서 링크'}];
  let source='## 절차\n\n1. **설계** 확인\n2. `test` 실행\n\n![외부](https://remote.invalid/img)\n<script>alert(1)</script>';
  const external:string[]=[];
  page.on('request',request=>{if(request.url().includes('remote.invalid')) external.push(request.url());});
  let writes=0;
  await page.route('**/api/v1/harness**',async route=>{
    const request=route.request();
    const path=new URL(request.url()).pathname;
    if (path.endsWith('/harness')) return route.fulfill({json:[{id:'a',names:['Demo']},{id:'b',names:['Second']}]});
    if (path.endsWith('/a')) return route.fulfill({json:{nodes,edges,partial:false,documents,convention:{status:'absent',candidates:[]}}});
    if (path.endsWith('/b')) return route.fulfill({json:{nodes:[],edges:[],partial:false,documents:[]}});
    if (request.method()==='PUT') {
      expect(path).toMatch(/documents\/1$/);
      expect(request.postDataJSON().revision).toBe('one');
      writes++;
      if (writes===1) return route.fulfill({status:409,json:{error:{code:'DOCUMENT_CHANGED',message:'다른 곳에서 수정한 파일입니다.'}}});
      source=request.postDataJSON().body;
      return route.fulfill({json:{saved:true}});
    }
    expect(request.method()).toBe('POST');
    return route.fulfill({json:{body:path.endsWith('/1')?source:'[절차](.claude/rules/workflow.md)',revision:'one'}});
  });
  await page.goto('/harness/');
  const workspace=page.getByRole('region',{name:'하네스 파일 연결도'});
  const tree=workspace.locator('.hf-tree');
  await expect(tree.locator('strong',{hasText:'SKILL.md'})).toHaveCount(2);
  await expect(tree).toContainText('.agents/skills/test');
  await expect(tree).toContainText('.claude/skills/test');
  await tree.getByRole('button',{name:/AGENTS.md/}).press('Enter');
  await workspace.locator('article').getByRole('button',{name:'workflow.md'}).press('Enter');
  await expect(workspace.locator('.hf-steps button')).toHaveCount(2);
  await workspace.getByRole('button',{name:/1. 설계/}).click();
  await expect(workspace.locator('.markdown li').first()).toBeFocused();
  await expect(workspace.locator('img,script')).toHaveCount(0);
  await expect(workspace).toContainText('스킬 이름 일치 2');
  await workspace.getByRole('button',{name:'편집',exact:true}).click();
  const input=page.getByLabel('Markdown 원문');
  await input.fill('수정');
  await input.press('Control+a');
  await input.press('Control+b');
  await expect(input).toHaveValue('**수정**');
  await expect(page.locator('#project')).toBeDisabled();
  await expect(page.locator('#refresh-project')).toBeDisabled();
  await input.press('Control+s');
  await expect(workspace).toContainText('다른 곳에서 수정');
  await expect(input).toHaveValue('**수정**');
  await workspace.getByRole('button',{name:'미리보기'}).click();
  await expect(workspace.locator('article strong')).toHaveText('수정');
  await workspace.getByRole('button',{name:'원본 저장'}).click();
  await expect(workspace).toContainText('프로젝트 원본에 저장');
  expect(writes).toBe(2);
  expect(external).toEqual([]);
  await page.setViewportSize({width:360,height:740});
  await expect(workspace.locator('article strong')).toHaveText('수정');
  await workspace.getByRole('button',{name:'편집',exact:true}).click();
  await expect(input).toHaveValue(source);
  expect(await page.evaluate(()=>document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  await workspace.getByRole('button',{name:'취소',exact:true}).click();
  await page.locator('#project').selectOption('b');
  await expect(workspace).toHaveCount(0);
  await expect(page.locator('#project-report')).not.toContainText('수정');
});
