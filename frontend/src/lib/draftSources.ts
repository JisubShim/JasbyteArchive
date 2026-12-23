import { api, byId, button, el, failure, request, reindexLink } from './api';
import { sourceLabel, type Draft, type State, type Source } from './blog';
import { detail } from './notes';
import { marked } from 'marked';
import { savedLayout, type Layout } from './noteImageLayout';

export function draftSources(changed:()=>void, insert:(text:string)=>void, attach:(sourceId:string,blob:Blob,layout?:Layout)=>void,
  preparing:(busy:boolean)=>void) {
  const panel = byId<HTMLDetailsElement>('sources');
  const select = byId<HTMLSelectElement>('source-list');
  const original = byId<HTMLTextAreaElement>('original');
  const info = byId('source-info');
  const copies = byId('source-images');
  const paste = byId<HTMLButtonElement>('insert');
  const add = byId<HTMLSelectElement>('source-add');
  const remove = byId<HTMLButtonElement>('source-remove');
  let sources:Source[] = [];
  let states:State[] = [];
  let ticket = 0;

  async function choices() {
    add.replaceChildren(new Option('글감에서 출처 추가',''));
    try {
      const list = await api<{items:State[]}>('/blog/candidates');
      for (const s of list.items) {
        if (!s.revision || s.state !== 'active' || sources.some(ref => ref.id === s.id)) continue;
        const option = new Option(s.title,s.id);
        option.dataset.revision = s.revision;
        add.append(option);
      }
      add.disabled = add.length === 1 || sources.length >= 20;
    } catch (error) { failure(byId('source-error'),error,choices); }
  }

  function draw(index = 0) {
    select.replaceChildren(...states.map(s =>
      new Option((s.title || '열 수 없는 출처') + ' · ' + sourceLabel[s.state], s.id)));
    select.selectedIndex = index;
    remove.disabled = sources.length < 2;
    byId('source-count').textContent = sources.length + '개' +
      (states.some(s => s.state !== 'active') ? ' · 확인 필요' : '');
  }

  function showImages(text:string, current:number) {
    const seen = new Set<string>();
    marked.walkTokens(marked.lexer(text),token=>{
      if (token.type !== 'image') return;
      const id = /^\.\.\/jasbyte-images\/([a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12})\.png$/.exec(token.href)?.[1];
      if (!id) return;
      const layout = savedLayout(token.title);
      const label = layout ? (layout.center ? '가운데' : '기본') + ' · ' + layout.width : '';
      if (seen.has(id+label)) return;
      seen.add(id+label);
      const thumbnail = el('img');
      thumbnail.src = '/api/v1/images/' + id;
      thumbnail.alt = token.text || '출처 이미지';
      const copy = button('사본 넣기', async () => {
        preparing(true);
        copy.disabled = true;
        try {
          const blob = await (await request('/images/' + id)).blob();
          if (ticket === current) attach(id,blob,layout);
        } catch (error) { failure(info,error); }
        finally { copy.disabled = false; preparing(false); }
      });
      const row = el('div','','row');
      row.append(thumbnail);
      if (label) row.append(el('small',label));
      row.append(copy);
      copies.append(row);
    });
  }

  async function show() {
    const current = ++ticket;
    const index = select.selectedIndex;
    const selected = sources[index];
    original.value = '';
    copies.replaceChildren();
    paste.disabled = true;
    info.textContent = '출처 불러오는 중…';
    try {
      const {note,etag} = await detail(selected.id);
      if (ticket !== current) return;
      if (note.status === 'archived') { info.textContent = '보관을 해제하거나 출처를 교체하세요.'; return; }
      original.value = note.body;
      paste.disabled = false;
      showImages(note.body,current);
      info.textContent = '원문에서 필요한 부분을 선택하세요. 출처 정보는 비공개입니다.';
      if (note.index_state === 'dirty' || states[index].state === 'reindex') {
        info.replaceChildren(reindexLink(), ' 재색인 후 원고를 다시 여세요.');
      } else if (selected.revision !== etag.slice(1,-1)) {
        info.replaceChildren('출처 내용이 변경됐습니다. 현재 원문을 읽고 확인하세요. ',
          button('출처 확인', () => {
            sources[index] = {id:selected.id, revision:etag.slice(1,-1)};
            states[index] = {id:selected.id, title:note.title, state:'active'};
            draw(index);
            info.textContent = '확인한 출처 버전은 원고 저장 시 반영됩니다.';
            changed();
          }));
      }
    } catch (error) {
      if (ticket === current) {
        failure(info,error,show);
        info.append(' 출처를 복구하거나 다른 글감을 추가하고 교체하세요.');
      }
    }
  }

  function refresh(index:number) {
    draw(index);
    if (panel.open) { void choices(); void show(); }
    else ++ticket;
  }
  panel.ontoggle = () => { if (panel.open) refresh(select.selectedIndex); };
  select.onchange = show;
  add.onchange = () => {
    const option = add.selectedOptions[0];
    if (!option?.dataset.revision || sources.length >= 20 || sources.some(s => s.id === option.value)) return;
    sources.push({id:option.value, revision:option.dataset.revision});
    states.push({id:option.value, state:'active', title:option.text});
    refresh(sources.length - 1);
    changed();
  };
  remove.onclick = () => {
    if (sources.length < 2) return;
    sources.splice(select.selectedIndex,1);
    states.splice(select.selectedIndex,1);
    refresh(0);
    changed();
  };
  paste.onclick = () => {
    const text = original.value.slice(original.selectionStart,original.selectionEnd);
    if (!text) { info.textContent = '먼저 원문의 일부를 선택하세요.'; return; }
    insert(text);
  };
  return {
    reset(draft:Draft) {
      sources = draft.content.sources.slice();
      states = draft.source_states.slice();
      refresh(0);
    },
    read: () => sources,
  };
}
