import { button, el } from './api';

export function codeBlock(pre: HTMLPreElement, source: string, language = '') {
  const block = el('div', '', 'code-block');
  const bar = el('div', '', 'code-bar');
  const csharp = /^(?:cs|csharp|c#)(?:\s|$)/i.test(language.trim());
  const status = el('span');
  status.setAttribute('role', 'status');
  const copy = button('복사', async () => {
    copy.disabled = true;
    status.textContent = '';
    try {
      await navigator.clipboard.writeText(source);
      status.textContent = '복사됨';
    } catch {
      status.textContent = '복사할 수 없습니다. 코드를 직접 선택해 주세요.';
    } finally {
      copy.disabled = false;
    }
  });
  bar.append(el('span', csharp ? 'C#' : '코드'), status, copy);
  block.append(bar, pre);
  const code = pre.querySelector('code');
  if (csharp && code) {
    void import('./csharp').then(module => module.highlight(code, source)).catch(() => {
      // Plain text is already visible. A failed optional module must not affect copy.
      code.dataset.highlight = 'unavailable';
    });
  }
  return block;
}
