import { api, button, byId, el, failure } from './api';
import { categories, meta, noteLink, states, types, type Summary } from './notes';

export interface Page {
  items: Summary[]; total: number; limit: number; page: number;
}

export function cards(root: HTMLElement, items: Summary[], empty: string) {
  root.replaceChildren();
  if (!items.length) root.append(el('p', empty, 'muted empty'));
  for (const item of items) {
    const entry = el('div', '', 'entry');
    entry.append(noteLink(item.id, item.title), meta(item));
    if (item.excerpt) entry.append(el('p', item.excerpt));
    root.append(entry);
  }
}

export function options(select: HTMLSelectElement, values: string[], labels: Record<string,string> = {}) {
  for (const value of values) select.add(new Option(labels[value] ?? value, value));
}

export function pager(root: HTMLElement, data: Page, go: (page:number) => void) {
  const {page, limit, total} = data;
  if (total <= limit && page === 1) return;
  const controls = el('div', '', 'row');
  const prev = button('이전', () => go(page - 1));
  const next = button('다음', () => go(page + 1));
  prev.disabled = page <= 1;
  next.disabled = page * limit >= total;
  controls.append(prev, page + ' / ' + Math.ceil(total/limit), next);
  root.append(controls);
}

export function browse() {
  const form = byId<HTMLFormElement>('filters');
  const root = byId('results');
  options(byId('category'), categories);
  options(byId('status'), Object.keys(states), states);
  options(byId('type'), types);
  if (location.search === '?status=inbox') byId<HTMLSelectElement>('status').value = 'inbox';

  let version = 0;
  let controller: AbortController | undefined;
  async function show(page = 1) {
    const order = ++version;
    controller?.abort();
    controller = new AbortController();
    const query = new URLSearchParams({ page:String(page) });
    for (const [key,value] of new FormData(form)) {
      if (String(value).trim()) query.set(key, String(value).trim());
    }
    const search = query.get('q');
    const only = form.dataset.search === 'only';
    byId<HTMLSelectElement>('sort').hidden = !!search || only;
    if (search) query.delete('sort');
    if (!search && only) { root.textContent = '검색어를 입력하세요.'; return; }
    if (search && [...search].length > 200) { root.textContent = '검색어는 200자까지 입력하세요.'; return; }
    root.textContent = '불러오는 중…';
    try {
      const result = await api<Page>((search ? '/search?' : '/documents?') + query, {
        signal: AbortSignal.any([controller.signal, AbortSignal.timeout(15000)]),
      });
      if (order !== version) return;
      cards(root, result.items, '일치하는 문서가 없습니다. 필터를 초기화해 보세요.');
      root.prepend(el('p', '문서 ' + result.total + '개', 'muted'));
      pager(root, result, show);
    } catch (error) {
      if (order === version) failure(root, error, () => show(page));
    }
  }
  const input = byId<HTMLInputElement>('query');
  if (form.dataset.search === 'only') input.focus();
  input.oninput = () => {
    version++;
    controller?.abort();
    if (!input.value.trim()) show();
    else root.textContent = 'Enter 키를 눌러 검색하세요.';
  };
  form.onsubmit = event => { event.preventDefault(); show(); };
  form.onchange = event => { if (event.target instanceof HTMLSelectElement) show(); };
  form.onreset = () => queueMicrotask(() => show());
  show();
}
