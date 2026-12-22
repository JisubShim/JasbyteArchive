import {api,button,checkInstance,el,failure,instanceKey,link} from './api';
import {noteLink,type Note} from './notes';
import {folderPath,getTree} from './organization';
import type {Candidate} from './titlePicker';

interface Visit {id:string; viewedAt:number}
const storage='archive.recent';
const lifetime=30*60*1000;
const uuid=/^[a-f\d]{8}-(?:[a-f\d]{4}-){3}[a-f\d]{12}$/;
const automatic='archive.afterSave';

function discard(keys:string[]) {
  try {for (const key of keys) sessionStorage.removeItem(key);}
  catch { /* Blocked storage has no usable history. */ }
}
export function clearNavigation() {
  discard([storage,automatic,'archive.listVisits','archive.citation','archive.return']);
}
window.addEventListener('archive-instance-changed',clearNavigation);

function visits(instance:string):Visit[] {
  try {
    const saved=JSON.parse(sessionStorage.getItem(storage) ?? 'null');
    if (!saved) return [];
    if (saved.instance!==instance) {clearNavigation();return [];}
    if (!instance || !Array.isArray(saved.items)) return [];
    const now=Date.now();
    const seen=new Set<string>();
    return saved.items.filter((item:Visit)=>{
      if (!item || typeof item.id!=='string' || !uuid.test(item.id) || seen.has(item.id) ||
          !Number.isSafeInteger(item.viewedAt) || now<item.viewedAt || now-item.viewedAt>=lifetime) return false;
      seen.add(item.id);
      return true;
    }).slice(0,10);
  } catch {discard([storage]);return [];}
}

function save(instance:string,items:Visit[]) {
  if (!instance || !items.length) {discard([storage]);return;}
  try {sessionStorage.setItem(storage,JSON.stringify({instance,items:items.slice(0,10)}));}
  catch {discard([storage]);}
}

export function afterSave(id:string) {
  try {sessionStorage.setItem(automatic,id);}
  catch { /* No history in this tab. */ }
}

export async function remember(note:Note) {
  const nav=performance.getEntriesByType('navigation')[0] as PerformanceNavigationTiming|undefined;
  let saved:string|null;
  try {
    saved=sessionStorage.getItem(automatic);
    sessionStorage.removeItem(automatic);
  } catch {return;}
  if (note.status==='archived' || saved===note.id || nav?.type!=='navigate' || history.state?.review) return;
  const instance=await instanceKey().catch(()=>'');
  if (!instance || !document.querySelector('#document h1')) return;
  save(instance,[{id:note.id,viewedAt:Date.now()},...visits(instance).filter(item=>item.id!==note.id)]);
}

let generation=0;
export async function recentItems() {
  const turn=++generation;
  const instance=await checkInstance();
  const list=visits(instance);
  if (!list.length) {save(instance,[]);return [];}
  const {items}=await api<{items:Candidate[]}>('/navigation/recent',{method:'POST',
    body:JSON.stringify({instance_id:instance,ids:list.map(v=>v.id)})});
  if (turn!==generation) return [];
  const ids=new Set(items.map(i=>i.id));
  save(instance,list.filter(v=>ids.has(v.id)));
  return items;
}

export function showRecent(root:HTMLElement) {
  const header=document.querySelector('main header')!;
  header.querySelector('h1')!.textContent='최근 열람';
  const clear=button('최근 열람 비우기',()=>{
    generation++;
    discard([storage]);
    void draw();
  });
  header.append(clear);
  let turn=0, expiry=0;
  async function draw() {
    window.clearTimeout(expiry);
    const id=++turn;
    root.textContent='최근 열람 확인 중…';
    clear.disabled=true;
    try {
      const items=await recentItems();
      const tree=items.length ? await getTree(true).catch(()=>undefined) : undefined;
      if (turn!==id) return;
      root.replaceChildren(el('p','현재 탭에서 30분 이내에 연 기록 · 최대 10개','muted'));
      if (!items.length) root.append(el('p','최근 열람한 기록이 없어요.'),link('전체 기록 보기','/notes/'));
      clear.disabled=!items.length;
      if (items.length) {
        const oldest=visits(await instanceKey()).at(-1);
        if (id!==turn) return;
        if (oldest) expiry=window.setTimeout(()=>void draw(),Math.max(1,oldest.viewedAt+lifetime-Date.now()));
      }
      for (const item of items) {
        const row=el('div','','entry');
        const a=noteLink(item.id,item.title);
        const path=tree && item.organization ? folderPath(tree,item.organization.folder_id) : '위치 확인 불가';
        row.append(a,el('div',path+' · '+item.category,'muted'));
        root.append(row);
      }
    } catch(error) {if (id===turn) failure(root,error,()=>void draw());}
  }
  window.addEventListener('pagehide',()=>{window.clearTimeout(expiry);turn++;generation++;root.replaceChildren();});
  window.addEventListener('pageshow',e=>{if (e.persisted) void draw();});
  window.addEventListener('archive-instance-changed',()=>{
    turn++;
    generation++;
    root.replaceChildren(button('서버가 바뀌었어요. 새로고침',()=>location.reload()));
  });
  void draw();
}
