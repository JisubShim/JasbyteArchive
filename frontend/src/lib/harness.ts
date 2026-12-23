import { api, button, byId, el, failure, RequestError } from './api';
import { fileWorkspace, type HarnessFile } from './harness-files';
import { connection, type Convention } from './harness-connection';
import { comparisonView, type Comparison } from './harness-comparison';
import { record, type HistoryLog } from './harness-history';
import { historyPanel } from './harness-monitor';
import { archivePanel, syncArchive, type ArchiveState } from './harness-archive';
import { dashboard } from './harness-dashboard';
import { connections, type Project } from './project-connections';
import { mcpPanel } from './mcp-panel';
import type { Caption } from './harness-layout';
import { sections, type Workflow } from './harness-sections';
import { workflow } from './harness-workflow';
import { artifacts } from './harness-artifacts';
import { graph } from './harness-graph';
import { inspectReferences, type Candidate } from './harness-references';

type Item = {
  id: number; root: number; path: string; kind: string; status: string;
  incomplete: boolean; skill_location?: string;
};
type Edge = { from: number; to: number; reason: string; line: number; candidates?:Candidate[] };
export type Report = {
  nodes: Item[]; edges: Edge[]; partial: boolean; unprocessed: number; reasons: string[];
  convention?: Convention; comparison?:Comparison;
  workflow?:Workflow;
  documents?:HarnessFile[];
  captions?:Record<number,Caption>;
  archive?:ArchiveState;
  connection_ticket?:string;
  budget?:{files:number; file_limit:number; probes:number; probe_limit:number; skipped_references:number};
};
const kinds: Record<string, string> = {
  tool:'AI 도구', instruction:'지침', skill:'스킬', rule:'규칙', spec:'명세',
  check:'스크립트', document:'문서', scope:'읽기 범위',
};
const states: Record<string, string> = {
  entry:'프로젝트 기준', found:'발견', missing:'참조 누락', empty:'빈 파일',
  limit:'한도 초과', unknown:'읽기 미확인', blocked:'접근 차단', outside:'범위 밖', unverified:'실행 미확인',
  ambiguous:'확인 필요 · 후보 여러 개', review:'확인 필요 · 경로 불명확', unbound:'폴더 미연결',
};

function stateOf(item: Item) {
  return [item.skill_location, states[item.status], item.incomplete ? '연결 분석 미완료' : ''].filter(Boolean).join(' · ');
}

function title(item: Item) {
  const parts = item.path.split('/');
  return parts.at(-1)!;
}

