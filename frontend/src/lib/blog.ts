import { api, button, el, failure, link, load, RequestError } from './api';
import { historyUrl, label, type Summary } from './publications';
import type { Note } from './notes';

export interface Source { id:string; revision:string }
export interface State { id:string; state:string; title?:string; revision?:string }
export interface Asset { id:string; hash:string; alt:string }
export interface Content {
  images:Asset[]; cover?:string;
  title:string; summary:string; project:string; slug:string; tags:string[]; sources:Source[]; body:string;
}
export interface Draft { id:string; revision:string; content:Content; source_states:State[] }
interface Candidates { items:State[]; revision:string }
interface Row { id:string; title:string; updated_at:string; sources:State[] }

export const draftUrl = (id:string) => '/blog/drafts/' + encodeURIComponent(id);
export const match = (revision:string) => ({'If-Match':'"' + revision + '"'});
const candidates = '/blog/candidates';
const editUrl = (id:string) => '/blog/edit/?id=' + id;
export const sourceLabel: Record<string,string> = {
  active:'확인됨', changed:'내용 변경', missing:'삭제 또는 누락', archived:'보관됨',
  invalid:'중복 또는 손상', reindex:'재색인 필요',
};

async function select(id:string, selected:boolean, revision:string) {
  return api<Candidates>(candidates + '/' + id, {
    method:'PUT', headers:match(revision), body:JSON.stringify({selected}),
  });
}

export function candidateToggle(note:Note) {
  const host = el('div');
  load(host, async root => {
    let list = await api<Candidates>(candidates);
    function draw() {
      const marked = list.items.some(item => item.id === note.id);
      const toggle = button(marked ? '글감 해제' : '글감으로 표시', async () => {
        toggle.disabled = true;
        try {
          list = await select(note.id, !marked, list.revision);
          draw();
        } catch (error) {
          failure(root, error, () => root.replaceWith(candidateToggle(note)));
        }
      });
      toggle.disabled = !marked && (note.status === 'archived' || note.index_state === 'dirty');
      toggle.setAttribute('aria-pressed', String(marked));
      root.replaceChildren(toggle);
    }
    draw();
  });
  return host;
}

export function showDrafts(root:HTMLElement) {
  load(root, async box => {
    const rows = await api<Row[]>('/blog/drafts');
    box.replaceChildren();
    if (!rows.length) box.append(el('p','글감을 선택해 첫 원고를 시작하세요.','muted'));
    for (const row of rows) {
      const entry = el('div','','entry');
      const check = row.sources.some(s => s.state !== 'active') ? ' · 출처 확인 필요' : '';
      entry.append(link(row.title.trim() || '제목 없는 원고', editUrl(row.id), 'note-link'),
        el('small', new Date(row.updated_at).toLocaleString('ko-KR') + ' · 출처 ' + row.sources.length + '개' + check));
      const status = el('div');
      status.dataset.draft = row.id;
      entry.append(status);
      box.append(entry);
    }
    if (rows.length) {
      const state = el('div');
      box.append(state);
      await load(state, async message=>{
        const {items} = await api<{items:Summary[]}>('/blog/publications');
        message.replaceChildren();
        for (const status of box.querySelectorAll<HTMLElement>('[data-draft]')) {
          const item = items.find(x=>x.draft_id === status.dataset.draft);
          status.replaceChildren(item ? link(label(item),historyUrl(item.id),'textlink') : el('small','미게시'));
        }
      });
    }
  });
}

export function showCandidates(root:HTMLElement) {
  load(root, async box => {
    let list = await api<Candidates>(candidates);
    const selected = new Map<string,Source>();
    const message = el('div');
    const rows = el('div');
    const fields = el('fieldset','','stack');
    fields.append(rows);
    const create = button('원고 만들기', async () => {
      const sources = [...selected.values()];
      const id = creationId ??= crypto.randomUUID();
      fields.disabled = true;
      message.textContent = '원고 생성 중…';
      try {
        await api('/blog/drafts', {method:'POST', body:JSON.stringify({id,sources})});
        location.assign(editUrl(id));
      } catch (error) {
        try {
          const draft = await api<Draft>(draftUrl(id));
          if (draft.content.sources.length === sources.length &&
              sources.every((s,i) => s.id === draft.content.sources[i].id && s.revision === draft.content.sources[i].revision)) {
            location.assign(editUrl(id));
            return;
          }
        } catch { /* Keep the same creation ID for the next attempt. */ }
        fields.disabled = false;
        const conflict = error instanceof RequestError && error.status === 409;
        failure(message,error, conflict ? () => showCandidates(root) : () => create.click());
      }
    }, 'primary');
    let creationId:string | undefined;
    function refresh() {
      creationId = undefined;
      message.replaceChildren();
      create.disabled = !selected.size || selected.size > 20;
      create.textContent = '원고 만들기 (' + selected.size + '/20)';
    }
    function draw() {
      rows.replaceChildren();
      if (!list.items.length) rows.append(el('p','기록 상세에서 ‘글감으로 표시’를 눌러 모아 보세요.','muted'));
      for (const item of list.items) {
        const line = el('div','','entry');
        const label = el('label','','row');
        const check = el('input');
        check.type = 'checkbox';
        check.disabled = item.state !== 'active';
        check.checked = selected.has(item.id);
        check.onchange = () => {
          if (check.checked && item.revision) selected.set(item.id, {id:item.id,revision:item.revision});
          else selected.delete(item.id);
          refresh();
        };
        label.append(check, item.title || '열 수 없는 기록');
        if (check.disabled) label.append(el('small', sourceLabel[item.state], 'error'));
        const remove = button('글감 해제', async () => {
          fields.disabled = true;
          try {
            list = await select(item.id,false,list.revision);
            selected.delete(item.id);
            message.textContent = '';
            draw();
          } catch (error) { failure(message,error, () => showCandidates(root)); }
          finally { fields.disabled = false; }
        },'textlink');
        const controls = el('div','','row between');
        controls.append(label,remove);
        line.append(controls);
        rows.append(line);
      }
      refresh();
    }
    fields.append(create);
    draw();
    box.replaceChildren(fields,message);
  });
}
