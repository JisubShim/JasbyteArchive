import { api, reindexLink, button, byId, el, failure, RequestError } from './api';
import { categories, typeLabels, detail, meta, noteLink, states, types, type Note } from './notes';

import { bindClipboardImages } from './clipboardImages';
import { bindImageImport } from './imageImport';
import { bindFormatting } from './formatBar';
import { picker } from './related';
import { options } from './list';
import { bindTags } from './tags';
import { bindWikiPicker } from './wikiPicker';
import { bindRecordTools } from './recordTools';
import { bindPreview } from './preview';

import { afterSave } from './recent';

export function editor(onHomeSave?:()=>void) {
  const lifetime = new AbortController();
  const {signal} = lifetime;
  const form = byId<HTMLFormElement>('editor');
  const fields = byId<HTMLFieldSetElement>('fields');
  const title = byId<HTMLInputElement>('title');
  const body = byId<HTMLTextAreaElement>('body');
  const message = byId('message');

  const save = byId<HTMLButtonElement>('save');
  const state = byId('save-state');
  const cancel = byId<HTMLAnchorElement>('cancel');

  const pristine = onHomeSave ? form.cloneNode(true) as HTMLFormElement : null;
  bindFormatting(form, body, signal);
  window.addEventListener('beforeunload', event => {
    if (form.dataset.dirty || cancel.inert) event.preventDefault();
  },{signal});
  const params = new URLSearchParams(onHomeSave ? '' : location.search);
  const id = params.get('id');
  let attempt = id ? undefined : crypto.randomUUID();
  const quick = !!onHomeSave || (!id && params.get('mode') === 'quick');
  const archiving = params.get('mode') === 'archive';
  const heading = byId('heading');
  const props = byId('properties');
  const expand = byId('expand');
  const images = bindClipboardImages(body, preparing => {
    if (preparing && form.hasAttribute('data-compact')) openEditor();
    cancel.inert = preparing;
    refreshState();
  }, undefined, signal);
  const preview = bindPreview(body, images.preview, {}, signal);
  const dismissPicker = bindWikiPicker(body, id, signal);
  const category = byId<HTMLSelectElement>('category');
  const type = byId<HTMLSelectElement>('type');
  const status = byId<HTMLSelectElement>('status');
  const ai = byId<HTMLSelectElement>('ai');
  let tags: ReturnType<typeof bindTags>;
  options(category, categories);
  options(type, types, typeLabels);
  options(status, Object.keys(states), states);
  let original: { title:string; body:string; properties:string };
  let connections: () => string[];
  let current: Awaited<ReturnType<typeof detail>> | undefined;

  function openEditor() {
    if (fields.disabled) return;
    delete form.dataset.compact;
    save.textContent = '저장';
    preview.defaultView();
    body.focus();
  }

  function restart(result?:Note) {
    if (!pristine || !onHomeSave) return;
    lifetime.abort();
    form.replaceWith(pristine);
    editor(onHomeSave);
    if (result) {
      const notice = byId('message');
      notice.replaceChildren('저장했어요 · ',noteLink(result.id,'기록 열기'));
      if (result.index_state==='dirty') notice.append(' · 검색하려면 재색인이 필요합니다. ',reindexLink());
      onHomeSave();
    }
    byId('body').focus();
  }

  if (onHomeSave) {
    const open = byId<HTMLButtonElement>('open-editor');
    open.onclick = openEditor;
    document.querySelector<HTMLAnchorElement>('#home-actions a')!.onclick = event=>{
      if (!form.dataset.dirty && !cancel.inert && form.hasAttribute('data-compact')) return;
      event.preventDefault();
      if (!cancel.inert) openEditor();
    };
    cancel.onclick = event=>{
      event.preventDefault();
      if (!cancel.inert && (!form.dataset.dirty || confirm('입력한 내용을 버릴까요?'))) restart();
    };
  }

  function properties() {
    return {
      category:category.value, type:type.value, status:status.value, ai_policy:ai.value,
      tags:tags.values, related_ids:connections(),
    };
  }

  function refreshState() {
    if (fields.disabled) return;
    const changed = body.value !== original.body || title.value.trim() !== original.title ||
      tags.hasInput() || JSON.stringify(properties()) !== original.properties;
    if (changed) form.dataset.dirty = 'true';
    else delete form.dataset.dirty;

    const label = body.readOnly ? '이미지 준비 중' : changed ? '미저장' : id ? '저장됨' : '작성 중';
    if (state.textContent !== label) state.textContent = label;
  }

  form.oninput = event => {
    // A search inside the picker is transient. Only the picker's selection belongs to the note.
    if (event.target instanceof HTMLInputElement && event.target.closest('#related')) return;
    refreshState();
  };

  function setSaving(saving:boolean) {
    fields.disabled = saving;
    save.disabled = saving;
    if (onHomeSave) byId<HTMLButtonElement>('open-editor').disabled = saving;
    cancel.inert = saving;
    form.setAttribute('aria-busy', String(saving));
  }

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
    if (!archiving) bindRecordTools(body,title,type,()=>{ if (byId('source').hidden) preview.show('write'); });
    const categorySummary = byId('category-summary');
    category.onchange = () => { categorySummary.textContent = category.value; };
    categorySummary.textContent = category.value;
    const policy = byId('ai-summary');
    function showPolicy() {
      policy.textContent = ai.value === 'allow_external' ? '외부 전송 허용' : '외부 전송 금지';
    }
    ai.onchange = showPolicy;
    showPolicy();
    tags = bindTags(current?.note.tags ?? [], () => setExpanded(true));
    preview.refresh();
    connections = picker(byId('related'), current?.note);
    // Compare normalized form values but keep unchanged source fields verbatim on PUT.
    const initial = properties();
    if (current && archiving && status.value) initial.status = current.note.status;
    original = { title:title.value.trim(), body:body.value, properties:JSON.stringify(initial) };
    setSaving(false);
    refreshState();
    if (!onHomeSave) (quick ? body : archiving ? status : title).focus();
    if (!archiving && current?.note.status!=='archived') {
      const trigger=bindImageImport(body,images,()=>current ?
        {note_id:current.note.id,etag:current.etag} : {attempt_id:attempt},
        ()=>{if(byId('source').hidden) preview.show('write');},signal);
      if(id && params.get('images')==='select' && !trigger.hidden) trigger.click();
    }
  }
  start();

  async function compare() {
    const panel = el('div', '', 'panel stack');
    message.append(panel);
    panel.append(el('h2', '최신 원본과 비교'), '내 입력을 복사한 뒤 최신 버전에서 편집하세요.');
    try {
      const latest = await detail(id!);
      if (!panel.isConnected) return;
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
    if (panel.isConnected) message.scrollIntoView({block:'start'});
  }

  form.onsubmit = async event => {
    event.preventDefault();
    dismissPicker();
    if (fields.disabled || document.querySelector('.image-import[open]') || images.deferSave()) return;
    if (quick && !body.value.trim()) {
      preview.defaultView();
      message.replaceChildren(el('p','본문을 입력하세요.', 'error'));
      body.focus();
      message.scrollIntoView({block:'nearest'});
      return;
    }
    if (!tags.commit()) return;
    const saved = current?.note;
    const attributes = properties();
    const useDefaults = quick && JSON.stringify(attributes) === original.properties;
    const input = {
      body: saved && body.value.startsWith(original.body)
        ? saved.body + body.value.slice(original.body.length) : body.value,
      title: saved && title.value.trim() === original.title ? saved.title : title.value.trim() || undefined,
      ...(useDefaults ? {} : attributes),
    };
    setSaving(true);
    state.textContent = '저장 중…';
    message.replaceChildren();
    try {
      await images.save(input.body);
      const result = await api<Note>(current ? '/documents/' + current.note.id : '/documents', {
        method: current ? 'PUT' : 'POST',
        headers: current ? { 'If-Match':current.etag } : { 'Idempotency-Key': attempt! },
        body: JSON.stringify(input),
      });
      delete form.dataset.dirty;
      state.textContent = '저장됨';
      form.setAttribute('aria-busy', 'false');
      cancel.inert = false;
      if (onHomeSave) {
        restart(result);
        return;
      }
      if (result.index_state === 'dirty') {
        message.replaceChildren(el('p','저장되었습니다. 검색하려면 재색인이 필요합니다.'),
          noteLink(result.id, '저장한 문서 열기'), reindexLink());
        message.scrollIntoView({block:'nearest'});
      } else {
        afterSave(result.id);
        location.replace('/notes/view/?id=' + result.id);
      }
    } catch (error) {
      setSaving(false);
      const conflict = id && error instanceof RequestError && [404,409].includes(error.status);
      state.textContent = conflict ? '원본 확인 필요' : error instanceof RequestError ? '저장 실패' : '저장 확인 필요';
      if (attempt && error instanceof RequestError && ['CREATE_CHANGED','CREATE_UNAVAILABLE'].includes(error.code)) {
        state.textContent = '이전 저장 확인 필요';
        message.append(el('p', error.code === 'CREATE_CHANGED'
          ? '이미 저장된 내용과 현재 입력이 다릅니다. 기존 문서는 그대로 유지됩니다.'
          : '이전 기록을 확인할 수 없습니다. 휴지통과 재색인 결과를 확인하세요.', 'error'));
        if (error.code === 'CREATE_CHANGED') {
          const previous = noteLink(attempt, '이전 저장본 열기 ↗');
          previous.target = '_blank';
          previous.rel = 'noopener';
          message.append(previous);
        }
        message.append(button('별도 기록으로 저장', () => {
          if (!confirm('현재 입력을 새 기록으로 따로 저장할까요?')) return;
          attempt = crypto.randomUUID();
          form.requestSubmit();
        }));
      } else {
        failure(message, error);
        if (attempt && !(error instanceof RequestError))
          message.append(el('p', '다시 저장하면 이전 저장 결과를 먼저 확인합니다.'));
      }
      message.scrollIntoView({block:'nearest'});
      if (conflict) await compare();
    }
  };
}
