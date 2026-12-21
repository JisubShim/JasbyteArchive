import { test, expect } from '@playwright/test';

test('quick capture retains input on failure and never replays an uncertain or dirty save', async ({ page }) => {
  let calls = 0;
  await page.route('**/api/v1/documents', async route => {
    calls++;
    expect(route.request().postDataJSON()).toEqual({ body:'한 줄' });
    if (calls === 1) return route.fulfill({ status:403, json:{error:{code:'FORBIDDEN', message:'세션'}} });
    if (calls === 2) return route.abort();
    await route.fulfill({ status:201, json:{id:'saved', index_state:'dirty'} });
  });
  await page.goto('/notes/edit/?mode=quick');
  const body = page.getByLabel('본문', {exact:true});
  const save = page.getByRole('button',{name:'저장',exact:true});
  await expect(body).toBeFocused();
  await body.fill('   ');
  await save.click();
  await expect(page.locator('#message')).toContainText('본문을 입력');
  await body.fill('한 줄');
  await save.click();
  await expect(page.locator('#message')).toContainText('세션');
  await save.click();
  await expect(page.locator('#message')).toContainText('저장 여부');
  await expect(body).toHaveValue('한 줄');
  await save.click();
  await expect(page.locator('#message')).toContainText('재색인');
  await expect(save).toBeDisabled();
  expect(calls).toBe(3);
});
