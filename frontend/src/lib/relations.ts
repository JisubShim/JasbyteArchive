import {api,button,el,failure,link,RequestError} from './api';
import {noteLink,type Note} from './notes';
import {change,dialog,folderPath,getTree} from './organization';
import {titlePicker} from './titlePicker';

const kinds={
  applies:['적용함','적용 사례'], solves:['해결함','해결 방법'], compares:['비교함','비교 대상'],
  depends_on:['의존함','의존하는 기록'], verifies:['검증함','검증 근거'], derived_from:['파생됨','파생 기록']
};
type Kind=keyof typeof kinds;
interface Meaning {kind:Kind;direction:'in'|'out'|'both'}
interface Peer {id:string;title:string;revision:string;status:string;folder_id?:string;meanings:Meaning[]}
interface Page {
  state:'ready'; revision:string; schema_version:number; document_revision:string;
  items:Peer[]; total:number; page:number; limit:number;
}
export type RelationData=Page|{state:'unavailable'};

function label(m:Meaning) {
  return kinds[m.kind][m.direction==='out'?0:1];
}
function same(a:Meaning,b:Meaning) {return a.kind===b.kind && a.direction===b.direction;}

const pages=new WeakMap<HTMLElement,(page:number)=>Promise<void>>();
export function restoreRelationPage(panel:HTMLElement,page:number) {
  return pages.get(panel)?.(page);
}

