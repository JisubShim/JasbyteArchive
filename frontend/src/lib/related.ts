import { api, button, el, failure } from './api';
import { pager, type Page } from './list';
import { noteLink, type Note } from './notes';

type Related = Note['related_documents'][number];

function label(target: Related) {
  return target.title ? target.title + (target.state === 'archived' ? ' (보관)' : '') : '이용할 수 없는 문서';
}

export function relatedSection(note: Note) {
  const area = el('section', '', 'panel stack');
  area.append(el('h2', '관련 문서'));
  for (const target of note.related_documents) {
    area.append(target.title ? noteLink(target.id, label(target)) : el('span', label(target), 'muted'));
  }
  if (!note.related_documents.length) area.append(el('p','연결한 문서가 없습니다.', 'muted'));
  return area;
}

export function findTitles(q:string, page:number, signal?:AbortSignal) {
  const query = new URLSearchParams({q,scope:'title',limit:'5',page:String(page)});
  return api<Page>('/search?'+query, signal ? {signal} : {});
}

export function picker(root: HTMLElement, note?: Note) {
  const selected = new Map((note?.related_documents ?? []).map(target => [target.id, target]));
  const chosen = el('div', '', 'stack');
  const hint = el('small');
  hint.setAttribute('role','status');
  const controls = el('div', '', 'row');
  const input = el('input');
  const results = el('div', '', 'stack');
  input.placeholder = '제목으로 찾기';
  input.setAttribute('aria-label', '관련 문서 제목');
  results.setAttribute('aria-live', 'polite');
  let version = 0;
  const reset = () => {
    version++;
    results.replaceChildren();
  };
  const draw = () => {
    chosen.replaceChildren();
    for (const [id, target] of selected) {
      const row = el('div', '', 'row between');
      row.append(label(target), button('해제', () => {
        selected.delete(id);
        const body = document.querySelector<HTMLTextAreaElement>('#body');
        hint.textContent = body?.value.includes('](#jasbyte-note-'+id+')')
          ? '직접 연결을 해제했어요. 본문에 남은 링크는 따로 삭제할 수 있어요.' : '';
        changed();
      }));
      chosen.append(row);
    }
  };
  const changed = () => {
    reset();
    draw();
    root.dispatchEvent(new Event('input', { bubbles:true }));
  };
  async function find(page = 1) {
    const order = ++version;
    const q = input.value.trim();
    if (!q) { results.textContent = '제목을 입력하세요.'; return; }
    results.textContent = '찾는 중…';
    try {
      const data = await findTitles(q,page);
      if (order !== version) return;
      results.textContent = data.total ? '' : '일치하는 제목이 없습니다.';
      for (const item of data.items) {
        const row = el('div', '', 'stack entry');
        const add = button('연결', () => {
          hint.textContent = '';
          selected.set(item.id, { id:item.id, state:'available', title:item.title });
          changed();
          input.value = '';
          input.focus();
        });
        add.disabled = item.id === note?.id || selected.has(item.id);
        row.append(el('strong', item.title), item.category, el('p', item.excerpt), add);
        results.append(row);
      }
      pager(results, data, find);
    } catch (error) {
      if (order === version) failure(results, error, () => find(page));
    }
  }
  input.oninput = reset;
  input.onkeydown = event => {
    if (event.key === 'Enter' && !event.isComposing) { event.preventDefault(); find(); }
  };
  controls.append(input, button('문서 찾기', () => find()));
  root.append(el('h3', '관련 문서'), chosen, hint, controls, results);
  draw();
  return () => Array.from(selected.keys());
}
