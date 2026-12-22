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
  await page.getByRole('button',{name:'링크',exact:true}).click();
  await expect(body).toHaveValue('[링크 제목](https://)');
  await expect(page.locator('#editor')).toHaveAttribute('data-dirty','true');
  await page.keyboard.insertText('사용법');
  await expect(body).toHaveValue('[사용법](https://)');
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

test('live Markdown remains local and the narrow view keeps the same input', async ({page,baseURL}) => {
  const external: string[] = [];
  await page.route('**/*', route => {
    const url = new URL(route.request().url());
    if (url.origin === baseURL) return route.continue();
    external.push(url.origin);
    return route.abort();
  });
  await page.setViewportSize({width:1360,height:850});
  await page.goto('/notes/edit/?mode=quick');
  const body = page.locator('#body');
  const preview = page.locator('#render');
  await expect(body).toBeFocused();
  await body.fill('## 첫 제목');
  await expect(preview.locator('h2')).toHaveText('첫 제목');
  const input = '## 수정한 제목\n\n~~~\n<code>\n~~~\n\n![x](https://example.invalid/a) ![x](data:image/png;base64,AA) ![x](../jasbyte-images/other.png) ![x](../jasbyte-images/../../bad.png)\n\n<img src="https://example.invalid/b"> [x](javascript:alert(1))';
  await body.fill(input);
  await expect(preview.locator('h2')).toHaveText('수정한 제목');
  await expect(preview.locator('code')).toHaveText('<code>');
  await expect(preview.locator('a,img,script')).toHaveCount(0);
  expect((await body.boundingBox())!.x).toBeLessThan((await preview.boundingBox())!.x);
  await page.setViewportSize({width:360,height:740});
  await expect(preview).toBeHidden();
  await page.locator('#title').fill('기록 제목');
  await page.locator('#expand').click();
  await page.locator('#category').selectOption('Ideas');
  await page.getByRole('button',{name:'미리보기',exact:true}).click();
  await expect(body).toBeHidden();
  await expect(preview.locator('h2')).toHaveText('수정한 제목');
  await page.getByRole('button',{name:'작성',exact:true}).click();
  await expect(body).toHaveValue(input);
  await expect(body).toBeFocused();
  await expect(page.locator('#title')).toHaveValue('기록 제목');
  await expect(page.locator('#category')).toHaveValue('Ideas');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  expect(external).toEqual([]);
});

