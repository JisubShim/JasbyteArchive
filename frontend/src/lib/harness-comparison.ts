import { button, el } from './api';
import { fields, nameOf, statusNames, types } from './harness-layout';
import type { Report } from './harness';
import { inspectReferences, candidateLocation } from './harness-references';
import { reviewReason } from './harness-metrics';

const labels = { matched:'양쪽 일치', declared:'선언만', discovered:'발견만', pending:'판단 보류' };
type Difference = { declaration?:number; discovery?:number; state:keyof typeof labels; reason?:string };
export type Comparison = {files:Difference[]; relations:Difference[]};

export function comparisonView(root:HTMLElement, names:string[], report:Report,
  openDeclaration:(id:number)=>void, openDiscovery:(id:number)=>void) {
  const { nodes, edges } = report;
  const items = report.convention!.items!;
  const links = report.convention!.links!;
  const data = report.comparison!;
  let mode:keyof Comparison = 'relations';
  let filter:'all'|Difference['state'] = 'all';
  let page = 0;
  const size = 20;
  const folder = (root?:number) => root != null && root >= 0 ? (root+1)+' · '+names[root]+' / ' : '';
  function declared(id:number) {
    const item = items[id];
    if (item.kind === 'agent') return nameOf(item);
    const prefix = item.alias ? item.alias+':' : folder(item.root);
    return [item.id,item.path && prefix+item.path,statusNames[item.status]].filter(Boolean).join(' · ');
  }
  function discovered(id:number) {
    const node = nodes[id];
    return node.kind === 'scope' ? node.path : folder(node.root)+node.path;
  }
  function details(row:Difference) {
    const d = row.declaration;
    const a = row.discovery;
    const link = mode === 'relations' && d != null ? links[d] : undefined;
    const edge = mode === 'relations' && a != null ? edges[a] : undefined;
    const left = d == null ? undefined : {
      id:link?.from ?? d,
      heading:(link ? fields[link.field] : types[items[d].kind])+' · harness.yaml '+(link?.line ?? items[d].line)+'행',
      path:link ? declared(link.from)+' → '+declared(link.to) : declared(d),
    };
    const right = a == null ? undefined : {
      id:edge?.from ?? a,
      heading:edge ? edge.reason+(edge.line ? ' · '+edge.line+'행' : ' · 폴더 탐색') : '자동 분석 · 파일 경로',
      path:edge ? discovered(edge.from)+' → '+discovered(edge.to) : discovered(a),
    };
    const reason = reviewReason(report,edge,row.reason);
    const candidates = edge?.candidates?.map(c=>c.basis+' '+candidateLocation(names,c)).join(' ');
    const text = [left?.heading,left?.path,right?.heading,right?.path,row.reason,reason,candidates].join(' ').toLowerCase();
    return {row,left,right,text,reason,edge};
  }

  const header = el('div','','row between');
  const modes = el('div','','row h-tabs');
  const filters = el('div','','hc-filters');
  const input = el('input');
  input.type = 'search';
  input.placeholder = 'ID·경로·근거 검색';
  input.setAttribute('aria-label','비교 결과 검색');
  const summary = el('small','','muted');
  summary.setAttribute('role','status');
  const list = el('div','','hc-list');
  const controls = el('div','','row between');
  const reasons = el('select');
  reasons.setAttribute('aria-label','보류 사유');
  reasons.onchange = reset;
  const nav = el('div','','row');
  function step(delta:number) {
    page += delta;
    render();
    summary.focus();
  }
  summary.tabIndex = -1;
  const prev = button('이전 페이지',()=>step(-1));
  const next = button('다음 페이지',()=>step(1));
  nav.append(prev,next);
  controls.append(summary,reasons,nav);
  header.append(modes,input);
  let rows = data[mode].map(details);
  for (const key of ['relations','files'] as const) {
    const tab = button((key === 'relations' ? '연결' : '파일')+' '+data[key].length,()=>{
      mode = key;
      filter = 'all';
      reasons.value = '';
      rows = data[key].map(details);
      reset();
    });
    tab.dataset.mode = key;
    modes.append(tab);
  }
  const states = {all:'전체',...labels};
  for (const key of Object.keys(states) as (keyof typeof states)[]) {
    const tab = button('',()=>{filter = key; reasons.value = ''; reset();});
    tab.dataset.filter = key;
    filters.append(tab);
  }
  function reset() {
    page = 0;
    render();
  }
  function render() {
    const query = input.value.trim().toLowerCase();
    const hits = rows.filter(result=>result.text.includes(query));
    for (const tab of modes.querySelectorAll('button'))
      tab.setAttribute('aria-pressed',String(tab.dataset.mode === mode));
    for (const tab of filters.querySelectorAll('button')) {
      const key = tab.dataset.filter as keyof typeof states;
      const count = key === 'all' ? hits.length : hits.filter(r=>r.row.state === key).length;
      tab.setAttribute('aria-pressed',String(filter === key));
      tab.replaceChildren(el('span',states[key]),el('strong',String(count)));
    }
    let results = filter === 'all' ? hits : hits.filter(r=>r.row.state === filter);
    reasons.hidden = filter !== 'pending';
    if (!reasons.hidden) {
      const previous = reasons.value;
      const counts = new Map<string,number>();
      for (const {reason} of results)
        if (reason) counts.set(reason,(counts.get(reason) ?? 0)+1);
      if (previous && !counts.has(previous)) counts.set(previous,0);
      reasons.replaceChildren(new Option('모든 보류 사유 · '+results.length,''));
      for (const [reason,count] of counts)
        reasons.add(new Option(reason+' · '+count,reason,false,reason===previous));
      if (reasons.value) results = results.filter(r=>r.reason === reasons.value);
    }
    const start = page*size;
    prev.disabled = page === 0;
    next.disabled = start+size >= results.length;
    nav.hidden = results.length <= size;
    summary.textContent = results.length ? (start+1)+'–'+Math.min(start+size,results.length)+' / '+results.length+'개' : '결과 0개';
    list.replaceChildren();
    if (!results.length) list.append(el('p','조건에 맞는 결과가 없어요. 검색이나 판정을 바꿔 보세요.','muted'));
    for (const {row,left,right,reason,edge} of results.slice(start,start+size)) {
      const entry = el('div','','hc-entry');
      entry.dataset.result = row.state;
      const badge = el('div');
      badge.append(el('strong',labels[row.state]));
      if (reason) badge.append(el('small',reason));
      entry.append(badge);
      function evidence(side:typeof left, label:string, open:(id:number)=>void) {
        if (!side) return el('small',label+(row.state === 'pending' ? ' 대응 미확인' : ' 근거 없음'),'muted');
        const target = button('',()=>open(side.id),'h-item');
        target.append(el('strong',label+' ↗ · '+side.heading),el('small',side.path));
        return target;
      }
      entry.append(evidence(left,'선언',openDeclaration),evidence(right,'발견',openDiscovery));
      const inspection = edge && inspectReferences(report,names,edge);
      if (inspection) entry.append(inspection);
      list.append(entry);
    }
    list.scrollTop = 0;
  }
  input.oninput = reset;
  root.append(header,filters,el('p','한쪽에만 있는 근거도 정상일 수 있어요. 파일 일치와 연결 일치는 별개예요. 근거를 누르면 해당 보기로 이동합니다.','muted'),
    controls,list);
  render();
}
