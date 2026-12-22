import { submission } from './submission';
import { api, button, byId, el, failure, link, load, reindexLink, RequestError } from './api';
import { match, sourceLabel } from './blog';
import { noteLink, type Summary } from './notes';
import { check, comparison, field, guard, historyUrl, postView, type Post } from './publications';

interface Preview {
  url:string; post:Post; previous?:Post; revision:string; preview_id:string;
  publication_id?:string; draft_id?:string; pending:boolean; changed:boolean;
  note?:{state:string;title?:string;id:string};
}

interface Saved { publication_id:string; note_id?:string; index_state?:string; unchanged?:boolean }
const path = '/blog/velog/import';

function chooseNote(root:HTMLElement, select:HTMLSelectElement) {
  const status = el('div','','row');
  const records = new Map<string,string>();
  function list(page:number) {
    select.disabled = true;
    select.replaceChildren(new Option('연결할 기록을 고르세요',''));
    records.clear();
    load(status,async box=>{
      const {items,total} = await api<{items:(Summary & {revision:string})[];total:number}>('/documents?limit=20&page='+page);
      for (const item of items) {
        select.add(new Option(item.title + ' · ' + new Date(item.updated_at).toLocaleString('ko-KR'),item.id));
        records.set(item.id,item.revision);
      }
      select.disabled = !items.length;
      box.replaceChildren(el('small',items.length ? page + ' / ' + Math.ceil(total/20) : '연결할 기록이 없습니다.'));
      if (page>1) box.append(button('이전',()=>list(page-1)));
      if (page*20<total) box.append(button('다음',()=>list(page+1)));
    });
  }
  root.append(field('연결할 기록 · 최근 수정순',select),status);
  list(1);
  return records;
}

