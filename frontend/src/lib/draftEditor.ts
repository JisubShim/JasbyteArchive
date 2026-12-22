import { api, button, byId, el, failure, load, RequestError } from './api';
import { draftUrl, match, type Content, type Draft } from './blog';
import { bindFormatting, insertText } from './formatBar';
import { draftImages } from './draftImages';
import { draftSources } from './draftSources';
import { bindClipboardImages } from './clipboardImages';
import { bindReview } from './draftReview';
import { bindPreview } from './preview';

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
  const path = draftUrl(draft.id);
  let baseline = '';
  let saving = false;

  function read():Content {
    return {title:title.value, summary:summary.value, tags:tags.value.split(',').map(t => t.trim()).filter(Boolean),
      project:project.value, slug:slug.value, body:body.value, sources:sources.read(), ...images.read()};
  }

  const invalidate = bindReview(path, () => draft, () => saving || busy || !!form.dataset.dirty);
  function changed() {
    invalidate();
    const dirty = JSON.stringify(read()) !== baseline;
    if (dirty) form.dataset.dirty = 'true';
    else delete form.dataset.dirty;
    state.textContent = dirty ? '미저장' : '저장됨';
  }
  form.oninput = changed;
  window.addEventListener('beforeunload', event => {
    if (saving || busy || form.dataset.dirty) {
      event.preventDefault();
    }
  });

  let busy = false;
  function preparing(active:boolean) {
    if (active) invalidate();
    busy = active;
    save.disabled = saving || busy;
    byId<HTMLFieldSetElement>('draft-fields').disabled = saving || busy;
  }
  const images = draftImages(draft.id,path,body,changed);
  const preview = bindPreview(body,undefined,{imageUrl:images.imageUrl, inertLinks:true});
  function write() {
    if (byId('source').hidden) preview.show('write');
    body.focus();
  }
  const sources = draftSources(changed, text => {
    write();
    insertText(body,text);
  }, (id,blob) => {
    preparing(false);
    write();
    images.attach(id,blob);
  }, preparing);
  const clipboard = bindClipboardImages(body,preparing,(id,blob) => {
    preparing(false);
    images.attach(id,blob);
  });
  bindFormatting(form,body);

  function apply(saved:Draft) {
    draft = saved;
    const value = draft.content;
    title.value = value.title;
    summary.value = value.summary;
    tags.value = value.tags.join(', ');
    project.value = value.project;
    slug.value = value.slug;
    body.value = value.body;
    sources.reset(draft);
    images.reset(value);
    preview.refresh();
    baseline = JSON.stringify(read());
    changed();
    error.replaceChildren();
  }

  function compare(latest:Draft) {
    const panes = el('div','','comparison');
    for (const [name, value] of [['내 입력', read()], ['최신 저장본', latest.content]] as const) {
      const pane = el('section','','panel');
      pane.append(el('h2',name),el('h3',value.title || '제목 없음'),
        el('p','글 주소 이름 · ' + (value.slug || '미입력')),
        el('p','요약 · ' + (value.summary || '없음')),
        el('p','프로젝트 · ' + (value.project || '없음')),
        el('p','공개 태그 · ' + (value.tags.join(', ') || '없음')),
        el('pre',value.body));
      const refs = el('details');
      refs.append(el('summary','출처 ' + value.sources.length + '개 · 이미지 ' + value.images.length + '개'));
      for (const s of value.sources) refs.append(el('p','출처 ' + s.id + ' · 버전 ' + s.revision.slice(0,12)));
      for (const image of value.images) {
        refs.append(el('p',(image.id === value.cover ? '대표 이미지 ' : '이미지 ') + image.id +
          ' · ' + (image.alt || '대체 텍스트 없음')));
      }
      pane.append(refs);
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
    if (saving || clipboard.deferSave() || busy) return;
    invalidate();
    const content = read();
    saving = fields.disabled = save.disabled = true;
    state.textContent = '저장 중…';
    error.replaceChildren();
    try {
      await images.upload(draft.revision);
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
