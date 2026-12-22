import { api, button, byId, el, failure, instanceKey, link, RequestError } from './api';
import { choices, getTree } from './organization';
import { organizationActions } from './noteOrganization';
import { categories, meta, noteLink, states, types, typeLabels, type Summary } from './notes';
import { excerptText, highlight } from './searchText';
import { showRecent } from './recent';
import { listHistory, restoreRow, type Position } from './listHistory';

export interface Page {
  items: Summary[]; total: number; limit: number; page: number;
}

interface SearchResults {
  query: string;
  selectTag: (tag:string) => void;
  changed: (item:Summary,index:number) => void;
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
    if (search && item.organization) entry.append(organizationActions(item,()=>search.changed(item,items.indexOf(item))));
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
  if (location.pathname==='/notes/' && location.search==='?recent=true') {
    form.hidden=true;
    showRecent(root);
    return;
  }
  const category = byId<HTMLSelectElement>('category');
  const status = byId<HTMLSelectElement>('status');
  const type = byId<HTMLSelectElement>('type');
  options(category, categories);
  options(status, Object.keys(states), states);
  options(type, types, typeLabels);
  const input = byId<HTMLInputElement>('query');
  const tag = byId<HTMLInputElement>('tag');
  const sort = byId<HTMLSelectElement>('sort');
  const searchPage = form.dataset.search === 'only';
  const folder = byId<HTMLSelectElement>('folder-filter');
  const favorite = byId<HTMLInputElement>('star-filter');
  const nested = byId<HTMLInputElement>('nested-filter');
  const notice = byId('list-notice');
  let visits = listHistory('');
  let currentPage = 1;

  async function fillFolders(value:string, refresh = false) {
    try {
      const tree = await getTree(refresh);
      choices(folder,tree,'전체 폴더');
      folder.add(new Option('폴더 없음','none'));
      if (value && !Array.from(folder.options).some(option=>option.value===value))
        folder.add(new Option('사라진 폴더',value));
      folder.disabled = favorite.disabled = false;
    } catch {
      folder.replaceChildren(new Option('폴더 확인 불가',value));
      folder.disabled = favorite.disabled = true;
      notice.replaceChildren(el('span','정리 정보를 불러올 수 없어요. 일반 검색은 사용할 수 있어요. ','error'),
        button('다시 확인',()=>void fillFolders(folder.value,true).then(()=>show())));
    }
    folder.value = value;
  }
  root.tabIndex = -1;

  let controller: AbortController | undefined;
  async function show(page = 1, position?: Position, corrected = false): Promise<void> {
    controller?.abort();
    currentPage = page;
    nested.disabled = folder.disabled || !folder.value || folder.value==='none';
    if (nested.disabled) nested.checked=false;
    if (!folder.disabled) notice.replaceChildren();
    const filters = {
      folder:folder.value, favorite:favorite.checked?'true':'', include_descendants:nested.checked?'true':'',
      q:input.value.trim(), tag:tag.value.trim(), category:category.value,
      status:status.value, type:type.value, sort:sort.value,
    };
    const query = new URLSearchParams();
    for (const [key, value] of Object.entries(filters)) {
      if (key !== 'sort' && value) query.set(key, value);
    }
    const heading = document.querySelector('main h1');
    if (!searchPage && heading) {
      const scope = filters.folder && /^(none|[a-f0-9-]{36})$/i.test(filters.folder) ? '?folder='+filters.folder :
        filters.favorite ? '?favorite=true' : filters.status==='inbox' ? '?status=inbox' : '';
      if (scope !== location.search) {
        history.replaceState(history.state, '', location.pathname + scope);
        window.dispatchEvent(new Event('organization-refresh'));
      }
      heading.textContent = filters.folder ? folder.selectedOptions[0].text :
        filters.favorite ? '즐겨찾기' : filters.status==='inbox' ? '미정리' : '전체 기록';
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
      if (result.items.some(item=>item.organization)) {
        const current = await getTree().catch(()=>undefined);
        if (result.items.some(item=>item.organization && item.organization.revision!==current?.revision)) {
          await fillFolders(folder.value,true);
          window.dispatchEvent(new Event('organization-refresh'));
        }
        if (signal.aborted) return;
      }
      const last = Math.max(1, Math.ceil(result.total / result.limit));
      if (page > last && !corrected) {
        const fallback = position && !searchPage && filters.status==='inbox'
          ? {...position,index:result.limit-1} : position;
        return show(last, fallback, true);
      }
      const empty = '일치하는 문서가 없습니다. '+(filters.favorite?'전체 기록에서 별표를 눌러 추가하세요.':
        filters.folder?'전체 기록에서 폴더로 이동하거나 조건을 해제하세요.':'필터를 초기화해 보세요.');
      cards(root, result.items, empty, {
        changed(item,index) {
          const anchor = root.querySelectorAll('.note-link')[index];
          if (anchor && !signal.aborted) void show(page,{id:item.id,index,top:anchor.getBoundingClientRect().top});
        },
        query:search,
        selectTag(value) {
          tag.value = value;
          tag.focus();
          show();
        },
      });
      if (!result.total && filters.status==='inbox' && !searchPage) {
        const all=el('a','전체 기록 보기','textlink');
        all.href='/notes/';
        root.append(all);
      }
      root.prepend(el('p', '문서 ' + result.total + '개', 'muted'));
      pager(root, result, show);

      const links = root.querySelectorAll<HTMLAnchorElement>('.note-link');
      window.addEventListener('archive-open-detail',event=>{
        const origin=(event as CustomEvent<HTMLElement>).detail;
        const rows=Array.from(links);
        const focused=rows.findIndex(a=>a.closest('.entry')?.contains(origin));
        const index=focused>=0 ? focused : rows.findIndex(a=>a.getBoundingClientRect().bottom>0);
        if (index<0 || signal.aborted) return;
        visits.save({filters,page,position:{id:result.items[index].id,index,top:rows[index].getBoundingClientRect().top}});
      },{signal});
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
      if (signal.aborted) return;
      if (filters.folder && error instanceof RequestError && error.status===404) {
        root.replaceChildren(el('p','선택한 폴더가 사라졌어요.'),link('전체 기록으로','/notes/','textlink'));
      } else failure(root, error, () => show(page, position));
    }
  }

