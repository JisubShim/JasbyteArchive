import { api, byId, RequestError } from './api';
import type { Project } from './project-connections';

type State = {active:boolean; id?:string; until?:string};

export function mcpPanel(select:HTMLSelectElement) {
  const panel = byId<HTMLDetailsElement>('mcp-panel');
  const badge = byId('mcp-state');
  const status = byId('mcp-status');
  const enable = byId<HTMLButtonElement>('mcp-enable');
  const disable = byId<HTMLButtonElement>('mcp-disable');
  let projects:Project[] = [];
  let version = 0;
  let timer:number | undefined;

  async function update(method = 'GET') {
    window.clearTimeout(timer);
    const current = ++version;
    enable.disabled = disable.disabled = true;
    const picked = projects.find(p=>p.id===select.value);
    if (!picked) { panel.hidden = true; return; }
    try {
      const path = '/mcp' + (method === 'POST' ? '/' + picked.id : '');
      const result = await api<State>(path,{method});
      if (current !== version) return;
      if (typeof result.active !== 'boolean') { panel.hidden = true; return; }
      panel.hidden = false;
      const target = projects.find(p=>p.id===result.id);
      const name = target?.names[0];
      const until = result.until && new Date(result.until).toLocaleTimeString();
      badge.textContent = result.active ? 'MCP 켜짐 · ' + (name ?? '다른 창') : 'MCP 조회 꺼짐';
      status.textContent = result.active
        ? target ? `“Jasbyte에서 ${name} 프로젝트의 작업 규칙을 찾아줘”라고 요청해 보세요. ${until}까지 · 요청당 약 50초 안에 확인하세요.`
          : '다른 창에서 켠 조회는 그 창에서 끌 수 있어요.'
        : '먼저 아래에서 클라이언트를 등록한 뒤 조회를 켜세요.';
      enable.textContent = result.active ? '이 프로젝트로 변경' : '이 프로젝트로 30분 켜기';
      enable.hidden = result.active && (!target || target.id === picked.id);
      disable.hidden = !target;
      enable.disabled = disable.disabled = false;
    } catch (error) {
      if (current !== version) return;
      if (method==='GET' && error instanceof RequestError && error.status===404) { panel.hidden=true; return; }
      panel.hidden = false;
      badge.textContent = 'MCP 상태 확인 필요';
      status.textContent = '상태를 확인할 수 없어요. 자동으로 다시 확인합니다. 즉시 중단하려면 트레이에서 앱을 종료하세요.';
    }
    timer = window.setTimeout(()=>void update(), 15000);
  }
  enable.onclick = ()=>void update('POST');
  disable.onclick = ()=>void update('DELETE');
  return { sync(list:Project[]) { projects=list; void update(); } };
}