export function showImport() {
  const root = byId<HTMLDetailsElement>('velog-import');
  const source = el('fieldset','','stack');
  const clear = guard(source);
  const url = el('input'), title = el('input'), body = el('textarea');
  url.placeholder = 'https://velog.io/@author/post';
  body.rows = 6;
  source.append(field('기존 글 URL',url),field('기존 글 제목',title),field('기존 글 본문',body));
  const mode = el('select'), tags = el('input');
  mode.add(new Option('기존 태그 유지 (첫 입력은 없음)','keep'));
  mode.add(new Option('태그 교체','replace'));
  mode.add(new Option('태그 전체 삭제','clear'));
  const tagField = field('새 게시 태그 (쉼표로 구분)',tags);
  tagField.hidden = true;
  mode.onchange = () => { tagField.hidden = mode.value !== 'replace'; reset(); };
  source.append(field('게시 태그 처리',mode),tagField);
  const owner = check(source,'제가 작성한 글입니다.');
  const result = el('div','','stack');
  let generation = 0;
  function reset() {
    generation++;
    result.replaceChildren();
  }
  source.oninput = reset;
  root.addEventListener('resume',event=>{
    if ((url.value || title.value || body.value) && !confirm('현재 입력을 지우고 미완료 글을 불러올까요?')) return;
    const item = (event as CustomEvent<{url:string;recovery:Post}>).detail;
    root.open = true;
    reset();
    url.value = item.url;
    title.value = item.recovery.title;
    body.value = item.recovery.body;
    resetTags();
    owner.checked = false;
    owner.focus();
  });
  function resetTags() {
    mode.value = 'keep';
    tags.value = '';
    tagField.hidden = true;
  }
  function cancel() {
    reset();
    clear();
    resetTags();
    url.value = title.value = body.value = '';
    owner.checked = false;
    root.open = false;
  }
  async function preview() {
    reset();
    const current = generation;
    const values = tags.value.split(',').map(t=>t.trim()).filter(Boolean);
    if (mode.value === 'replace' && !values.length) {
      result.textContent = '교체할 태그를 입력하거나 전체 삭제를 선택하세요.';
      return;
    }
    const article = {url:url.value.trim(),title:title.value,body:body.value,owner_checked:owner.checked,
      tags:mode.value === 'keep' ? undefined : mode.value === 'clear' ? [] : values};
    if (!owner.checked) { result.textContent = '본인 글인지 확인하세요.'; return; }
    result.textContent = '기존 연결을 확인하는 중…';
    try {
      const view = await api<Preview>(path+'-preview',{method:'POST',body:JSON.stringify(article)});
      if (generation !== current) return;
      result.replaceChildren(el('strong',view.url),view.previous ?
        comparison(view.previous,view.post,'기존 게시본','다시 입력한 글') : postView('입력한 글',view.post));
      result.append(el('p','반영할 게시 태그 · ' + (view.post.tags.join(', ') || '없음')));
      if (view.publication_id) result.append(link('기존 이력 열기',historyUrl(view.publication_id),'btn'));
      if (view.draft_id) {
        result.append(el('p','원고에 연결된 주소입니다. 기존 이력에서 결과를 기록하세요.'));
        return;
      }
      const controls = el('fieldset','','stack');
      result.append(controls);
      const target = el('select');
      let versions:Map<string,string> | undefined;
      let keep:HTMLInputElement | undefined;
      const message = el('div');
      const submit = submission();
      function save(mode:string) {
        return async ()=>{
          const noteId = mode === 'link' ? target.value : undefined;
          if (mode === 'link' && !noteId) { message.textContent = '연결할 기록을 선택하세요.'; return; }
          if (keep && !keep.checked) { message.textContent = '편집한 기록을 유지할지 확인하세요.'; return; }
          const data = {article,mode,preview_id:view.preview_id,keep_changes:!!keep?.checked,
            note_id:noteId,note_revision:noteId ? versions?.get(noteId) : undefined};
          source.disabled = controls.disabled = true;
          message.textContent = '연결을 저장하는 중…';
          try {
            const done = await api<Saved>(path,{method:'POST',headers:match(view.revision),
              body:submit(data)});
            clear();
            resetTags();
            reset();
            window.dispatchEvent(new Event('publication-saved'));
            url.value = title.value = body.value = '';
            owner.checked = false;
            result.append(el('strong',done.unchanged ? '이미 같은 내용으로 연결돼 있습니다.' : '연결 완료'),
              link('게시 이력 보기',historyUrl(done.publication_id),'btn'));
            if (done.note_id) result.append(noteLink(done.note_id,'연결한 기록 열기'));
            if (done.note_id && /velog\.velcdn\.com\/images\//i.test(article.body))
              result.append(el('small','연결한 기록에서 외부 이미지 가져오기로 이미지를 따로 저장할 수 있습니다.','muted'));
            if (done.index_state === 'dirty') result.append(el('p','기록 저장 완료 · 검색 색인을 다시 만들어야 합니다.'),reindexLink());
          } catch (e) {
            failure(message,e,e instanceof RequestError ? preview : save(mode));
          } finally { source.disabled = controls.disabled = false; }
        };
      }
      if (view.note) {
        controls.append(el('p',(view.note.title || '연결 대상') + ' · ' + sourceLabel[view.note.state]));
        if (view.changed) keep = check(controls,'저장 후 수정된 로컬 기록을 유지하고 연결만 복구합니다.');
        if (view.note.state === 'reindex') controls.append(reindexLink());
        if (view.pending || view.note.state === 'active') controls.append(view.pending ?
          button('연결 복구',save('resume'),'primary') : button('게시본만 갱신',save('refresh'),'primary'));
      } else {
        controls.append(button('새 비공개 기록으로 저장',save('new'),'primary'),el('strong','또는 기존 기록에 연결'));
        versions = chooseNote(controls,target);
        controls.append(button('선택한 기록에 연결',save('link')));
      }
      controls.append(message);
    } catch (e) { if (current === generation) failure(result,e,preview); }
  }
  const buttons = el('div','','row');
  buttons.append(button('연결 미리보기',preview),button('입력 취소',cancel));
  source.append(buttons);
  root.append(source,result);
}
