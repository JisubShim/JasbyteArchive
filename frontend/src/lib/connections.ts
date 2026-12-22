import { api, button, el, failure, instanceKey, reindexLink, RequestError } from './api';
import { noteLink, type Note, type Target, type Backlink, type BacklinkPage } from './notes';
import { relationPanel } from './relations';
import { relatedSection } from './related';
import '../styles/connections.css';

const prefix = '#jasbyte-note-';
const storage = 'archive.citation';

export function inlineLinks(note:Note) {
  const expected:Target[] = [];
  for (const item of note.connections?.outgoing ?? [])
    for (const index of item.occurrences) expected[index] = item;
  const found:{id:string; label:string; slot:HTMLElement}[] = [];

  function noteReference(href:string, raw:string) {
    if (!href.startsWith(prefix)) return;
    const match = /^\[((?:\\[^\r\n]|[^[\]\\\r\n])+?)\]\(#jasbyte-note-([a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12})\)$/.exec(raw);
    if (!match || !match[1].trim() || href!==prefix+match[2] || /^0+$/.test(match[2].replaceAll('-',''))) return;
    const slot = el('span','열 수 없는 문서','muted');
    found.push({id:match[2],label:match[1].replace(/\\([!-/:-@[-\x60{-~])/g,'$1'),slot});
    return slot;
  }

  function connect() {
    if (expected.length!==found.length || found.some((f,i)=>f.id!==expected[i]?.id)) return;
    found.forEach(({slot,label},i)=>{
      const target = expected[i];
      if (!target.title || target.state==='unavailable') return;
      const a = noteLink(target.id,label);
      a.className = 'wiki-link';
      a.dataset.mention = String(i);
      a.dataset.target = target.id;
      a.title = target.title;
      if (target.title!==label) {
        a.setAttribute('aria-label',label+' · 현재 제목 '+target.title);
        slot.after(el('small',' (현재 제목 · '+target.title+')'));
      }
      if (target.state==='archived') a.append(' (보관)');
      slot.replaceWith(a);
    });
  }
  return {noteReference,connect};
}

function citation(item:Backlink, target:string) {
  const a = noteLink(item.id,item.excerpt!);
  a.className = 'citation';
  a.setAttribute('aria-label',item.title+' 인용 위치로 이동 · '+item.excerpt);
  a.onclick = async event=>{
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    const key = crypto.randomUUID();
    try {
      const instance = await instanceKey();
      sessionStorage.setItem(storage, JSON.stringify({key,instance,time:Date.now(),source:item.id,
        revision:item.revision,target,ordinal:item.first_ordinal}));
    } catch { /* The source can still open at the top. */ }
    location.assign(a.href+'#citation-'+key);
  };
  return a;
}

export async function restoreCitation(note:Note, content:HTMLElement, notice:HTMLElement) {
  if (!location.hash.startsWith('#citation-')) return;
  const key = location.hash.slice('#citation-'.length);
  history.replaceState(history.state,'',location.pathname+location.search);
  let message = '인용 위치를 확인할 수 없어 처음부터 열었어요.';
  try {
    const saved = sessionStorage.getItem(storage);
    sessionStorage.removeItem(storage);
    const item = JSON.parse(saved ?? 'null');
    const age = Date.now()-item?.time;
    if (item?.key===key && item.source===note.id && item.instance && item.instance===await instanceKey() &&
        age>=0 && age<300000 && Number.isSafeInteger(item.ordinal) && item.ordinal>=0) {
      const a = content.querySelector<HTMLAnchorElement>('[data-mention="'+item.ordinal+'"]');
      if (note.revision!==item.revision) message = '기록이 바뀌어 처음부터 열었어요.';
      else if (a && a.dataset.target===item.target && note.status!=='archived') {
        a.focus({preventScroll:true});
        a.scrollIntoView({block:'center'});
        return;
      }
    }
  } catch { /* A blocked or expired tab store cannot supply a position. */ }
  notice.textContent = message;
  window.scrollTo(0,0);
}

function methods(manual:boolean, count:number) {
  return [manual?'직접 연결':'',count?'본문 '+count+'곳':''].filter(Boolean).join(' · ');
}

export function connectionPanel(note:Note, etag:string) {
  const data = note.connections;
  if (!data) return relatedSection(note);
  const panel = el('div','','connections');
  const outbound = el('section');
  outbound.append(el('h2','연결한 문서'));
  for (const item of data.outgoing) {
    const row = el('div','','connection-item');
    const text = item.title ? noteLink(item.id,item.title+(item.state==='archived'?' (보관)':''))
      : el('span',item.occurrences.length?'열 수 없는 문서':'이용할 수 없는 문서','muted');
    row.append(text,el('small',methods(item.manual,item.occurrences.length)));
    outbound.append(row);
  }
  if (!data.outgoing.length) {
    if (data.state==='unavailable') outbound.replaceChildren(relatedSection(note));
    else outbound.append(el('p','연결한 문서가 없습니다.','muted'));
  }
  const incoming = el('section');
  incoming.id = 'backlinks';
  panel.append(relationPanel(note),outbound,incoming);

  let turn = 0;
  const title = '이 기록을 참조한 문서';
  function unavailable() {
    incoming.replaceChildren(el('h2',title),el('p','연결 확인에 재색인이 필요합니다.','muted'),reindexLink());
  }
  async function showPage(page:number) {
    const request = ++turn;
    incoming.replaceChildren(el('h2',title),el('p','불러오는 중…','muted'));
    try {
      const result = await api<BacklinkPage>('/documents/'+note.id+'/backlinks?page='+page,
        {headers:{'If-Match':etag}});
      if (turn!==request || !incoming.isConnected) return;
      const last = Math.max(1,Math.ceil(result.total/result.limit));
      if (page>last && page>1) return void showPage(last);
      draw(result);
      incoming.tabIndex = -1;
      incoming.focus();
    } catch (error) {
      if (turn!==request || !incoming.isConnected) return;
      if (error instanceof RequestError && error.code==='INDEX_DIRTY') unavailable();
      else if (error instanceof RequestError && [404,409].includes(error.status))
        incoming.replaceChildren(el('h2',title),button('기록 다시 열기',()=>location.reload()));
      else failure(incoming,error,()=>void showPage(page));
    }
  }
  function draw(data:BacklinkPage) {
    incoming.replaceChildren(el('h2',title+' · '+data.total));
    if (!data.total) incoming.append(el('p','다른 기록에서 [[ 로 이 문서를 연결해 보세요.','muted'));
    for (const item of data.items) {
      const row = el('div','','connection-item');
      row.append(noteLink(item.id,item.title),el('small',methods(item.manual,item.mention_count)));
      if (item.excerpt && item.first_ordinal!==undefined) row.append(citation(item,note.id));
      incoming.append(row);
    }
    const pages = el('div','','row');
    if (data.page>1) pages.append(button('이전',()=>void showPage(data.page-1)));
    if (data.page*data.limit<data.total) pages.append(button('다음',()=>void showPage(data.page+1)));
    if (pages.childElementCount) incoming.append(pages);
  }
  if (data.backlinks) draw(data.backlinks);
  else if (data.state==='reindex_required') unavailable();
  else incoming.append(el('h2',title),button('연결 다시 확인',()=>void showPage(1)));
  return panel;
}
