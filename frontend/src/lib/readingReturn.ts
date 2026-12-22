import {instanceKey} from './api';
import type {Note} from './notes';

const key='archive.return';

export async function readingReturn(note:Note,root:HTMLElement,notice:HTMLElement) {
  const instance=await instanceKey().catch(()=>'');
  if (!instance) return;
  const capture=(target:HTMLElement)=>{
    const peer=target.closest<HTMLElement>('[data-peer]')?.dataset.peer;
    const section=Array.from(root.querySelectorAll<HTMLElement>('.markdown [id^="section-"]'))
      .filter(h=>h.getBoundingClientRect().top<=100).at(-1);
    const token=crypto.randomUUID();
    try {
      sessionStorage.setItem(key,JSON.stringify({token,instance,id:note.id,revision:note.revision,
        time:Date.now(),peer,section:section?.id,y:window.scrollY}));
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
    const data=JSON.parse(sessionStorage.getItem(key) ?? 'null');
    if (data?.token!==token) return;
    sessionStorage.removeItem(key);
    const age=Date.now()-data.time;
    if (data.instance!==instance || data.id!==note.id || !Number.isFinite(age) || age<0 || age>=1800000) return;
    if (data.revision!==note.revision) {
      notice.textContent='기록이 바뀌어 처음부터 열었어요.';
      window.scrollTo(0,0);
      return;
    }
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
