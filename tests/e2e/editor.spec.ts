import { expect, test } from '@playwright/test';

test('format at selection, undo, ignore IME and save the Markdown once', async ({page}) => {
  const posts: string[] = [];
  await page.route('**/api/v1/documents', route => {
    posts.push(route.request().postDataJSON().body);
    return route.fulfill({ status:422, json:{error:{code:'INVALID_INPUT',message:'저장 확인'}} });
  });
  await page.goto('/notes/edit/?mode=quick');
  const body = page.getByLabel('본문', {exact:true});
  await expect(body).toBeFocused();
  await body.fill('한글 문장');
  await body.evaluate((node: HTMLTextAreaElement) => node.setSelectionRange(0, 2));
  await page.getByRole('button',{name:'굵게',exact:true}).click();
  await expect(body).toHaveValue('**한글** 문장');
  await expect(body).toBeFocused();
  await expect(page.locator('#editor')).toHaveAttribute('data-dirty','true');
  await body.press('Control+z');
  await expect(body).toHaveValue('한글 문장');
  await body.press('Control+a');
  await body.press('Control+i');
  await expect(body).toHaveValue('*한글 문장*');
  await body.dispatchEvent('keydown',{code:'KeyB',ctrlKey:true,isComposing:true});
  await body.dispatchEvent('keydown',{code:'KeyS',ctrlKey:true,isComposing:true});
  await expect(body).toHaveValue('*한글 문장*');
  await body.press('Control+s');
  await expect(page.locator('#message')).toHaveText('저장 확인');
  await expect(body).toHaveValue('*한글 문장*');
  expect(posts).toEqual(['*한글 문장*']);
});
