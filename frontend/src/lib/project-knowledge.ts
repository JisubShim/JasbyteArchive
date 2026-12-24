import { api, button, el, failure, RequestError } from './api';
import { noteLink, typeLabels } from './notes';
import type { Project } from './project-connections';

type Item = {id:string; title?:string; type?:string; ai_policy?:string; updated_at?:string};
type Page = {version:string; linked:Item[]; candidates:Item[]; offset:number; total:number};
type Action = 'list'|'link'|'unlink';

export function knowledgePanel(root:HTMLDetailsElement, lock:(value:boolean)=>void, reload:()=>void) {
  const badge = root.querySelector<HTMLElement>('.hp-badge')!;
  const content = root.querySelector<HTMLElement>('.pk-content')!;
  let generation = 0;
  function reset() {
    generation++;
    root.hidden = true;
    root.ontoggle = null;
    badge.textContent = '';
    content.replaceChildren();
  }
  function show(project:Project, registry?:{version:string}) {
    reset();
    const current = generation;
    root.hidden = false;
    const name = project.names[0];
    badge.textContent = name;
    if (!registry) {
      content.append(el('p','프로젝트 등록과 폴더 설정을 저장하면 보관함 기록을 연결할 수 있어요.','muted'));
      return;
    }
    const data = registry;
    const status = el('p');
    status.setAttribute('role','status');
    const linked = el('section');
    const result = el('section');
    const form = el('form','','row');
    const input = el('input');
    input.type='search';
    input.placeholder='제목, 본문, 태그로 찾기';
    input.setAttribute('aria-label','연결할 기록 찾기');
    input.maxLength=200;
    const submit = el('button','검색','primary');
    submit.type='submit';
    form.append(input,submit);
    const search = el('div','','pk-search');
    search.append(el('h3','보관함에서 추가'),form,result);
    const columns=el('div','','pk-columns');
    columns.append(linked,search);
    content.append(el('p','기록의 외부 전송 설정은 그대로 유지돼요. 연결을 바꾸면 이 프로젝트의 MCP 조회가 꺼져요.','muted'),status,columns);
    let pending = false;
    let query = '';
    let offset = 0;
    form.onsubmit = event=>{
      event.preventDefault();
      query = input.value.trim();
      offset = 0;
      void fetchPage();
    };

    function rows(items:Item[], attached:boolean) {
      const list = el('ul');
      for (const item of items) {
        const row = el('li');
        const info = el('div');
        if (item.title) {
          const policy = item.ai_policy==='allow_external' ? '외부 전송 허용' : '로컬 전용';
          const date = item.updated_at ? new Date(item.updated_at).toLocaleDateString('ko-KR') : '';
          info.append(noteLink(item.id,item.title),el('small',[typeLabels[item.type ?? ''],policy,date].filter(Boolean).join(' · '),'muted'));
        } else info.append(el('span','열 수 없는 기록'),el('small','보관·삭제되었거나 원본을 확인할 수 없어요.','muted'));
        const action = button(attached?'해제':'연결',()=>void fetchPage(attached?'unlink':'link',item.id));
        action.setAttribute('aria-label',(item.title ?? '열 수 없는 기록')+(attached?' 연결 해제':' 연결'));
        row.append(info,action);
        list.append(row);
      }
      return list;
    }
    function render(page:Page) {
      offset = page.offset;
      badge.textContent = name+' · '+page.linked.length+'개';
      linked.replaceChildren(el('h3','연결한 기록 · '+page.linked.length));
      linked.append(page.linked.length ? rows(page.linked,true) :
        el('p','아직 연결한 기록이 없어요. 보관함에서 이 프로젝트에 쓸 기록을 선택하세요.','muted'));
      result.replaceChildren(page.candidates.length ? rows(page.candidates,false) :
        el('p',query?'일치하는 새 기록이 없어요.':'추가할 기록이 없어요.','muted'));
      if (page.total>page.candidates.length) {
        const pager = el('div','','row between');
        const prev = button('이전',()=>{offset-=20;void fetchPage();});
        const next = button('다음',()=>{offset+=20;void fetchPage();});
        prev.disabled=offset===0;
        next.disabled=offset+page.candidates.length>=page.total;
        pager.append(prev,el('small',(offset+1)+'–'+(offset+page.candidates.length)+' / '+page.total),next);
        result.append(pager);
      }
    }
    async function fetchPage(action:Action='list',note?:string) {
      if (pending || current!==generation) return;
      pending = true;
      columns.inert = true;
      if (note) lock(true);
      status.textContent=note?'연결을 저장하는 중…':'기록을 불러오는 중…';
      try {
        const page = await api<Page>('/harness/connections/knowledge/'+project.id,{
          method:'POST',body:JSON.stringify({action,note,version:data.version,query,offset}),
        });
        if (current!==generation) return;
        data.version=page.version;
        render(page);
        status.textContent=action==='link'?'기록을 연결했어요.':action==='unlink'?'연결을 해제했어요. 원문은 그대로예요.':'';
      } catch (error) {
        if (current!==generation) return;
        linked.replaceChildren();
        result.replaceChildren();
        badge.textContent=name;
        if (error instanceof RequestError && (error.code==='REGISTRATION_CHANGED'||error.status===403)) {
          failure(status,error);
          status.append(button('등록 다시 불러오기',reload));
        } else failure(status,error,()=>void fetchPage());
      } finally {
        if (current===generation) {
          pending=false;
          columns.inert=false;
          if (note) lock(false);
        }
      }
    }
    root.ontoggle=()=>{if(root.open) void fetchPage();};
    if (root.open) void fetchPage();
  }
  return {show,reset};
}
