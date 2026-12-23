import { api, button, el, failure, request, RequestError } from './api';

export type Project = {id:string; names:string[]; registration?:string};
type Entry = {id:string; names:string[]; auto:boolean; watch:boolean; unavailable:boolean};
type Registry = {
  version:string; entries:Entry[]; projects:Project[]; remember:boolean; last?:string; focus?:string;
};
const endpoint = '/harness/connections/';
const title = (p:Project|Entry)=>p.names.join(' + ');
function option(text:string,value:boolean) {
  const label = el('label');
  const box = el('input');
  box.type = 'checkbox';
  box.checked = value;
  label.append(box,document.createTextNode(text));
  return {label,box};
}

export function connections(root:HTMLDetailsElement,run:(action:string,id?:string)=>void) {
  let registry:Registry | undefined;
  let warning:unknown;
  let notice = '';
  const pending = new Set<string>();
  const failed = new Map<string,string>();
  const saved = (project?:Project)=>registry?.entries.find(e=>e.id===project?.registration);

  async function fetchList(action?:string) {
    let projects:Project[] = [];
    let data:Registry | undefined;
    let error:unknown;
    if (action) {
      data = await api<Registry>(endpoint+action,{method:'POST'});
    } else {
      const response = await request('/harness');
      projects = await response.json();
      if (response.headers.get('X-Jasbyte-Connections')==='1') {
        try {
          data = await api<Registry>(endpoint+'open',{method:'POST'});
        } catch (e) {
          if (e instanceof RequestError && [401,403].includes(e.status)) throw e;
          error = e;
        }
      }
    }
    return {data,projects:data?.projects ?? projects,error};
  }
  function apply(result:Awaited<ReturnType<typeof fetchList>>,action?:string) {
    registry = result.data;
    warning = result.error;
    for (const id of pending) if (!result.projects.some(p=>p.id===id)) {
      pending.delete(id);
      failed.delete(id);
    }
    if (action?.startsWith('save/') && registry?.focus) {
      pending.delete(registry.focus);
      failed.delete(registry.focus);
    }
    notice = action?.startsWith('save/') ? '연결 설정을 저장했어요.' :
      action?.startsWith('forget/') ? '등록을 삭제했어요. 프로젝트 파일과 분석 이력은 유지됩니다.' : '';
    if (warning || registry?.entries.some(e=>e.unavailable) ||
        (!result.projects.length && registry?.entries.length)) root.open = true;
    return registry?.focus ?? (registry?.remember
      ? result.projects.find(p=>p.registration && p.registration===registry?.last)?.id : undefined);
  }
  // Only a picker result or an explicit mapping change can initiate a save.
  // Polling, restoring and merely visiting an older temporary connection must stay read-only.
  async function persist(project:Project, ticket?:string) {
    const data = registry;
    if (!data) return;
    pending.add(project.id);
    failed.delete(project.id);
    if (!ticket) return;
    const entry = saved(project);
    const flags = Number(entry?.auto ?? true) + 2*Number(entry?.watch ?? false) + 4*Number(data.remember);
    const action = ['save',data.version,project.id,ticket,flags].join('/');
    try {
      const result = await fetchList(action);
      if (registry !== data) return;
      const updated = result.projects.find(p=>p.id===project.id);
      if (!updated?.registration) throw new Error();
      project.registration = updated.registration;
      apply(result,action);
      pending.delete(project.id);
      notice = '연결과 설정을 자동 저장했어요.';
    } catch (error) {
      if (registry !== data) return;
      failed.set(project.id, error instanceof RequestError ? error.message : '서버 응답을 확인할 수 없어요.');
    }
  }
  function reset() {
    registry = undefined;
    warning = undefined;
    notice = '';
    root.hidden = true;
    root.open = false;
    root.replaceChildren();
  }
  function show(project?:Project,ticket?:string) {
    root.replaceChildren();
    root.hidden = !warning && !registry;
    if (root.hidden) return;
    const data = registry;
    const summary = el('summary','프로젝트 등록');
    root.append(summary);
    if (!data) {
      const alert = el('div');
      failure(alert,warning,()=>run(''));
      root.append(alert);
      return;
    }
    const entry = saved(project);
    const changed = project && (pending.has(project.id) || (entry &&
      (!ticket || JSON.stringify(entry.names)!==JSON.stringify(project.names))));
    const problem = project && failed.get(project.id);
    summary.append(el('span','등록 '+data.entries.length+'개'+
      (project ? changed ? ' · 현재 설정 저장 필요' : entry ? ' · 현재 프로젝트 저장됨' : ' · 현재 연결은 임시' : ''),'hp-badge'));
    if (changed) {
      root.open = true;
      const reason = problem ? '자동 저장 실패 · '+problem :
        ticket ? '현재 연결을 저장하려면 아래 저장 버튼을 누르세요.' :
        '폴더 대응과 선언 선택을 마쳐야 현재 설정을 저장할 수 있어요.';
      root.append(el('p',reason+' 재시작하면 마지막으로 저장한 설정만 복원돼요.','h-alert'));
    }
    if (notice) {
      const status = el('p',notice,'hp-ok');
      status.setAttribute('role','status');
      root.append(status);
      notice = '';
    }
    if (project) {
      const form = el('div','','hp-form');
      const auto = option('새 세션에서 자동 연결',entry?.auto ?? true);
      const watch = option('선택 시 1분 자동 확인',entry?.watch ?? false);
      const remember = option('마지막 등록 프로젝트 기억',data.remember);
      const save = button(entry?'등록 설정 저장':'프로젝트 등록 저장',()=>{
        if (!ticket) return;
        const flags = Number(auto.box.checked)+2*Number(watch.box.checked)+4*Number(remember.box.checked);
        run(['save',data.version,project.id,ticket,flags].join('/'),project.id);
      },'primary');
      save.disabled = !ticket;
      if (entry && ticket && !changed) {
        for (const item of [auto,watch,remember]) item.box.onchange = ()=>save.click();
      }
      const options = el('div','','row');
      options.append(auto.label,watch.label,remember.label);
      const header = el('div','','row between');
      header.append(el('strong',title(project)),save);
      form.append(header,options);
      form.append(el('small',ticket ?
        (entry && !changed ? '옵션 변경은 바로 저장해요. ' : '현재 폴더와 선언 대응을 함께 저장해요. ')+
        '마지막 프로젝트 기억은 전체 등록에 적용됩니다.' :
        '분석이 끝나면 저장할 수 있어요. 선언이 있다면 선택과 폴더 대응을 먼저 확인하세요.','muted'));
      root.append(form);
    }
    if (!project && !data.entries.length)
      root.append(el('p','프로젝트를 연결하면 여기에 등록 목록이 표시돼요.'));
    if (data.entries.length) {
      const list = el('ul');
      for (const item of data.entries) {
        const connected = data.projects.find(p=>p.registration===item.id);
        const row = el('li','','row between');
        const info = el('div');
        const state = connected ? '연결됨' : item.unavailable ? '재연결 필요' : '연결 해제됨';
        info.append(el('strong',title(item)),el('small',[state,item.auto?'자동 연결':'수동 연결',
          item.watch?'1분 자동 확인':'',item.id===data.last?'마지막 선택':''].filter(Boolean).join(' · '),'muted'));
        const actions = el('div','','row');
        if (!connected) actions.append(button('다시 연결',()=>run('restore/'+data.version+'/'+item.id)));
        actions.append(button('등록 삭제',()=>{
          if (window.confirm(title(item)+' 등록을 삭제하고 관련 연결을 해제할까요? 프로젝트 파일과 이력은 남습니다.'))
            run('forget/'+data.version+'/'+item.id,project?.id);
        },'hp-remove'));
        row.append(info,actions);
        if (item.unavailable) row.append(el('p','폴더·선언과 중복 연결을 확인하세요. 이동하거나 교체했다면 기존 등록을 삭제하고 폴더를 다시 선택하세요.','h-alert'));
        list.append(row);
      }
      root.append(list,el('p','연결 해제는 이번 세션에만 적용돼요. 다음부터 자동으로 열지 않으려면 새 세션에서 자동 연결을 해제하세요.','muted'));
    }
    root.append(el('p','폴더 경로와 설정은 이 Windows 계정으로 보호해 앱 데이터에 저장합니다. 같은 브라우저 프로필에서만 복원돼요. 사이트 데이터를 지우거나 쿠키가 만료되면 재등록이 필요해요.','muted'));
  }
  function select(project:Project) {
    if (registry?.remember && saved(project) && project.registration!==registry.last)
      return 'last/'+registry.version+'/'+project.id;
  }
  return {fetchList,apply,show,reset,select,persist,managed:(p:Project)=>!!saved(p)||pending.has(p.id),
    watch:(project?:Project)=>saved(project)?.watch ?? false};
}
