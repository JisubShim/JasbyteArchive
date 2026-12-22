import { api, button, byId, el, failure, link } from './api';
import { change, choices, dialog, explain, folderPath, getTree, type Folder, type Tree } from './organization';

export function mountFolders() {
  const root = byId('folders');
  const expanded = new Set<string>();
  const count = byId('active-count');
  if (!document.querySelector('#editor[data-home]')) void api<{total:number}>('/documents?limit=1').then(result=>{
    count.textContent = result.total.toLocaleString();
  }).catch(()=>{ count.textContent = '—'; });

  function manage(tree:Tree, current?:Folder) {
    const {box,form,fields,message,busy} = dialog(current?'폴더 관리':'폴더 만들기');
    const name = el('input');
    name.setAttribute('aria-label','폴더 이름');
    name.placeholder = '폴더 이름';
    name.required = true;
    name.value = current?.name ?? '';
    const parent = el('select');
    parent.setAttribute('aria-label','상위 폴더');
    choices(parent,tree,'최상위',current?.id);
    parent.value = current?.parent_id ?? '';
    if (current) fields.append(el('p','현재 위치 · '+folderPath(tree,current.id),'muted'));
    fields.append(name,el('span','상위 폴더'),parent);
    const preview = el('small');
    function showPath() {
      preview.textContent = '저장할 위치 · '+(parent.value?folderPath(tree,parent.value)+' › ':'')+name.value.trim();
    }
    name.oninput = parent.onchange = showPath;
    fields.append(preview);
    showPath();

    const remove = button('폴더 삭제',()=>{
      if (current && confirm('‘'+current.name+'’ 폴더를 삭제할까요? 빈 폴더만 삭제됩니다.')) void submit(true);
    },'danger');
    if (current) fields.append(remove);
    async function submit(deleting:boolean) {
      if (name.disabled) return;
      if (!deleting && (parent.selectedIndex < 0 || parent.selectedOptions[0].disabled)) {
        message.textContent = '저장할 상위 폴더를 다시 선택하세요.';
        return;
      }
      busy(true);
      name.disabled = parent.disabled = remove.disabled = true;
      message.replaceChildren();
      try {
        const result = await change<{id:string}>('folders'+(current?'/'+current.id:''),
          deleting?'DELETE':current?'PUT':'POST',tree.revision,
          deleting?undefined:{name:name.value,parent_id:parent.value||null});
        box.close();
        const focus = deleting?current?.parent_id:result.id;
        if (parent.value) expanded.add(parent.value);
        await render(true, focus ?? '');
        window.dispatchEvent(new Event('organization-updated'));
      } catch (error) {
        message.textContent = explain(error);
        busy(false);
        name.disabled = parent.disabled = remove.disabled = false;
        const update = button('최신 상태 확인',async()=>{
          update.disabled = true;
          try {
            const fresh = await getTree(true);
            const previous = parent.value;
            choices(parent,fresh,'최상위',current?.id);
            parent.value = previous;
            tree = fresh;
            showPath();
            message.textContent = current?'최신 위치 · '+folderPath(tree,current.id)+' · 변경 내용을 다시 확인하세요.'
              :'현재 폴더 · '+(tree.folders.filter(f=>f.parent_id===(parent.value||undefined)).map(f=>f.name).join(', ')||'없음');
            await render();
            name.focus();
          } catch (err) { message.textContent = explain(err); }
        });
        message.append(update);
      }
    }
    form.onsubmit = e=>{ e.preventDefault(); void submit(false); };
    box.showModal();
    name.focus();
  }

  let generation = 0;
  async function render(refresh = false, focus?:string, toggled = false) {
    const seq = ++generation;
    try {
      const tree = await getTree(refresh);
      if (seq !== generation) return;
      const params = new URLSearchParams(location.search);
      const active = location.pathname === '/notes/' ? params.get('folder') : null;
      for (const id of toggled ? [] : [active,focus]) {
        let parent = tree.folders.find(f=>f.id===id)?.parent_id;
        while (parent) {
          expanded.add(parent);
          parent = tree.folders.find(f=>f.id===parent)?.parent_id;
        }
      }
      const title = el('div','','row between');
      const create = button('＋',()=>manage(tree));
      create.setAttribute('aria-label','폴더 만들기');
      title.append(el('strong','폴더'),create);
      root.replaceChildren(title);
      const treeList = el('div');
      root.append(treeList);
      function branch(parent?:string,depth=0) {
        for (const f of tree.folders.filter(f=>f.parent_id===parent).sort((a,b)=>a.order-b.order)) {
          const row = el('div','','folder-row');
          row.style.paddingInlineStart = Math.min(depth,4)*9+'px';
          const children = tree.folders.some(child=>child.parent_id===f.id);
          const open = expanded.has(f.id);
          const toggle = button(open?'▾':'▸',()=>{
            if (open) expanded.delete(f.id); else expanded.add(f.id);
            void render(false,f.id,true);
          });
          toggle.dataset.toggle = f.id;
          toggle.setAttribute('aria-expanded',String(open));
          toggle.setAttribute('aria-label',f.name+(open?' 접기':' 펼치기'));
          const a = link(f.name,'/notes/?folder='+f.id);
          a.dataset.folder = f.id;
          a.title = folderPath(tree,f.id);
          if (f.id===active) a.setAttribute('aria-current','page');
          const more = button('⋯',()=>manage(tree,f));
          more.setAttribute('aria-label',f.name+' 폴더 관리');
          row.append(children?toggle:el('span','◇','muted'),a,more);
          treeList.append(row);
          if (children && open) branch(f.id,depth+1);
        }
      }
      branch();
      if (!tree.folders.length) root.append(button('첫 폴더 만들기',()=>manage(tree),'textlink'));
      const none = link('폴더 없음','/notes/?folder=none');
      if (active==='none') none.setAttribute('aria-current','page');
      root.append(none);
      if (location.pathname==='/notes/') {
        const selected = params.has('recent')?'최근 열람':params.has('favorite')?'즐겨찾기':params.has('status')?'미정리':'전체 기록';
        for (const item of document.querySelectorAll<HTMLAnchorElement>('#nav > a')) {
          if (!active && item.dataset.section===selected) item.setAttribute('aria-current','page');
          else item.removeAttribute('aria-current');
        }
      }
      if (focus!==undefined) {
        const key = toggled?'toggle':'folder';
        (treeList.querySelector<HTMLElement>('[data-'+key+'="'+focus+'"]') ?? create).focus();
      }
    } catch (error) {
      if (seq===generation) {
        failure(root,error,()=>render(true));
        root.append(link('설정에서 확인','/settings/#backup'));
      }
    }
  }
  window.addEventListener('pageshow',event=>{if (event.persisted) void render(true);});
  window.addEventListener('organization-refresh',()=>void render());
  void render();
}
