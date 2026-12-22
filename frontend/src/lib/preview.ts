import { byId } from './api';
import { markdown, type MarkdownOptions } from './markdown';

export function bindPreview(body: HTMLTextAreaElement, pendingImage?: (id: string) => string | undefined, options:MarkdownOptions = {}, signal?:AbortSignal) {
  const workspace = byId('workspace');
  const source = byId('source');
  const preview = byId('preview');
  const render = byId('render');
  const buttons = workspace.querySelectorAll<HTMLButtonElement>('[data-mode]');
  const narrow = matchMedia('(max-width: 1023px)');
  let timer = 0;

  function syncScroll() {
    if (workspace.dataset.view !== 'split') return;
    const distance = body.scrollHeight - body.clientHeight;
    if (distance > 0) render.scrollTop = body.scrollTop / distance * (render.scrollHeight - render.clientHeight);
  }

  function refresh() {
    clearTimeout(timer);
    if (preview.hidden) return;
    markdown(render, body.value, { pendingImage, ...options });
    syncScroll();
  }

  function show(mode: string) {
    workspace.dataset.view = mode;
    source.hidden = mode === 'preview';
    preview.hidden = mode === 'write';
    for (const button of buttons) {
      button.hidden = narrow.matches && button.dataset.mode === 'split';
      button.setAttribute('aria-pressed', String(button.dataset.mode === mode));
    }
    refresh();
  }

  function defaultView() {
    show(narrow.matches || body.form?.hasAttribute('data-compact') ? 'write' : 'split');
  }
  for (const button of buttons) {
    button.onclick = () => {
      show(button.dataset.mode!);
      if (!source.hidden) body.focus({preventScroll:true});
    };
  }
  narrow.addEventListener('change', defaultView, {signal});
  signal?.addEventListener('abort',()=>clearTimeout(timer));
  body.addEventListener('scroll', syncScroll);
  body.addEventListener('input', () => {
    clearTimeout(timer);
    if (!preview.hidden) timer = window.setTimeout(refresh, 150);
  });
  defaultView();
  return { refresh, defaultView, show };
}
