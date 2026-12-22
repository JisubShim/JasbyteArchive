import {api, button, el, failure, checkInstance} from './api';
import {folderPath, getTree, type Assignment} from './organization';
import '../styles/navigation.css';

export interface Candidate {
  id:string; title:string; category?:string; updated_at?:string; organization?:Assignment;
}
interface Matches { items:Candidate[]; page:number; total:number; limit:number }
interface Picker {
  heading:string;
  empty:string;
  noItems?:string;
  initial:()=>Promise<Candidate[]>;
  choose:(item:Candidate, box:HTMLDialogElement)=>Promise<void>;
  exclude?:string;
}

export function titlePicker(options:Picker) {
  const box=el('dialog','','organization-dialog title-picker');
  box.setAttribute('aria-label',options.heading);
  const input=el('input');
  box.addEventListener('keydown',e=>{
    if ((e.ctrlKey || e.metaKey) && ['KeyK','KeyS'].includes(e.code)) { e.preventDefault();e.stopPropagation(); }
  });
  input.type='text';
  input.autocomplete='off';
  input.placeholder='제목 입력';
  input.setAttribute('aria-label','기록 제목 검색');
  const matches=el('div','','match-list');
  const status=el('small','','muted');
  status.setAttribute('role','status');
  const result=el('div');
  result.setAttribute('role','alert');
  const main=el('div','','stack');
  main.append(el('h2',options.heading),input,status,matches,result,button('닫기',()=>box.close()));
  box.append(main);
  document.body.append(box);

  let turn=0, timer=0, composing=false;
  let controller:AbortController|undefined;
  function clear() {
    turn++;
    window.clearTimeout(timer);
    controller?.abort();
    matches.replaceChildren();
    result.replaceChildren();
  }
  async function pick(item:Candidate) {
    if (main.inert || !box.open) return;
    const id=turn;
    main.inert=true;
    result.textContent='기록 확인 중…';
    try {
      await options.choose(item,box);
      result.replaceChildren();
    } catch(error) {
      if (id===turn && box.open) failure(result,error,()=>void search());
    } finally { main.inert=false; }
  }
  async function search(page=1) {
    clear();
    const q=input.value.trim();
    const id=turn;
    if ([...q].length>200) {status.textContent='200자 이내로 입력하세요.';return;}
    controller=new AbortController();
    const signal=AbortSignal.any([controller.signal,AbortSignal.timeout(10000)]);
    status.textContent='목록 준비 중…';
    try {
      const data:Matches=q ? await api('/navigation/titles',{method:'POST',signal,
        body:JSON.stringify({q,page,instance_id:await checkInstance()})})
        : {items:await options.initial(),page:1,total:0,limit:0};
      if (turn!==id || !box.open) return;
      const tree=data.items.length ? await getTree(true).catch(()=>undefined) : undefined;
      if (turn!==id || !box.open) return;
      const list=data.items.filter(item=>item.id!==options.exclude);
      status.textContent=q ? (data.total?'제목 검색 · '+data.total+'건':'일치하는 제목이 없어요.')
        : (list.length?options.empty:options.noItems ?? '먼저 찾을 제목을 입력하세요.');
      for (const item of list) {
        const choice=button('',()=>void pick(item),'match');
        const location=tree && item.organization ? folderPath(tree,item.organization.folder_id) : '위치 확인 불가';
        const date=item.updated_at ? new Date(item.updated_at).toLocaleDateString('ko-KR') : '';
        choice.append(el('strong',item.title),el('small',[location,item.category,date,item.id.slice(0,8)].filter(Boolean).join(' · ')));
        matches.append(choice);
      }
      if (q && !list.length && data.total) matches.append(el('small','이 페이지에 선택 가능한 기록이 없습니다.'));
      const pages=el('div','','row');
      if (page>1) pages.append(button('이전',()=>void search(page-1)));
      if (page*data.limit<data.total) pages.append(button('다음',()=>void search(page+1)));
      matches.append(pages);
    } catch(error) {
      if (id!==turn || !box.open) return;
      status.textContent='목록 확인 실패';
      failure(result,error,()=>void search(page));
    }
  }
  function schedule() {
    clear();
    status.textContent='검색 중…';
    if (!composing) timer=window.setTimeout(()=>void search(),200);
  }
  input.oninput=schedule;
  input.addEventListener('compositionstart',()=>{composing=true;clear();});
  input.addEventListener('compositionend',()=>{composing=false;schedule();});
  main.onkeydown=event=>{
    if (composing || event.isComposing || event.key==='Process') {
      if (event.key==='Escape') event.preventDefault();
      return;
    }
    if (event.key==='Enter' && event.repeat) {event.preventDefault();return;}
    const choices=Array.from(matches.querySelectorAll<HTMLButtonElement>('.match'));
    if (event.key==='Enter' && event.target===input) {
      event.preventDefault();
      choices[0]?.click();
    }
    if (event.key!=='ArrowDown' && event.key!=='ArrowUp') return;
    event.preventDefault();
    const next=choices.indexOf(document.activeElement as HTMLButtonElement)+(event.key==='ArrowDown'?1:-1);
    (choices[next] ?? input).focus();
  };
  box.oncancel=e=>{if (composing) e.preventDefault();};
  box.onclose=()=>{clear();input.value='';box.remove();};
  box.showModal();
  input.focus();
  void search();
  return box;
}
