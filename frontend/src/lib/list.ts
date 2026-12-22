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
  const input = byId<HTMLInputElement>('query');
  const tag = byId<HTMLInputElement>('tag');
  const sort = byId<HTMLSelectElement>('sort');
  const searchPage = form.dataset.search === 'only';
  if (location.search === '?status=inbox') byId<HTMLSelectElement>('status').value = 'inbox';

  let controller: AbortController | undefined;
  async function show(page = 1) {
    controller?.abort();
    const query = new URLSearchParams();
    for (const [key, value] of new FormData(form)) {
      if (key !== 'sort' && String(value).trim()) query.set(key, String(value).trim());
    }
    const search = query.get('q');
    sort.hidden = !!search || (searchPage && !query.size);
    if (searchPage && !query.size) {
      root.textContent = '검색어나 필터를 입력하세요.';
      return;
    }
    if (search && [...search].length > 200) {
      root.textContent = '검색어는 200자까지 입력하세요.';
      return;
    }
    if ([...tag.value.trim()].length > 40) {
      root.textContent = '태그는 40자까지 입력하세요.';
      return;
    }
    if (!search) query.set('sort', sort.value);
    query.set('page', String(page));

    controller = new AbortController();
    const { signal } = controller;
    root.textContent = '불러오는 중…';
    try {
      const result = await api<Page>((search ? '/search?' : '/documents?') + query, {
        signal: AbortSignal.any([signal, AbortSignal.timeout(15000)]),
      });
      if (signal.aborted) return;
      cards(root, result.items, '일치하는 문서가 없습니다. 필터를 초기화해 보세요.');
      root.prepend(el('p', '문서 ' + result.total + '개', 'muted'));
      pager(root, result, show);
    } catch (error) {
      if (!signal.aborted) failure(root, error, () => show(page));
    }
  }

  let composing = false;
  form.addEventListener('compositionstart', () => { composing = true; });
  form.addEventListener('compositionend', () => { composing = false; });
  form.oninput = event => {
    const field = event.target;
    if (!(field instanceof HTMLInputElement)) return;
    controller?.abort();
    if (!composing && !field.value.trim()) show();
    else root.textContent = 'Enter 키를 눌러 검색하세요.';
  };
  form.onsubmit = event => { event.preventDefault(); if (!composing) show(); };
  form.onchange = event => { if (event.target instanceof HTMLSelectElement) show(); };
  form.onreset = () => {
    if (location.search === '?status=inbox') history.replaceState(history.state, '', location.pathname);
    queueMicrotask(() => show());
  };
  if (searchPage) input.focus();
  show();
}