function explore(root: HTMLElement, project: Project, data: Report, workspace?:Workspace) {
  const { nodes, edges } = data;
  const bar = el('div', '', 'row between');
  const tabs = el('div', '', 'row h-tabs');
  tabs.setAttribute('role', 'group');
  tabs.setAttribute('aria-label', '도구 선택');
  const summary = el('p', '', 'muted');
  bar.append(tabs, summary);
  const main = el('div', '', 'h-main');
  const list = el('div', '', 'h-list');
  const map = el('section', '', 'h-map');
  map.setAttribute('aria-label', '선택한 항목의 연결도');
  const search = el('input');
  search.type = 'search';
  search.placeholder = '경로·종류·상태 찾기';
  search.setAttribute('aria-label', '항목 찾기');
  const directory = el('div', '', 'h-directory');
  directory.append(search, list);
  main.append(directory, map);
  root.replaceChildren(bar);
  if (data.partial) {
    const affected = nodes.filter(n => n.incomplete).length;
    root.append(el('p', '프로젝트 전체 부분 분석 · ' + data.reasons.join(' / ') +
      ' · 연결 분석 미완료 ' + affected + '개 (대기 문서 ' + data.unprocessed + '개 포함)', 'h-alert'));
  }
  root.append(main, el('p', '선택한 폴더의 파일 기준입니다. 실제 세션 적용이나 검사 통과 여부는 확인하지 않습니다.', 'muted'));
  let visible: Item[] = [];
  let links: Edge[] = [];
  const parents = new Map<number, number>();
  const trail = el('div', '', 'row h-trail');
  trail.setAttribute('role', 'group');
  trail.setAttribute('aria-label', '대표 연결 경로');
  root.insertBefore(trail, main);
  let selected = -1;

  function showList() {
    list.replaceChildren();
    const query = search.value.trim().toLowerCase();
    for (const item of visible) {
      const kind = kinds[item.kind];
      const state = stateOf(item);
      if (query && ![kind, state, item.path].some(value => value.toLowerCase().includes(query))) continue;
      const row = button('', () => focus(item), 'h-item');
      row.dataset.id = String(item.id);
      row.dataset.state = item.status;
      row.setAttribute('aria-pressed', String(selected === item.id));
      row.append(el('small', kind + ' · ' + state), el('strong', title(item)));
      if (item.root >= 0) row.append(el('small', relative(item)));
      list.append(row);
    }
    if (!list.childElementCount) list.append(el('p', '일치하는 항목이 없어요.', 'muted'));
  }

  function relative(item: Item) {
    if (item.status === 'review' || item.status === 'ambiguous') return '원문 표기 · ' + item.path;
    return (project.names.length > 1 ? project.names[item.root] + ' / ' : '') + item.path;
  }

  function focus(item: Item, move = true) {
    selected = item.id;
    const path = [selected];
    while (parents.has(path[0])) path.unshift(parents.get(path[0])!);
    trail.replaceChildren();
    for (const id of path) {
      if (trail.childElementCount) trail.append(el('span', '→'));
      const target = nodes[id];
      const step = id === selected ? el('strong', title(target)) : button(title(target), () => focus(target));
      step.title = target.root < 0 ? target.path : relative(target);
      trail.append(step);
    }
    for (const row of list.querySelectorAll<HTMLButtonElement>('button'))
      row.setAttribute('aria-pressed', String(row.dataset.id === String(selected)));
    const center = el('div', '', 'h-focus');
    center.dataset.state = item.status;
    const heading = el('h2', title(item));
    heading.tabIndex = -1;
    center.append(el('small', kinds[item.kind] + ' · ' + stateOf(item)), heading);
    if (item.root >= 0) center.append(el('code', relative(item)));
    if (workspace && ['empty','found'].includes(item.status)) center.append(button('문서 열기',()=>workspace.openPath(item.root,item.path)));
    if (item.status === 'missing') center.append(el('p', '참조한 위치에 파일이 없어요. 이동 또는 삭제 여부를 확인하세요.'));
    if (item.status === 'outside') center.append(el('p', '허용한 폴더나 지원하는 경로 범위를 벗어나 읽지 않았어요.'));
    if (item.status === 'unverified') center.append(el('p', '파일의 존재만 확인했어요. 스크립트는 실행하지 않았습니다.'));
    if (item.status === 'ambiguous') center.append(el('p', '여러 위치에 같은 경로가 있어요. 참조한 문서의 행과 기준 폴더를 확인하세요.'));
    if (item.status === 'review') center.append(el('p', '코드 표기만으로 대상 파일을 특정할 수 없어요. 예시나 설치 예정 경로인지 확인하세요.'));
    if (item.incomplete) center.append(el('p', '분석 제한으로 일부 연결이 표시되지 않을 수 있어요.'));
    if (item.skill_location) {
      if (item.skill_location === '참조 원본') {
        const locations = nodes.filter(n => n.skill_location && n.skill_location !== '참조 원본' &&
          n.path.split('/').at(-2)?.toLowerCase() === item.path.split('/').at(-2)?.toLowerCase()).map(n => relative(n));
        center.append(el('p', locations.length ? '같은 이름의 설치 파일 · ' + locations.join(' / ')
          : '분석한 프로젝트 설치 위치에서 같은 이름의 스킬을 찾지 못했어요.'));
      }
      center.append(el('p', '세션 적용 미확인 · 전역 설정과 실제 호출 기록은 읽지 않습니다.'));
    }
    map.replaceChildren();
    function branch(incoming: boolean) {
      const related = links.filter(edge => (incoming ? edge.to : edge.from) === selected);
      if (!related.length) return;
      const group = el('div', '', incoming ? 'h-before' : 'h-after');
      group.append(el('h3', (incoming ? '들어오는 연결' : '다음 연결') + ' · ' + related.length));
      const cards = el('div', '', 'h-branches');
      for (const edge of related) {
        const target = nodes[incoming ? edge.from : edge.to];
        const card = button('', () => focus(target), 'h-item');
        card.dataset.state = target.status;
        card.append(el('strong', (incoming ? '↑ ' : '↓ ') + title(target)),
          el('small', edge.reason + (edge.line ? ' · ' + edge.line + '행' : '')),
          el('small', stateOf(target)));
        if (target.root >= 0) card.append(el('small', relative(target)));
        const inspection = inspectReferences(data,project.names,edge);
        if (inspection) {
          const group = el('div','','hr-branch');
          group.append(card,inspection);
          cards.append(group);
        } else cards.append(card);
      }
      group.append(cards);
      map.append(group);
    }
    branch(true);
    map.append(center);
    branch(false);
    if (move) heading.focus();
  }

  function filter(tool: number) {
    // Follow only outgoing evidence. A shared document does not imply access to the other tool's parents.
    const included = new Set(tool < 0 ? [0, 1] : [tool]);
    parents.clear();
    for (const from of included)
      for (const edge of edges) {
        if (edge.from !== from || included.has(edge.to)) continue;
        parents.set(edge.to, from);
        included.add(edge.to);
      }
    links = edges.filter(edge => included.has(edge.from));
    visible = nodes.filter(item => included.has(item.id) && (item.kind !== 'tool' || links.some(e => e.from === item.id)));
    for (const tab of tabs.querySelectorAll<HTMLButtonElement>('button'))
      tab.setAttribute('aria-pressed', String(tab.dataset.tool === String(tool)));
    const files = visible.filter(n => n.kind !== 'tool');
    const missing = files.filter(n => n.status === 'missing');
    const review = files.filter(n => n.status === 'review' || n.status === 'ambiguous');
    summary.textContent = '항목 ' + files.length + ' · 연결 ' + links.length + ' · 누락 ' + missing.length;
    if (review.length) summary.append(button('확인 필요 ' + review.length, () => {
      search.value = '확인 필요';
      showList();
      focus(review[0]);
    }, 'h-review'));
    main.hidden = !files.length;
    root.querySelector('.h-empty')?.remove();
    if (main.hidden) {
      root.insertBefore(el('p', '읽은 범위에서 지침이나 스킬을 찾지 못했어요. 프로젝트 루트와 도구 선택을 확인하세요.', 'panel h-empty'), main);
      list.replaceChildren();
      map.replaceChildren();
      trail.replaceChildren();
      return;
    }
    search.value = '';
    showList();
    list.scrollTop = 0;
    focus(missing[0] ?? files.find(n => n.kind === 'instruction') ?? files[0], false);
  }
  for (const [index, text] of ['전체', 'Codex', 'Claude Code'].entries()) {
    const tab = button(text, () => filter(index - 1));
    tab.dataset.tool = String(index - 1);
    tabs.append(tab);
  }
  search.oninput = showList;
  filter(-1);
  return (id:number) => {
    filter(-1);
    focus(nodes[id]);
    list.querySelector('[aria-pressed=true]')?.scrollIntoView({block:'nearest'});
  };
}

