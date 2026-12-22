import { api, reindexLink, button, byId, el, failure, RequestError } from './api';
import { categories, detail, meta, noteLink, states, types, type Note } from './notes';

import { bindClipboardImages } from './clipboardImages';
import { bindFormatting } from './formatBar';
import { picker } from './related';
import { options } from './list';
import { bindTags } from './tags';
import { bindPreview } from './preview';

export function editor() {
  const form = byId<HTMLFormElement>('editor');
  const fields = byId<HTMLFieldSetElement>('fields');
  const title = byId<HTMLInputElement>('title');
  const body = byId<HTMLTextAreaElement>('body');
  const message = byId('message');

  const save = byId<HTMLButtonElement>('save');
  const state = byId('save-state');
  const cancel = byId<HTMLAnchorElement>('cancel');

  bindFormatting(form, body);
  form.oninput = () => {
    form.dataset.dirty = 'true';
    state.textContent = '미저장';
  };
  window.addEventListener('beforeunload', event => {
    if (form.dataset.dirty) { event.preventDefault(); }
  });
  const params = new URLSearchParams(location.search);
  const id = params.get('id');
  const quick = !id && params.get('mode') === 'quick';
  const archiving = params.get('mode') === 'archive';
  const heading = byId('heading');
  const props = byId('properties');
  const expand = byId('expand');
  const images = bindClipboardImages(body);
  const preview = bindPreview(body, images.preview);
  const category = byId<HTMLSelectElement>('category');
  const type = byId<HTMLSelectElement>('type');
  const status = byId<HTMLSelectElement>('status');
  const ai = byId<HTMLSelectElement>('ai');
  let tags: ReturnType<typeof bindTags>;
  options(category, categories);
  options(type, types);
  options(status, Object.keys(states), states);
  let original: { title:string; body:string } | undefined;
  let connections: () => string[];
  let current: Awaited<ReturnType<typeof detail>> | undefined;

  function setExpanded(open: boolean) {
    props.hidden = !open;
    expand.setAttribute('aria-expanded', String(open));
    expand.textContent = open ? '상세 설정 접기' : '상세 설정';
  }

  expand.onclick = () => {
    if (props.hidden) {
      setExpanded(true);
      expand.scrollIntoView({block:'start'});
      category.focus({preventScroll:true});
      return;
    }
    const target = byId('source').hidden ? byId('render') : body;
    const top = target.scrollTop;
    setExpanded(false);
    target.focus({preventScroll:true});
    target.scrollTop = top;
    target.scrollIntoView({block:'nearest'});
  };
  status.oninvalid = () => setExpanded(true);

  async function start() {
    setExpanded(!quick);
    if (!quick) heading.textContent = id ? '문서 편집' : '새 문서';
    if (id) {
      message.textContent = '불러오는 중…';
      try { current = await detail(id); }
      catch (error) { state.textContent = '조회 실패'; failure(message, error, start); return; }
      const { note } = current;
      title.value = note.title;
      title.required = true;
      title.placeholder = '제목을 입력하세요';
      body.value = note.body;
      category.value = note.category;
      type.value = note.type;
      status.value = note.status;
      ai.value = note.ai_policy;
      byId('file-hint').textContent = '제목을 바꿔도 기존 파일명은 유지됩니다.';
      // HTML controls normalize line endings. Preserve untouched source fields verbatim.
      original = { title:title.value, body:body.value };
      cancel.href = '/notes/view/?id=' + note.id;
      message.textContent = '';
      if (archiving) {
        if (note.status === 'archived') {
          heading.textContent = '보관 해제';
          status.remove(status.length - 1);
          status.selectedIndex = -1;
          status.required = true;
          message.textContent = '보관 해제 후 사용할 상태를 선택하세요.';
        } else {
          heading.textContent = '문서 보관';
          status.value = 'archived';
          message.textContent = '저장하면 기본 목록과 검색에서 제외됩니다.';
        }
      }
    }
    const policy = byId('ai-summary');
    function showPolicy() {
      policy.textContent = ai.value === 'allow_external' ? '외부 전송 허용' : '외부 전송 금지';
    }
    ai.onchange = showPolicy;
    showPolicy();
    tags = bindTags(current?.note.tags ?? [], () => setExpanded(true));
    preview.refresh();
    connections = picker(byId('related'), current?.note);
    fields.disabled = save.disabled = false;
    state.textContent = id ? '저장됨' : '작성 중';
    (quick ? body : archiving ? status : title).focus();
  }
  start();

  async function compare() {
    const panel = el('div', '', 'panel stack');
    message.append(panel);
    panel.append(el('h2', '최신 원본과 비교'), '내 입력을 복사한 뒤 최신 버전에서 편집하세요.');
    try {
      const latest = await detail(id!);
      const note = latest.note;
      const comparison = el('div', '', 'comparison');
      const text = (label: string, title: string, body: string) => {
        const column = el('div', '', 'stack');
        column.append(el('h3', label), el('strong', title), el('pre', body));
        return column;
      };
      comparison.append(text('내 입력', title.value, body.value), text('최신 원본', note.title, note.body));
      const properties = meta(note);
      properties.append(note.type, note.ai_policy === 'local_only' ? '외부 전송 금지' : '외부 전송 허용');
      const links = note.related_documents.map(target => target.title ?? '이용할 수 없는 문서');
      panel.append(comparison, el('h3','최신 원본 속성'), properties,
        el('p', links.length ? '관련 문서 · ' + links.join(', ') : '관련 문서 없음', 'muted'),
        button('최신 버전에서 다시 편집', () => {
          if (!confirm('현재 입력을 버리고 최신 버전을 불러올까요?')) return;
          delete form.dataset.dirty;
          location.replace('/notes/edit/?id=' + latest.note.id);
        }));
    } catch {
      panel.append('원본을 열 수 없습니다. 입력을 복사하고 재색인 후 다시 확인하세요.');
    }
    panel.scrollIntoView({block:'start'});
  }

  form.onsubmit = async event => {
    event.preventDefault();
    if (fields.disabled || images.deferSave()) return;
    if (quick && !body.value.trim()) {
      preview.defaultView();
      message.replaceChildren(el('p','본문을 입력하세요.', 'error'));
      body.focus();
      message.scrollIntoView({block:'nearest'});
      return;
    }
    if (!tags.commit()) return;
    const saved = current?.note;
    const properties = {
      category:category.value, type:type.value, status:status.value, ai_policy:ai.value,
      tags:tags.values, related_ids:connections(),
    };
    const useDefaults = quick && properties.category === 'Inbox' && properties.type === 'knowledge' &&
      properties.status === 'inbox' && properties.ai_policy === 'local_only' &&
      properties.tags.length === 0 && properties.related_ids.length === 0;
    const input = {
      body: saved && body.value === original?.body ? saved.body : body.value,
      title: saved && title.value === original?.title ? saved.title : title.value.trim() || undefined,
      ...useDefaults ? {} : properties,
    };
    fields.disabled = save.disabled = cancel.inert = true;
    state.textContent = '저장 중…';
    message.replaceChildren();
    try {
      await images.save(input.body);
      const result = await api<Note>(current ? '/documents/' + current.note.id : '/documents', {
        method: current ? 'PUT' : 'POST',
        headers: current ? { 'If-Match':current.etag } : {}, body: JSON.stringify(input),
      });
      delete form.dataset.dirty;
      state.textContent = '저장됨';
      cancel.inert = false;
      if (result.index_state === 'dirty') {
        message.replaceChildren(el('p','저장되었습니다. 검색하려면 재색인이 필요합니다.'),
          noteLink(result.id, '저장한 문서 열기'), reindexLink());
      } else location.replace('/notes/view/?id=' + result.id);
    } catch (error) {
      fields.disabled = save.disabled = cancel.inert = false;
      state.textContent = '저장 실패';
      failure(message, error);
      message.scrollIntoView({block:'nearest'});
      if (id && error instanceof RequestError && [404,409].includes(error.status)) await compare();
    }
  };
}