test('pasted image survives undo, save retry, reload and editing without sending removed images', async ({page}) => {
  const uploads: string[] = [];
  let writes = 0;
  await page.route('**/api/v1/images/*', route => {
    if (route.request().method() !== 'PUT') return route.continue();
    uploads.push(route.request().url());
    if (uploads.length === 1) return route.fulfill({
      status:503, json:{error:{code:'STORAGE_UNAVAILABLE',message:'저장 공간 확인'}},
    });
    return route.continue();
  });
  page.on('request', req => {
    if (req.method() === 'POST' && req.url().endsWith('/documents')) writes++;
    if (req.method() === 'PUT' && req.url().includes('/documents/')) writes++;
  });
  await page.goto('/notes/edit/?mode=quick');
  const body = page.getByLabel('본문', {exact:true});
  const paste = (type: string, saveImmediately = false) => body.evaluate(async (node: HTMLTextAreaElement, {type, saveImmediately}) => {
    const clipboardData = new DataTransfer();
    clipboardData.setData('text/plain', '일반 텍스트');
    if (type === 'image/png') {
      const canvas = document.createElement('canvas');
      canvas.width = 72;
      canvas.height = 40;
      canvas.getContext('2d')!.fillRect(0, 0, 72, 40);
      const blob = await new Promise<Blob>(resolve => canvas.toBlob(b => resolve(b!)));
      clipboardData.items.add(new File([blob], 'synthetic.png', {type}));
    } else if (type !== 'text/plain') {
      clipboardData.items.add(new File(['<svg/>'], 'invalid.svg', {type}));
    }
    const allowed = node.dispatchEvent(new ClipboardEvent('paste', {clipboardData, bubbles:true, cancelable:true}));
    if (saveImmediately) {
      node.form!.requestSubmit();
      node.form!.requestSubmit();
      node.dispatchEvent(new KeyboardEvent('keydown',{code:'KeyS',ctrlKey:true,bubbles:true}));
    }
    return allowed;
  }, {type, saveImmediately});
  await body.fill('앞선택뒤');
  await body.evaluate((node: HTMLTextAreaElement) => node.setSelectionRange(1, 3));
  expect(await paste('text/plain')).toBe(true);
  expect(await paste('image/svg+xml')).toBe(false);
  await expect(page.locator('#image-status')).toContainText('PNG');
  await expect(body).toHaveValue('앞선택뒤');
  const image = page.locator('.markdown img');
  expect(await paste('image/png')).toBe(false);
  await expect(image).toHaveJSProperty('naturalWidth', 72);
  await expect(body).toHaveValue(/^앞!\[이미지\]\(\.\.\/jasbyte-images\/[0-9a-f-]{36}\.png\)뒤$/);
  await body.press('Control+z');
  await expect(body).toHaveValue('앞선택뒤');
  await expect(image).toHaveCount(0);
  await body.fill('이미지 검증\n\n');
  await body.press('Control+End');
  await paste('image/png');
  await expect(image).toHaveJSProperty('naturalWidth', 72);
  const markdown = await body.inputValue();
  expect(uploads).toEqual([]);
  await body.press('Control+s');
  await expect(page.locator('#message')).toContainText('이미지를 저장하지 못했습니다');
  await expect(body).toHaveValue(markdown);
  expect(writes).toBe(0);
  await page.locator('#save').click();
  await expect(page).toHaveURL(/\/notes\/view\//);
  await expect(image).toHaveJSProperty('naturalWidth', 72);
  expect(uploads).toHaveLength(2);
  expect(uploads[0]).toEqual(uploads[1]);
  expect(writes).toBe(1);
  await page.reload();
  await expect(image).toHaveJSProperty('naturalWidth', 72);
  await page.getByRole('link',{name:'편집',exact:true}).click();
  await expect(body).toHaveValue(markdown);
  await expect(image).toHaveJSProperty('naturalWidth', 72);
  await body.press('Control+End');
  await paste('image/png', true);
  await expect(page).toHaveURL(/\/notes\/view\//);
  await expect(image.nth(1)).toHaveJSProperty('naturalWidth', 72);
  expect(uploads).toHaveLength(3);
  expect(writes).toBe(2);
});

test('save remains reachable below related results and folding keeps the selection and undo history', async ({page}) => {
  await page.route('**/api/v1/search?*', route => route.fulfill({json:{
    total:5, page:1, limit:5, items:Array.from({length:5}, (_, i) => ({
      id:String(i), title:'관련 기록 ' + i, category:'Projects', excerpt:'합성 문서',
    })),
  }}));
  await page.setViewportSize({width:1366,height:768});
  await page.goto('/notes/edit/?mode=quick');
  const body = page.locator('#body');
  const toggle = page.locator('#expand');
  const lines = '이벤트 구독을 해제한다.\n'.repeat(100);
  await body.fill(lines);
  await body.press('Control+End');
  await page.keyboard.insertText('선택');
  await body.press('Shift+Home');
  const position = () => body.evaluate((node:HTMLTextAreaElement) =>
    [node.selectionStart, node.selectionEnd, node.scrollTop]);
  const before = await position();
  expect(before[2]).toBeGreaterThan(0);
  await toggle.click();
  await page.locator('#category').selectOption('Ideas');
  // Verify the previous body edit before the search field adds its own native undo step.
  await toggle.click();
  await expect(body).toBeFocused();
  expect(await position()).toEqual(before);
  await body.press('Control+z');
  await expect(body).toHaveValue(lines);
  await page.keyboard.insertText('선택');
  await body.press('Shift+Home');
  const selection = await position();
  await toggle.click();
  await page.getByLabel('관련 문서 제목').fill('기록');
  await page.getByRole('button',{name:'문서 찾기'}).click();
  const last = page.getByText('관련 기록 4');
  await last.scrollIntoViewIfNeeded();
  await expect(last).toBeInViewport();
  for (const id of ['save','cancel','save-state']) {
    await expect(page.locator('#' + id)).toBeInViewport({ratio:1});
  }
  await toggle.click();
  await expect(toggle).toHaveAttribute('aria-expanded','false');
  await expect(body).toBeFocused();
  expect(await position()).toEqual(selection);
  await page.keyboard.insertText('교체');
  await body.press('Control+z');
  await expect(body).toHaveValue(lines + '선택');
  await toggle.click();
  await expect(page.locator('#category')).toHaveValue('Ideas');
  await expect(last).toBeVisible();
});
