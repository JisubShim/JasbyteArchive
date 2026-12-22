import { button, el, link } from './api';
import { detail, type Summary } from './notes';
import { change, choices, dialog, explain, folderPath, getTree, type Assignment } from './organization';

export function organizationActions(note:Summary, changed?:()=>void) {
  const root = el('div','','org-actions');
  const tools = el('div','','row');
  const path = el('small');
  const message = el('div');
  message.setAttribute('role','status');
  root.append(tools,message);
  const star = button('',()=>void assign('favorite'),'note-star');
  const move = button('폴더 이동',()=>void choose(),'note-move');
  move.setAttribute('aria-label',note.title+' 폴더 이동');
  let busy = false;

  async function refresh() {
    const latest = await getTree(true);
    window.dispatchEvent(new Event('organization-refresh'));
    return latest;
  }

  async function paint() {
    const item = note.organization;
    tools.replaceChildren(path);
    if (!item || !note.revision) {
      path.textContent = '위치 확인 불가';
      return;
    }
    star.setAttribute('aria-pressed',String(item.favorite));
    star.setAttribute('aria-label',note.title+' 즐겨찾기');
    star.textContent = item.favorite?'★':'☆';
    if (note.status !== 'archived') tools.append(star,move);
    else if (item.favorite) tools.append(el('span','★ 즐겨찾기','badge'));
    try {
      const tree = await getTree();
      path.textContent = tree.revision === item.revision ? folderPath(tree,item.folder_id) : '위치 갱신 필요';
    } catch { path.textContent = '위치 확인 불가'; }
  }

  async function reread() {
    const {note:fresh} = await detail(note.id);
    if (fresh.revision !== note.revision || !fresh.organization) {
      message.replaceChildren(link('변경된 문서 다시 열기','/notes/view/?id='+note.id,'textlink'));
      return false;
    }
    note.organization = fresh.organization;
    await refresh();
    await paint();
    return true;
  }

  async function assign(kind:'favorite'|'placement', folder?:string, box?:HTMLDialogElement) {
    if (busy || !note.organization) return;
    busy = star.disabled = move.disabled = true;
    const target = box?.querySelector<HTMLElement>('[role="alert"]') ?? message;
    target.textContent = '저장 중…';
    const value = kind==='favorite'?{favorite:!note.organization.favorite}:{folder_id:folder||null};
    try {
      note.organization = await change<Assignment>('documents/'+note.id+'/'+kind,'PUT',
        note.organization.revision,{document_revision:note.revision,...value});
    } catch(error) {
      const check = button('최신 상태 확인',async()=>{
        check.disabled = true;
        try {
          if (!await reread()) { box?.close(); return; }
          const item = note.organization!;
          const current = folderPath(await getTree(),item.folder_id);
          target.textContent = '현재 위치 · '+current+(item.favorite?' · 즐겨찾기':' · 별표 없음')+' · 다시 선택하세요.';
          if (box) {
            const select = box.querySelector('select')!;
            choices(select,await getTree(),'폴더 없음');
            select.value = folder ?? '';
          }
        } catch (err) { target.textContent = explain(err); }
      });
      target.replaceChildren(el('span',explain(error),'error'),check);
      return;
    } finally {
      busy = star.disabled = move.disabled = false;
    }
    box?.close();
    message.textContent = kind==='placement'?'위치를 변경했어요.':'즐겨찾기를 변경했어요.';
    try { await refresh(); }
    catch { message.textContent = '저장 완료 · 위치를 다시 확인하세요.'; }
    if (changed) changed();
    else {
      await paint();
      (kind==='placement'?move:star).focus({preventScroll:true});
    }
  }

  async function choose() {
    if (busy || !note.organization) return;
    try {
      const tree = await getTree();
      const {box,form,fields,busy:setBusy} = dialog('폴더 이동');
      const select = el('select');
      select.setAttribute('aria-label','이동할 폴더');
      choices(select,tree,'폴더 없음');
      select.value = note.organization.folder_id ?? '';
      fields.append(el('strong',note.title),el('p','현재 위치 · '+folderPath(tree,note.organization.folder_id)),select);
      form.onsubmit = async event=>{
        event.preventDefault();
        if (select.selectedIndex<0) return;
        setBusy(true);
        select.disabled = true;
        try { await assign('placement',select.value,box); }
        finally { setBusy(false); select.disabled = false; }
      };
      box.showModal();
      select.focus();
    } catch (error) {
      message.replaceChildren(el('span',explain(error),'error'),button('다시 확인',()=>void paint()));
    }
  }

  void paint();
  if (!changed) window.addEventListener('organization-updated',()=>{
    void reread().catch(error=>{message.textContent=explain(error);});
  });
  return root;
}
