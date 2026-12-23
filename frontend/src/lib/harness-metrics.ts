import type { Report } from './harness';
import { fields, nameOf, statusNames } from './harness-layout';

export function reviewReason(report:Report, edge?:Report['edges'][number], fallback?:string) {
  if (edge && fallback==='참조 불명확') {
    const target = report.nodes[edge.to];
    if (target.status==='ambiguous') return '동명 후보';
    if (target.status==='review') return '후보 없음';
  }
  return fallback;
}

export type Totals = {
  missing:number;
  alignment?:{pending:number; declared:number; discovered:number; covered:number; specs:number};
};
export type Point = {time:number; totals:Totals; new_missing?:number; recovered?:number};
export const metrics = {
  missing:'누락 파일',pending:'판단 보류',declared:'선언만',discovered:'발견만',covered:'명세 검사 연결',
};
export type Metric = keyof typeof metrics;

export function windowStats(trend:Point[],days:number,now:number) {
  const start = now-days*86400000;
  const points = trend.filter(p=>p.time>=start && p.time<=now);
  // The first point may refer to a predecessor outside this window.
  const transitions = points.slice(1);
  return {
    points,changes:transitions.length,
    added:transitions.reduce((n,p)=>n+(p.new_missing ?? 0),0),
    recovered:transitions.reduce((n,p)=>n+(p.recovered ?? 0),0),
  };
}

export function tools(report:Report) {
  const graph = new Map<number,number[]>();
  for (const edge of report.edges) {
    if (!graph.has(edge.from)) graph.set(edge.from,[]);
    graph.get(edge.from)!.push(edge.to);
  }
  return report.nodes.filter(n=>n.kind==='tool').map(tool=>{
    const reachable = new Set([tool.id]);
    for (const id of reachable) for (const next of graph.get(id) ?? []) reachable.add(next);
    const files = report.nodes.filter(n=>reachable.has(n.id) && n.kind!=='tool' && n.kind!=='scope');
    const id = tool.path==='Codex' ? 'codex' : 'claude-code';
    return {
      name:tool.path,declared:report.convention?.items?.some(i=>i.kind==='agent' && i.id===id) ?? false,
      files:files.length,missing:files.filter(n=>n.status==='missing').length,
      uncertain:report.nodes.filter(n=>reachable.has(n.id) &&
        (n.kind==='scope' || n.incomplete || ['blocked','unknown','limit'].includes(n.status))).length,
    };
  });
}

export function evidence(report:Report, names:string[], metric:Metric) {
  const items = report.convention?.items ?? [];
  const links = report.convention?.links ?? [];
  const path = (root:number,value:string)=>root<0 ? value : (root+1)+' · '+names[root]+'/'+value;
  const node = (index:number)=>path(report.nodes[index].root,report.nodes[index].path);
  const entry = (index:number)=>{
    const item = items[index];
    return item.path && item.root!=null ? path(item.root,item.path) : nameOf(item);
  };
  if (metric==='missing') {
    const unique = new Map<string,string>();
    for (const n of report.nodes)
      if (n.kind!=='scope' && n.status==='missing') unique.set(path(n.root,n.path).toLowerCase(),path(n.root,n.path));
    for (const i of items)
      if (i.status==='missing' && i.root!=null && i.path) unique.set(entry(i.index).toLowerCase(),entry(i.index));
    return [...unique.values()];
  }
  if (metric==='covered') {
    return items.filter(i=>i.kind==='specification').map(i=>{
      const checks = links.filter(l=>l.from===i.index && l.field==='checks').map(l=>
        entry(l.to)+' ('+statusNames[items[l.to].status]+')');
      return i.id+' · '+statusNames[i.status]+' → '+(checks.join(', ') || '검사 미지정');
    });
  }
  const rows:string[] = [];
  for (const group of ['files','relations'] as const) {
    for (const row of report.comparison?.[group] ?? []) {
      if (row.state!==metric) continue;
      const d = row.declaration, a = row.discovery;
      let target = '';
      if (d!=null) {
        const link = links[d];
        target = group==='files' ? entry(d) : entry(link.from)+' → '+entry(link.to)+' · '+fields[link.field];
      } else if (a!=null) {
        if (group==='files') target = node(a);
        else {
          const edge = report.edges[a], ref = report.nodes[edge.to];
          target = node(edge.from)+' → '+(ref.kind==='scope' ? ref.path : node(edge.to))+
            ' · '+edge.reason+(edge.line ? ' · '+edge.line+'행' : '');
        }
      }
      const reason = reviewReason(report,group==='relations' && a!=null ? report.edges[a] : undefined,row.reason);
      rows.push((group==='files'?'파일':'연결')+' · '+target+(reason?' · '+reason:''));
    }
  }
  return rows;
}
