import { api, button, byId, el, failure } from './api';
import { categories, meta, noteLink, states, types, type Summary } from './notes';
import { excerptText, highlight } from './searchText';
import { listHistory, restoreRow, type Position } from './listHistory';

export interface Page {
  items: Summary[]; total: number; limit: number; page: number;
}

interface SearchResults {
  query: string;
  selectTag: (tag:string) => void;
}

export function cards(root: HTMLElement, items: Summary[], empty: string, search?: SearchResults) {
  root.replaceChildren();
  if (!items.length) root.append(el('p', empty, 'muted empty'));
  for (const item of items) {
    const entry = el('div', '', 'entry');
    const link = noteLink(item.id, item.title);
    if (search) {
      link.dataset.id = item.id;
      link.setAttribute('aria-label', item.title);
      highlight(link, search.query);
    }
    entry.append(link, meta(item, search?.selectTag));
    if (item.excerpt) {
      const excerpt = el('p', excerptText(item.title, item.excerpt));
      if (search) highlight(excerpt, search.query);
      entry.append(excerpt);
    }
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
  const category = byId<HTMLSelectElement>('category');
  const status = byId<HTMLSelectElement>('status');
  const type = byId<HTMLSelectElement>('type');
  options(category, categories);
  options(status, Object.keys(states), states);
  options(type, types);
  const input = byId<HTMLInputElement>('query');
  const tag = byId<HTMLInputElement>('tag');
  const sort = byId<HTMLSelectElement>('sort');
  const searchPage = form.dataset.search === 'only';
  const visits = listHistory();
  root.tabIndex = -1;

  let controller: AbortController | undefined;
  async function show(page = 1, position?: Position, corrected = false): Promise<void> {
    controller?.abort();
    const filters = {
      q:input.value.trim(), tag:tag.value.trim(), category:category.value,
      status:status.value, type:type.value, sort:sort.value,
    };
    const query = new URLSearchParams();
    for (const [key, value] of Object.entries(filters)) {
      if (key !== 'sort' && value) query.set(key, value);
    }
    const scope = new URLSearchParams(location.search);
    for (const key of ['folder','favorite']) {
      if (scope.has(key)) query.set(key,scope.get(key)!);
    }
    const search = filters.q;
    const hasFilters = query.size > 0;
    sort.hidden = !!search || (searchPage && !hasFilters);
    if (searchPage && !hasFilters) {
      visits.clear();
      root.textContent = '검색어나 필터를 입력하세요.';
      return;
    }
    if (search && [...search].length > 200) {
      root.textContent = '검색어는 200자까지 입력하세요.';
      return;
    }
    if ([...filters.tag].length > 40) {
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
      const last = Math.max(1, Math.ceil(result.total / result.limit));
      if (page > last && !corrected) return show(last, position, true);
      cards(root, result.items, '일치하는 문서가 없습니다. 필터를 초기화해 보세요.', {
        query:search,
        selectTag(value) {
          tag.value = value;
          tag.focus();
          show();
        },
      });
      root.prepend(el('p', '문서 ' + result.total + '개', 'muted'));
      pager(root, result, show);

      const links = root.querySelectorAll<HTMLAnchorElement>('.note-link');
      links.forEach((link, index) => {
        link.addEventListener('click', () => {
          visits.save({ filters, page, position:{
            id:result.items[index].id, index, top:link.getBoundingClientRect().top,
          } });
        });
      });
      if (position) restoreRow(root, position);
      if (position || page > 1 || hasFilters || filters.sort !== 'updated_at') visits.save({ filters, page, position });
      else visits.clear();
    } catch (error) {
      if (!signal.aborted) failure(root, error, () => show(page, position));
    }
  }

  window.addEventListener('organization-updated',()=>void show());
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
  form.onreset = event => {
    // Native reset still exposes the old values in a microtask. Apply defaults before querying.
    event.preventDefault();
    visits.clear();
    if (location.search) history.replaceState(history.state, '', location.pathname);
    restore({reset:true});
  };
  function restore({reset = false} = {}) {
    const visit = reset ? undefined : visits.read();
    input.value = visit?.filters.q ?? '';
    tag.value = visit?.filters.tag ?? '';
    category.value = visit?.filters.category ?? '';
    type.value = visit?.filters.type ?? '';
    status.value = visit?.filters.status ?? (location.search === '?status=inbox' ? 'inbox' : '');
    sort.value = visit?.filters.sort ?? 'updated_at';
    byId<HTMLFieldSetElement>('filter-fields').disabled = false;
    if (searchPage && !visit?.position) input.focus();
    show(visit?.page, visit?.position);
  }
  window.addEventListener('pagehide', () => {
    controller?.abort();
    root.replaceChildren();
  });
  window.addEventListener('pageshow', event => {
    if (event.persisted) restore();
  });
  restore();
}