export function relationPanel(note:Note) {
  const panel=el('section','','relations');
  panel.id='relations';
  const notice=el('div');
  notice.setAttribute('role','status');
  const base='/organization/documents/'+note.id+'/relations?';
  const pair=(peer:string)=>api<Page>(base+'peer_id='+encodeURIComponent(peer));
  let turn=0;
  let page=1;

  function unavailable() {
    panel.replaceChildren(el('h2','관계'),el('p','정리 정보를 확인할 수 없어요.','error'),
      link('복원 안내','/settings/','textlink'),button('다시 시도',()=>location.reload()));
  }

  async function configure(id:string,remove?:Meaning,picker?:HTMLDialogElement) {
    const data=await pair(id);
    const tree=await getTree(true);
    if (picker && !picker.open) return;
    const peer=data.items[0];
    if (!peer || tree.revision!==data.revision || note.revision!==data.document_revision ||
        note.organization?.revision!==data.revision || (remove && !peer.meanings.some(m=>same(m,remove)))) {
      throw new RequestError(409,'STALE','기록이나 위치가 바뀌었어요. 상세를 다시 열어 주세요.');
    }
    const ui=dialog(remove?'관계 해제':'관계 지정');
    const select=el('select');
    select.setAttribute('aria-label','관계 종류');
    select.add(new Option('종류 선택',''));
    for (const [key,names] of Object.entries(kinds)) select.add(new Option(names[0],key));
    let reverse=remove?.direction==='in';
    const flip=button('방향 바꾸기',()=>{reverse=!reverse;preview();});
    const line=el('p');
    line.setAttribute('aria-live','polite');
    const local=note.title+' · '+folderPath(tree,note.organization.folder_id);
    const other=peer.title+' · '+folderPath(tree,peer.folder_id);
    function meaning():Meaning {
      const kind=select.value as Kind;
      return remove ?? {kind,direction:kind==='compares'?'both':reverse?'in':'out'};
    }
    function preview() {
      const {kind,direction}=meaning();
      flip.hidden=!!remove || direction==='both';
      const [a,b]=direction==='in'?[other,local]:[local,other];
      const arrow=direction==='both'?' ↔ ':' → ';
      line.textContent=a+arrow+(kind?kinds[kind][0]:'관계 선택')+arrow+b;
      ui.message.textContent='';
    }
    if (!remove) {
      ui.fields.append(select,flip);
      select.onchange=preview;
    }
    ui.fields.append(line);
    if (remove) ui.fields.append(el('small','선택한 관계만 해제합니다. 다른 관계와 본문·직접 연결은 그대로 남아요.'));
    else if (data.schema_version===1)
      ui.fields.append(el('small','첫 관계를 저장하면 전체 백업 형식이 바뀝니다. 기존 전체 백업을 보관하고 구버전 앱과 함께 사용하지 마세요.'));
    preview();
    const submitLabel=remove?'관계 해제':'관계 저장';
    ui.save.textContent=submitLabel;
    ui.form.onsubmit=async event=>{
      event.preventDefault();
      if (ui.save.disabled) return;
      const selected=meaning();
      if (!selected.kind) {ui.message.textContent='종류를 선택하세요.';return;}
      if (!remove && peer.meanings.some(m=>same(m,selected))) {
        ui.message.textContent='이미 지정한 관계입니다.';return;
      }
      const [a,b]=selected.direction==='in'?[peer,note]:[note,peer];
      const payload={source_id:a.id,target_id:b.id,source_revision:a.revision,target_revision:b.revision,
        kind:selected.kind,present:!remove};
      ui.busy(true);
      ui.fields.inert=true;
      function done(revision:string) {
        ui.box.close();
        notice.textContent=remove?'관계만 해제했어요.':'관계를 저장했어요.';
        void reload(page,revision);
      }
      function blocked() {
        ui.busy(false);
        ui.save.hidden=true;
        ui.save.disabled=true;
        ui.box.oncancel=null;
        ui.message.replaceChildren(el('p','최신 상태를 확인하고 다시 선택하세요.'),button('상세 새로고침',()=>location.reload()));
      }
      async function verify() {
        ui.message.textContent='현재 관계를 확인하는 중…';
        try {
          const fresh=await pair(id);
          const item=fresh.items[0];
          if (fresh.document_revision===note.revision && item?.revision===peer.revision &&
              item.meanings.some(m=>same(m,selected))===!remove) done(fresh.revision);
          else blocked();
        } catch(error) {
          if (error instanceof RequestError && [404,409].includes(error.status)) {blocked();return;}
          ui.busy(false);
          ui.save.hidden=true;
          ui.save.disabled=true;
          ui.box.oncancel=null;
          ui.message.replaceChildren(el('p','결과를 확인할 수 없어요.'),button('조회만 재시도',()=>void verify()));
        }
      }
      try {
        const saved=await change<{revision:string}>('relations','PUT',data.revision,payload);
        done(saved.revision);
      } catch(error) {
        if (error instanceof RequestError && error.status<500) blocked();
        else await verify();
      }
    };
    ui.box.showModal();
  }

  function choose() {
    titlePicker({heading:'관계 추가',empty:'이미 연결한 기록',exclude:note.id,
      initial:async()=>{
        const items=new Map<string,{id:string;title:string}>();
        for (const item of note.connections?.outgoing ?? [])
          if (item.title && item.state==='available') items.set(item.id,{id:item.id,title:item.title});
        for (const item of note.connections?.backlinks?.items ?? []) items.set(item.id,{id:item.id,title:item.title});
        return [...items.values()];
      },
      choose:async(item,box)=>{await configure(item.id,undefined,box);box.close();}
    });
  }

  async function reload(number:number,changed?:string) {
    const id=++turn;
    try {
      const data=await api<Page>(base+'page='+number);
      if (id!==turn) return;
      if (data.document_revision!==note.revision) {panel.replaceChildren(button('변경된 기록 다시 열기',()=>location.reload()));return;}
      if (changed) {
        const tree=await getTree(true);
        if (id!==turn) return;
        if (!note.organization || tree.revision!==data.revision || changed!==data.revision) {unavailable();return;}
        window.dispatchEvent(new Event('organization-refresh'));
        note.organization.revision=data.revision;
      }
      draw(data);
      panel.tabIndex=-1;
      panel.focus({preventScroll:true});
    } catch(error) {if (turn===id) failure(panel,error,()=>void reload(number,changed));}
  }

  function draw(data:Page) {
    page=data.page;
    panel.dataset.page=String(page);
    panel.replaceChildren(el('h2','관계 · '+data.total),notice);
    const editable=note.status!=='archived';
    if (editable) panel.append(button('관계 추가',choose));
    if (!data.total) panel.append(el('small','아직 지정한 관계가 없어요.'));
    for (const peer of data.items) {
      const row=el('div','','connection-item');
      const a=noteLink(peer.id,peer.title+(peer.status==='archived'?' (보관)':''));
      a.dataset.peer=peer.id;
      const path=el('small');
      void getTree().then(tree=>{path.textContent=folderPath(tree,peer.folder_id);})
        .catch(()=>{path.textContent='위치 확인 불가';});
      row.append(a,path);
      for (const m of peer.meanings) {
        const text=label(m);
        const group=el('div','','meaning');
        group.append(el('small',text));
        if (editable && peer.status!=='archived') {
          const remove=button('해제',()=>void configure(peer.id,m).catch(error=>failure(notice,error,()=>location.reload())),'textlink');
          remove.setAttribute('aria-label',peer.title+' '+text+' 해제');
          group.append(remove);
        }
        row.append(group);
      }
      panel.append(row);
    }
    if (page>1) panel.append(button('이전 관계',()=>void reload(page-1)));
    if (page*data.limit<data.total) panel.append(button('다음 관계',()=>void reload(page+1)));
  }
  if (note.relations?.state==='ready') {
    pages.set(panel,reload);
    draw(note.relations);
  }
  else unavailable();
  return panel;
}
