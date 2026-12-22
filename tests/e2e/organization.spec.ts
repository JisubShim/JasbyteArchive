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
