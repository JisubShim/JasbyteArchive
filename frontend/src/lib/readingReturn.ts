import {restoreRelationPage} from './relations';
import {instanceKey} from './api';
import type {Note} from './notes';

const key='archive.return';
interface Place {
  token:string; instance:string; id:string; revision?:string;
  time:number; peer?:string; section?:string; y:number; page?:number;
}
function historyFor(instance:string):Place[] {
  const entries=JSON.parse(sessionStorage.getItem(key) ?? '[]');
  if (!Array.isArray(entries)) return [];
  const now=Date.now();
  return entries.filter(item=>item?.instance===instance && Number.isFinite(item.time) &&
    now>=item.time && now-item.time<1800000).slice(0,10);
}

export async function readingReturn(note:Note,root:HTMLElement,notice:HTMLElement) {
  const instance=await instanceKey().catch(()=>'');
  if (!instance) return;
  const capture=(target:HTMLElement)=>{
    const peer=target.closest<HTMLElement>('[data-peer]')?.dataset.peer;
    const section=Array.from(root.querySelectorAll<HTMLElement>('.markdown [id^="section-"]'))
      .filter(h=>h.getBoundingClientRect().top<=100).at(-1);
    const token=crypto.randomUUID();
    try {
      const page=Number(target.closest<HTMLElement>('#relations')?.dataset.page);
      const entry={token,instance,id:note.id,revision:note.revision,time:Date.now(),peer,
        section:section?.id,y:window.scrollY,page:page || undefined};
      sessionStorage.setItem(key,JSON.stringify([entry,...historyFor(instance).slice(0,9)]));
      history.replaceState({...history.state,returnKey:token},'');
    } catch { /* The browser still has its native back action. */ }
  };
  root.addEventListener('click',e=>{
    if (e.target instanceof HTMLElement && e.target.closest('[data-peer]')) capture(e.target);
  });
  window.addEventListener('archive-open-detail',event=>capture((event as CustomEvent<HTMLElement>).detail));
  const token=history.state?.returnKey;
  if (!token) return;
  history.replaceState({...history.state,returnKey:null},'');
  try {
    const entries=historyFor(instance);
    const data=entries.find(item=>item.token===token && item.id===note.id);
    if (!data) return;
    sessionStorage.setItem(key,JSON.stringify(entries.filter(item=>item.token!==token)));
    if (data.revision!==note.revision) {
      notice.textContent='기록이 바뀌어 처음부터 열었어요.';
      window.scrollTo(0,0);
      return;
    }
    const panel=root.querySelector<HTMLElement>('#relations');
    if (panel && data.peer && data.page && Number.isSafeInteger(data.page) && data.page>1)
      await restoreRelationPage(panel,data.page);
    const peer=Array.from(root.querySelectorAll<HTMLElement>('[data-peer]')).find(a=>a.dataset.peer===data.peer);
    const heading=typeof data.section==='string' && /^section-\d+$/.test(data.section)
      ?document.getElementById(data.section):null;
    const target=peer ?? heading ?? root.querySelector('h1');
    if (target) {
      if (!target.matches('a')) target.tabIndex=-1;
      target.focus({preventScroll:true});
    }
    if (Number.isFinite(data.y)) window.scrollTo(0,data.y);
    peer?.scrollIntoView({block:'nearest'});
  } catch { /* No restoration from a damaged or unavailable tab store. */ }
}