  window.addEventListener('organization-updated',async()=>{
    await fillFolders(folder.value);
    void show(currentPage);
  });
  let composing = false;
  form.addEventListener('compositionstart', () => { composing = true; });
  form.addEventListener('compositionend', () => { composing = false; });
  form.oninput = event => {
    const field = event.target;
    if (!(field instanceof HTMLInputElement) || field.type==='checkbox') return;
    controller?.abort();
    if (!composing && !field.value.trim()) show();
    else root.textContent = 'Enter 키를 눌러 검색하세요.';
  };
  form.onsubmit = event => { event.preventDefault(); if (!composing) show(); };
  form.onchange = event => { if (event.target instanceof HTMLSelectElement || event.target===nested || event.target===favorite) show(); };
  form.onreset = event => {
    // Native reset still exposes the old values in a microtask. Apply defaults before querying.
    event.preventDefault();
    controller?.abort();
    visits.clear();
    if (location.search) history.replaceState(history.state, '', location.pathname);
    window.dispatchEvent(new Event('organization-refresh'));
    void restore({reset:true});
  };
  let restoring = 0;
  async function restore({reset = false} = {}) {
    const turn = ++restoring;
    if (!reset) root.textContent = '목록 준비 중…';
    const params = new URLSearchParams(location.search);
    if (!reset) {
      try { visits = listHistory(await instanceKey()); }
      catch { visits = listHistory(''); }
    }
    if (turn!==restoring) return;
    const visit = reset ? undefined : visits.read();
    if (reset) {
      folder.value='';
    } else {
      await fillFolders(visit?.filters.folder ?? params.get('folder') ?? '');
      if (turn!==restoring) return;
    }
    favorite.checked = (visit?.filters.favorite ?? params.get('favorite'))==='true';
    nested.checked = visit?.filters.include_descendants==='true';
    input.value = visit?.filters.q ?? '';
    tag.value = visit?.filters.tag ?? '';
    category.value = visit?.filters.category ?? '';
    type.value = visit?.filters.type ?? '';
    status.value = visit?.filters.status ?? (location.search === '?status=inbox' ? 'inbox' : '');
    sort.value = visit?.filters.sort ?? 'updated_at';
    byId<HTMLFieldSetElement>('filter-fields').disabled = false;
    if (input.dataset.focusRequested || (searchPage && !visit?.position)) input.focus();
    delete input.dataset.focusRequested;
    show(visit?.page, visit?.position);
  }
  window.addEventListener('archive-instance-changed',()=>{
    restoring++;
    controller?.abort();
    input.value=tag.value='';
    root.replaceChildren(button('서버가 바뀌었어요. 새로고침',()=>location.reload()));
  });
  window.addEventListener('pagehide', () => {
    restoring++;
    controller?.abort();
    root.replaceChildren();
  });
  window.addEventListener('pageshow', event => {
    if (event.persisted) restore();
  });
  restore();
}
