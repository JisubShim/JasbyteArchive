import { api, button, byId, el, failure, load, RequestError } from './api';
import { draftUrl, match, sourceLabel, type Content, type Draft } from './blog';
import { detail } from './notes';
import { insertText } from './formatBar';

export function startDraft() {
  const error = byId('draft-error');
  const id = new URLSearchParams(location.search).get('id');
  if (!id) { error.textContent = '원고 ID가 없습니다.'; return; }
  load(error, async root => {
    const draft = await api<Draft>(draftUrl(id));
    root.replaceChildren();
    edit(draft);
  });
}

function edit(draft:Draft) {
  const form = byId<HTMLFormElement>('editor');
  const fields = byId<HTMLFieldSetElement>('draft-fields');
  const save = byId<HTMLButtonElement>('save');
  const state = byId('save-state');
  const error = byId('draft-error');
  const field = (id:string) => byId<HTMLInputElement>(id);
  const title = field('title'), summary = field('summary'), tags = field('tags');
  const project = field('project'), slug = field('slug');
  const body = byId<HTMLTextAreaElement>('body');
  const source = byId<HTMLSelectElement>('source-list');
  const original = byId<HTMLTextAreaElement>('original');
  const insert = byId<HTMLButtonElement>('insert');
  const info = byId('source-info');
  const path = draftUrl(draft.id);
  let sources = draft.content.sources.slice();
  let baseline = '';
  let saving = false;

  function read():Content {
    return {title:title.value, summary:summary.value, tags:tags.value.split(',').map(t => t.trim()).filter(Boolean),
      project:project.value, slug:slug.value, body:body.value, sources};
  }

  function changed() {
    const dirty = JSON.stringify(read()) !== baseline;
    if (dirty) form.dataset.dirty = 'true';
    else delete form.dataset.dirty;
    state.textContent = dirty ? '미저장' : '저장됨';
  }
  form.oninput = changed;
  window.addEventListener('beforeunload', event => {
    if (saving || form.dataset.dirty) {
      event.preventDefault();
    }
  });

  let requestId = 0;
  async function showSource() {
    const ticket = ++requestId;
    const selected = sources[source.selectedIndex];
    original.value = '';
    insert.disabled = true;
    info.textContent = '출처 불러오는 중…';
    try {
      const {note} = await detail(selected.id);
      if (ticket !== requestId) return;
      if (note.status === 'archived') { info.textContent = '보관된 기록입니다.'; return; }
      original.value = note.body;
      info.textContent = '원문에서 필요한 부분을 선택하세요. 출처 정보는 비공개입니다.';
      insert.disabled = false;
    } catch (e) {
      if (ticket === requestId) failure(info,e,showSource);
    }
  }

  function drawSources() {
    ++requestId;
    source.replaceChildren(...draft.source_states.map(s =>
      new Option((s.title || '열 수 없는 출처') + ' · ' + sourceLabel[s.state], s.id)));
    byId('source-count').textContent = sources.length + '개';
    if (byId<HTMLDetailsElement>('sources').open) void showSource();
  }
  byId('sources').ontoggle = () => {
    if (byId<HTMLDetailsElement>('sources').open) void showSource();
  };
  source.onchange = showSource;
  insert.onclick = () => {
    const text = original.value.slice(original.selectionStart, original.selectionEnd);
    if (!text) { info.textContent = '먼저 원문의 일부를 선택하세요.'; return; }
    body.focus();
    insertText(body,text);
  };

  function apply(saved:Draft) {
    draft = saved;
    const value = draft.content;
    title.value = value.title;
    summary.value = value.summary;
    tags.value = value.tags.join(', ');
    project.value = value.project;
    slug.value = value.slug;
    body.value = value.body;
    sources = value.sources.slice();
    drawSources();
    baseline = JSON.stringify(read());
    changed();
    error.replaceChildren();
  }

  function compare(latest:Draft) {
    const panes = el('div','','comparison');
    for (const [name, value] of [['내 입력', read()], ['최신 저장본', latest.content]] as const) {
      const pane = el('section','','panel');
      pane.append(el('h2',name),el('pre',JSON.stringify(value,null,2)));
      panes.append(pane);
    }
    const actions = el('div','','row');
    actions.append(button('내 입력 다시 적용', () => {
      draft = latest;
      baseline = JSON.stringify(latest.content);
      changed();
      error.replaceChildren(el('p','다시 저장하면 내 입력으로 최신 원고를 바꿉니다.'));
    }), button('최신 저장본 사용', () => {
      if (confirm('내 입력을 버리고 최신 저장본을 불러올까요?')) apply(latest);
    }));
    error.replaceChildren(el('p','원고가 다른 창에서 변경됐습니다. 두 버전을 비교하세요.','error'),panes,actions);
    error.scrollIntoView({block:'center'});
  }

  form.onsubmit = async event => {
    event.preventDefault();
    if (saving) return;
    const content = read();
    saving = fields.disabled = save.disabled = true;
    state.textContent = '저장 중…';
    error.replaceChildren();
    try {
      const saved = await api<Draft>(path,{method:'PUT', headers:match(draft.revision),body:JSON.stringify(content)});
      apply(saved);
    } catch (e) {
      state.textContent = '저장 실패';
      if (e instanceof RequestError && e.code === 'REVISION_CONFLICT') {
        try { compare(await api<Draft>(path)); }
        catch (retryError) { failure(error,retryError); }
      } else failure(error,e);
    } finally { saving = fields.disabled = save.disabled = false; }
  };
  apply(draft);
  fields.disabled = save.disabled = false;
}