type Workspace = ReturnType<typeof fileWorkspace>;
function showReport(root:HTMLElement, project:Project, report:Report, apply:(path:string)=>void, workspace?:Workspace) {
  let dispose: (()=>void) | undefined;
  const data = report.convention;
  if (data?.status === 'valid' && data.items?.length && data.links) {
    const entries = data.items.map(item=>({...item, caption:report.captions?.[item.index]}));
    const parts = sections(entries,data.links);
    const files = artifacts(parts,openEntry);
    const declared = graph(parts.core,parts.links,project.names,parts.groups,check=>{
      show(files.root);
      files.show({check});
    },workspace?.openPath);
    const flow = workflow(report.workflow,parts,openEntry);
    dispose = ()=>{declared.dispose();flow.dispose();files.dispose();};
    function openEntry(id:number) {
      if (parts.ids.has(id)) {
        show(files.root);
        files.show({file:id});
      } else {
        show(declared.root);
        declared.select(id);
      }
    }
    const automatic = el('div', '', 'stack');
    const switcher = el('div', '', 'row h-tabs hg-switch');
    switcher.setAttribute('role','group');
    switcher.setAttribute('aria-label','연결 근거 선택');
    const comparison = el('section','','hc');
    comparison.setAttribute('aria-label','하네스 구조 비교');
    let selectAutomatic:ReturnType<typeof explore>;
    const views = [flow.root, declared.root, files.root, automatic, comparison];
    function show(view:HTMLElement) {
      for (const [index, panel] of views.entries()) {
        panel.hidden = panel !== view;
        switcher.children[index]?.setAttribute('aria-pressed',String(!panel.hidden));
      }
      if (view === declared.root) declared.center();
      if (view === automatic && !selectAutomatic) selectAutomatic = explore(automatic,project,report,workspace);
      if (view === comparison && !comparison.childElementCount) {
        comparisonView(comparison,project.names,report,
          openEntry,
          id=>{show(automatic); selectAutomatic(id);});
      }
    }
    switcher.append(
      button(report.workflow && report.workflow.status!=='valid'?'워크플로우 · 확인 필요':'워크플로우',()=>show(flow.root)),
      button('구성 요소 '+parts.core.length,()=>show(declared.root)),
      button('산출물 '+parts.ids.size,()=>show(files.root)),
      button('자동 분석',()=>show(automatic)));
    if (report.comparison) switcher.append(button('구조 비교',()=>show(comparison)));
    const sources = el('div', '', 'row between');
    sources.append(switcher);
    if (report.partial) sources.append(el('small', '자동 분석 일부 미확인 · ' + report.reasons.join(' / '), 'h-alert'));
    root.replaceChildren(sources, ...views);
    show(report.workflow?.routes?.length ? flow.root : declared.root);
  } else {
    explore(root, project, report,workspace);
  }
  const budget = report.budget;
  if (budget) {
    const usage = el('small','파일 항목 '+budget.files+'/'+budget.file_limit+' · 파일 확인 '+budget.probes+'/'+budget.probe_limit+
      '회 · 건너뛴 참조 '+budget.skipped_references+'회 · 대기 문서 '+report.unprocessed+'개','muted');
    root.append(usage);
  }
  if (data) connection(root, project.names, data, apply);
  return dispose;
}

