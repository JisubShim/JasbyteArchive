import { api, button, el, RequestError } from './api';

export interface Folder { id:string; name:string; parent_id?:string; order:number }
export interface Tree { revision:string; present:boolean; folders:Folder[] }
export interface Assignment { revision:string; favorite:boolean; folder_id?:string }

let pending:Promise<Tree>|undefined;
export function getTree(refresh = false) {
  if (!pending || refresh) pending = api<Tree>('/organization').catch(error => {
    pending = undefined;
    throw error;
  });
  return pending;
}

export function folderPath(tree:Tree, id?:string):string {
  if (!id) return '폴더 없음';
  const names:string[] = [];
  while (id) {
    const folder = tree.folders.find(f => f.id === id);
    if (!folder || names.length >= 8) return '위치 확인 필요';
    names.unshift(folder.name);
    id = folder.parent_id;
  }
  return names.join(' › ');
}

export function choices(select:HTMLSelectElement, tree:Tree, first:string, exclude?:string) {
  select.replaceChildren(new Option(first,''));
  function add(parent?:string, blocked = false) {
    const children = tree.folders.filter(f=>f.parent_id === parent).sort((a,b)=>a.order-b.order);
    for (const f of children) {
      const disabled = blocked || f.id === exclude;
      const option = new Option(folderPath(tree,f.id) + (disabled?' (자신 또는 하위 폴더)':''),f.id);
      option.disabled = disabled;
      select.add(option);
      add(f.id,disabled);
    }
  }
  add();
}

export function change<T>(path:string, method:string, revision:string, payload?:unknown) {
  return api<T>('/organization/' + path, {
    method, headers:{'If-Match':'"' + revision + '"'}, body:JSON.stringify(payload)
  });
}

export function explain(error:unknown) {
  const reasons:Record<string,string> = {
    FOLDER_NOT_EMPTY:'하위 폴더와 기록을 먼저 옮겨 주세요. 보관·휴지통이나 누락된 기록도 확인하세요.',
    FOLDER_NAME_TAKEN:'같은 위치에 이 이름이 있어요. 다른 이름을 입력하세요.',
    FOLDER_CYCLE:'자신이나 하위 폴더 안으로 옮길 수 없어요.',
    INVALID_INPUT:'폴더는 최대 8단계, 500개입니다. 이름은 1~60자로 경로 구분자 없이 입력하세요.',
    ORGANIZATION_CHANGED:'다른 창에서 정리 정보를 변경했어요. 최신 위치를 확인하고 다시 선택하세요.',
    DOCUMENT_CHANGED:'원본이 바뀌었어요. 문서를 다시 열어 확인하세요.',
    NOT_FOUND:'이 기록이나 폴더를 사용할 수 없어요. 목록을 다시 확인하세요.',
  };
  return error instanceof RequestError ? reasons[error.code] ?? error.message
    : '저장 여부를 확인할 수 없어요. 다시 시도하기 전에 최신 상태를 확인하세요.';
}

export function dialog(title:string) {
  const box = el('dialog','','organization-dialog');
  box.setAttribute('aria-label',title);
  const form = el('form','','stack');
  const message = el('div','','error');
  message.setAttribute('role','alert');
  const save = el('button','확인','primary');
  const actions = el('div','','row');
  const cancel = button('취소',()=>box.close());
  actions.append(cancel,save);
  const fields = el('div','','stack');
  form.append(el('h2',title),fields,message,actions);
  box.append(form);
  document.body.append(box);
  box.onclose = () => box.remove();
  box.oncancel = event => { if (save.disabled) event.preventDefault(); };
  form.onkeydown = e => { if (e.isComposing && e.key === 'Enter') e.preventDefault(); };
  function busy(active:boolean) {
    save.disabled = cancel.disabled = active;
    save.textContent = active?'저장 중…':'확인';
  }
  return {box,form,message,fields,busy,save};
}
