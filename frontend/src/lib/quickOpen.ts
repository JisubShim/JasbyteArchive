import {button,checkInstance,el,RequestError} from './api';
import {detail} from './notes';
import {recentItems} from './recent';
import {titlePicker} from './titlePicker';
import {markdown} from './markdown';

function preview(parent:HTMLDialogElement,title:string,body:string) {
  const box=el('dialog','','organization-dialog quick-reader');
  box.setAttribute('aria-label','기록 미리보기');
  const close=button('후보로 돌아가기',()=>box.close());
  const content=el('div','','markdown');
  markdown(content,body,{inertLinks:true});
  for (const heading of content.querySelectorAll('[id]')) heading.removeAttribute('id');
  box.append(close,el('h2',title),content);
  document.body.append(box);
  parent.addEventListener('close',()=>box.close(),{once:true});
  box.onclose=()=>{
    box.remove();
    parent.querySelector('input')?.focus({preventScroll:true});
  };
  box.showModal();
  close.focus();
}

function checkpoint(origin:HTMLElement) {
  const x=scrollX,y=scrollY;
  const top=origin.scrollTop,left=origin.scrollLeft;
  const field=origin instanceof HTMLTextAreaElement || origin instanceof HTMLInputElement ? origin : null;
  const start=field?.selectionStart,end=field?.selectionEnd,direction=field?.selectionDirection;
  return ()=>{
    if (!origin.isConnected) return;
    origin.focus({preventScroll:true});
    if (field && start!=null && end!=null) field.setSelectionRange(start,end,direction ?? undefined);
    origin.scrollTop=top;
    origin.scrollLeft=left;
    window.scrollTo(x,y);
  };
}

export function bindQuickOpen(trigger:HTMLButtonElement) {
  let last:HTMLElement|undefined;
  let restore:(()=>void)|undefined;
  let composing=false;
  const menu=document.querySelector<HTMLButtonElement>('#menu')!;
  const status=el('small');
  status.setAttribute('role','status');
  trigger.after(status);
  document.addEventListener('compositionstart',()=>{composing=true;});
  document.addEventListener('compositionend',()=>{composing=false;});
  document.addEventListener('focusin',event=>{
    const target=event.target;
    if (target instanceof HTMLElement && target.closest('main') && !target.closest('dialog')) {
      last=target;
      restore=undefined;
    }
  });
  function capture() {
    const target=document.activeElement;
    if (target instanceof HTMLElement && target.closest('main')) {
      last=target;
      restore=checkpoint(target);
    }
  }
  menu.addEventListener('pointerdown',capture);
  trigger.addEventListener('pointerdown',capture);
  trigger.onclick=()=>{
    if (composing || document.querySelector('dialog[open]')) return;
    const form=document.querySelector<HTMLFormElement>('#editor');
    if (form?.getAttribute('aria-busy')==='true' || form?.querySelector('#cancel[inert],#body[readonly]')) {
      status.textContent='저장 또는 이미지 준비가 끝나면 다시 열어 주세요.';
      return;
    }
    status.textContent='';
    const editing=form && (!form.hasAttribute('data-home') || form.dataset.dirty ||
      form.querySelector<HTMLTextAreaElement>('#body')?.value);
    const origin=last?.isConnected ? last : trigger;
    const resume=restore ?? checkpoint(origin);
    restore=undefined;
    if (origin!==trigger) menu.setAttribute('aria-expanded','false');
    const box=titlePicker({heading:'빠른 열기',initial:recentItems,empty:'최근 열람',
      noItems:'최근 열람한 기록이 없어요. 제목을 입력하세요.',
      choose:async(item,dialog)=>{
        await checkInstance();
        if (!dialog.open) return;
        const {note}=await detail(item.id);
        if (!dialog.open) return;
        if (note.status==='archived' || note.title!==item.title)
          throw new RequestError(409,'CHANGED','기록이 바뀌었어요. 목록을 다시 확인하세요.');
        if (editing) {
          preview(dialog,note.title,note.body);
          return;
        }
        window.dispatchEvent(new CustomEvent('archive-open-detail',{detail:origin}));
        location.assign('/notes/view/?id='+encodeURIComponent(item.id));
      }});
    box.addEventListener('close',resume,{once:true});
  };
  window.addEventListener('pagehide',()=>{
    document.querySelector<HTMLDialogElement>('.title-picker')?.close();
    document.querySelector<HTMLDialogElement>('.quick-reader')?.close();
  });
  window.addEventListener('archive-instance-changed',()=>{
    document.querySelector<HTMLDialogElement>('.quick-reader')?.close();
    document.querySelector<HTMLDialogElement>('.title-picker')?.close();
    status.textContent='서버가 바뀌었어요. 입력을 보관한 뒤 새로고침하세요.';
  });
}