export function startHarness() {
  const pick = byId<HTMLButtonElement>('pick-project');
  const saveOption = byId('project-save-option');
  const saveNew = byId<HTMLInputElement>('project-save');
  let saving = false;
  window.addEventListener('beforeunload', event=>{
    if (saving) event.preventDefault();
  });
  const attach = byId<HTMLButtonElement>('attach-project');
  const remove = byId<HTMLButtonElement>('remove-project');
  const refresh = byId<HTMLButtonElement>('refresh-project');
  const select = byId<HTMLSelectElement>('project');
  const controls = byId('project-controls');
  const mcp = mcpPanel(select);
  const message = byId('project-message');
  const root = byId('project-report');
  let dispose: (()=>void) | undefined;
  let editing=false;
  let fileSession:{selected?:string;saved?:string}={};
  function clearReport() {
    dispose?.();
    dispose = undefined;
    root.replaceChildren();
  }
  const registrations = byId<HTMLDetailsElement>('project-registrations');
  const registry = connections(registrations,(action,id)=>void load(id,action));
  let projects: Project[] = [];
  let generation = 0;
  let previous: {id:string; report:Report; time:string} | undefined;

  const logs = new Map<string,HistoryLog>();
  let watching = false;
  let reading = false;
  let timer:number | undefined;
  let poll:AbortController | undefined;
  const archiveRoot = byId<HTMLDetailsElement>('project-archive');
  const dashboardRoot = byId<HTMLDetailsElement>('project-dashboard');
  const archive = archivePanel(archiveRoot,locked=>{
    busy(locked);
    root.inert = locked;
    dashboardRoot.inert = locked;
    reading = locked;
    schedule();
  },error=>{
    forget(error,select.value);
    if (error instanceof RequestError && [403,404].includes(error.status))
      failure(message,error,()=>load(select.value));
  },state=>{
    const project = projects.find(p=>p.id===select.value);
    if (!project || previous?.id!==project.id) return;
    previous.report.archive = state;
    diagnosis.show(previous.report,project.names);
  });
  const diagnosis = dashboard(dashboardRoot,archive.compare);
  const history = historyPanel(byId('project-history'),()=>{
    watching = !watching;
    if (!watching) cancelPoll();
    schedule();
  });

  function cancelPoll() {
    window.clearTimeout(timer);
    if (poll) {
      generation++;
      poll.abort();
      poll = undefined;
      archiveRoot.inert = false;
      dashboardRoot.inert = false;
      registrations.inert = false;
      reading = false;
    }
  }

  function schedule() {
    window.clearTimeout(timer);
    history.watching(watching,reading);
    if (!watching || document.hidden || reading || editing) return;
    timer = window.setTimeout(()=>{
      if (watching && !document.hidden && !reading) void read(undefined,true);
    },60_000);
  }

  function leave() {
    fileSession={};
    watching = false;
    cancelPoll();
    history.reset();
    archive.reset();
    diagnosis.reset();
    previous = undefined;
  }

  function forget(error:unknown,id?:string) {
    watching = false;
    if (!(error instanceof RequestError)) return;
    if (error.status === 403 || error.code === 'INSTANCE_CHANGED') logs.clear();
    else if (error.status === 404 && id) logs.delete(id);
    else return;
    leave();
    registry.reset();
    clearReport();
  }

  function busy(value: boolean) {
    registrations.inert = value;
    for (const control of [pick, saveNew, attach, remove, refresh, select]) control.disabled = value;
  }

  async function read(choice?: string, automatic = false, savePicked = false) {
    cancelPoll();
    if (choice) watching = false;
    const project = projects.find(p => p.id === select.value);
    const run = ++generation;
    if (!automatic) clearReport();
    if (!project || previous?.id !== project.id) previous = undefined;
    if (!project) {
      leave();
      registry.show();
      message.textContent = '먼저 프로젝트 루트 폴더를 연결하세요.';
      const intro = el('div', '', 'panel h-intro');
      intro.append(el('h2', '지침에서 검사 경로까지'), el('p', 'Codex · AGENTS.md와 .agents/skills'),
        el('p', 'Claude Code · CLAUDE.md와 .claude의 규칙·스킬'),
        el('p', '지침에서 연결한 Markdown을 읽고 편집할 수 있어요. 분석 중에는 파일을 변경하거나 외부로 보내지 않습니다.', 'muted'));
      root.append(intro);
      return;
    }
    attach.hidden = project.names.length >= 2;
    const persist = savePicked || (!!choice && registry.managed(project));
    reading = true;
    registrations.inert = true;
    archiveRoot.inert = true;
    dashboardRoot.inert = true;
    history.watching(watching,true);
    if (!automatic) message.textContent = '연결 근거를 확인하는 중…';
    try {
      const path = '/harness/' + project.id;
      if (choice || persist) busy(true);
      saving = persist;
      if (automatic) poll = new AbortController();
      const signal = poll && AbortSignal.any([poll.signal,AbortSignal.timeout(30000)]);
      const report = choice ? await api<Report>(path + '/convention/' + choice, {method:'POST'}) :
        await api<Report>(path,signal ? {signal} : undefined);
      if (run !== generation) return;
      if (persist) {
        message.textContent = '프로젝트 연결을 저장하는 중…';
        await registry.persist(project,report.connection_ticket);
        if (run !== generation) return;
        saving = false;
        watching = registry.watch(project);
        mcp.sync(projects);
      }
      const archiveError = await syncArchive(project.id,report,signal);
      if (run !== generation) return;
      const now = Date.now();
      const time = new Date(now).toLocaleTimeString('ko-KR');
      const same = automatic && previous?.id === project.id && JSON.stringify(report) === JSON.stringify(previous.report);
      const log = record(logs.get(project.id),report,project.names,now);
      logs.set(project.id,log);
      history.update(log);
      if (!same || archiveError) {
        archive.show(project.id,project.names,report.archive,archiveError);
        diagnosis.show(report,project.names,archiveError);
      } else diagnosis.refresh();
      if (!automatic || previous?.report.connection_ticket!==report.connection_ticket)
        registry.show(project,report.connection_ticket);
      previous = {id:project.id, report, time};
      message.textContent = project.names.join(' + ') + ' · ' + time + '에 읽음';
      if (!same) {
        clearReport();
        const apply=(next:string)=>void read(next);
        if (report.documents?.length) {
          const advanced=el('details','','hf-advanced');
          const panels=el('div','','stack');
          advanced.append(el('summary','고급 분석 · 워크플로우와 연결 근거'),panels);
          const workspace=fileWorkspace(project,report,fileSession,locked=>{
            editing=locked;
            if (locked) cancelPoll();
            busy(locked);
            const settings=root.querySelector<HTMLElement>('.h-convention');
            if (settings) settings.inert=locked;
            advanced.inert=archiveRoot.inert=dashboardRoot.inert=byId('project-history').inert=locked;
            schedule();
          },()=>void read());
          root.append(workspace.root,advanced);
          if (report.partial) root.prepend(el('small','일부 분석 제한 · '+report.reasons.join(' / '),'h-alert'));
          const cleanup=showReport(panels,project,report,apply,workspace);
          const convention=panels.querySelector('.h-convention');
          if (convention && (report.convention?.status!=='valid' ||
              report.convention.roots?.some(binding=>binding.root===undefined))) root.prepend(convention);
          dispose=()=>{workspace.dispose();cleanup?.();};
        } else {
          dispose=showReport(root,project,report,apply);
        }
      }
    } catch (error) {
      if (run !== generation) return;
      forget(error,project.id);
      if (error instanceof RequestError && [403,404].includes(error.status)) registry.reset();
      else registry.show(project);
      archive.reset();
      diagnosis.reset();
      clearReport();
      const log = logs.get(project.id);
      if (log) history.update({...log,message:'읽기 실패 · 자동 확인 중지',held:true});
      if (error instanceof RequestError && ['PROJECT_UNAVAILABLE','PROJECT_BUSY'].includes(error.code) && previous) {
        root.append(el('p', '이전 분석 · ' + previous.time + ' 기준', 'h-alert'));
        const old = el('div', '', 'stack');
        root.append(old);
        explore(old, project, previous.report);
      }
      previous = undefined;
      failure(message, error, () => load(project.id));
    } finally {
      if (run === generation) {
        poll = undefined;
        archiveRoot.inert = false;
        dashboardRoot.inert = false;
        registrations.inert = false;
        reading = false;
        saving = false;
        if (choice || persist) busy(false);
        schedule();
      }
    }
  }

  async function load(chosen?: string,action?:string,savePicked=false) {
    leave();
    const run = ++generation;
    busy(true);
    saving = savePicked || !!action?.startsWith('save/') || !!action?.startsWith('last/');
    clearReport();
    message.textContent = '프로젝트 목록을 확인하는 중…';
    try {
      const result = await registry.fetchList(action);
      if (run !== generation) return;
      projects = result.projects;
      saveOption.hidden = !result.data;
      const restored = registry.apply(result,action);
      const preferred = chosen ?? restored;
      for (const id of logs.keys()) if (!projects.some(p=>p.id === id)) logs.delete(id);
      select.replaceChildren(...projects.map(p => new Option(p.names.join(' + ') + ' · ' + p.id.slice(0, 6), p.id)));
      if (projects.some(p => p.id === preferred)) select.value = preferred!;
      controls.hidden = projects.length === 0;
      mcp.sync(projects);
      watching = registry.watch(projects.find(p=>p.id===select.value));
      const persist = savePicked && !!result.data && chosen === select.value;
      if (!persist) busy(false);
      saving = persist;
      await read(undefined,false,persist);
    } catch (error) {
      if (run !== generation) return;
      saving = false;
      registry.reset();
      forget(error);
      failure(message, error, () => load(chosen));
    }
  }

  async function change(action: 'new'|'attach'|'remove') {
    leave();
    const chosen = select.value;
    const current = projects.find(p=>p.id===chosen);
    const persist = action==='new' ? !saveOption.hidden && saveNew.checked :
      action==='attach' && !!current && registry.managed(current);
    const run = ++generation;
    busy(true);
    clearReport();
    message.textContent = action === 'remove' ? '연결을 해제하는 중…' : 'Windows 선택 창에서 폴더를 선택하세요.';
    try {
      const path = action === 'new' ? '' : '/' + chosen + (action === 'attach' ? '/attach' : '');
      const result = await api<{id?:string}>('/harness' + path, {
        method:action === 'remove' ? 'DELETE' : 'POST', signal:AbortSignal.timeout(180000),
      });
      if (run !== generation) return;
      if (action === 'remove') logs.delete(chosen);
      await load(result.id ?? chosen,undefined,!!result.id && persist);
    } catch (error) {
      if (run !== generation) return;
      busy(false);
      forget(error,chosen);
      failure(message, error, () => load(chosen));
    }
  }

  document.addEventListener('visibilitychange',()=>{
    if (document.hidden) cancelPoll();
    schedule();
  });
  function clearPage() {
    generation++;
    saving = false;
    saveOption.hidden = true;
    leave();
    registry.reset();
    logs.clear();
    projects = [];
    controls.hidden = true;
    mcp.sync([]);
    select.replaceChildren();
    clearReport();
    message.replaceChildren();
  }
  window.addEventListener('pagehide',clearPage);
  window.addEventListener('pageshow',event=>{ if (event.persisted) void load(); });
  window.addEventListener('archive-instance-changed',()=>{
    if (editing) {
      message.textContent='서버가 바뀌었어요. 편집 중인 내용을 복사한 뒤 새로고침하세요.';
      return;
    }
    clearPage();
    busy(true);
    message.textContent = '서버가 바뀌었어요. 페이지를 새로고침하세요.';
  });
  select.onchange = () => {
    leave();
    mcp.sync(projects);
    const project = projects.find(p=>p.id===select.value);
    const action = project && registry.select(project);
    if (action) void load(select.value,action);
    else {
      watching = registry.watch(project);
      void read();
    }
  };
  refresh.onclick = () => void read();
  pick.onclick = () => change('new');
  attach.onclick = () => change('attach');
  remove.onclick = () => change('remove');
  void load();
}
