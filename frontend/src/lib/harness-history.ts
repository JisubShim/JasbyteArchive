import type { Report } from './harness';
import { fields, nameOf, statusNames, types } from './harness-layout';

const verdicts = {matched:'양쪽 일치',declared:'선언만',discovered:'발견만',pending:'판단 보류'};
const nodeKinds:Record<string,string> = {
  tool:'도구', instruction:'지침', skill:'스킬', rule:'규칙', spec:'명세',
  check:'스크립트', document:'문서', scope:'참조 안내',
};
const automatic:Record<string,string> = {
  entry:'도구',found:'발견',empty:'빈 파일',unverified:'실행 미확인',missing:'누락',
  blocked:'접근 차단',unknown:'확인 불가',outside:'범위 밖',limit:'한도 초과',
  ambiguous:'후보 여러 개',review:'경로 불명확',unbound:'폴더 미연결',
};
type Fact = {
  source:'선언'|'자동'; kind:string; label:string; line:number; status:string;
  path?:string; verdict?:string; reason?:string;
};
type Snapshot = { scope:string; facts:Map<string, Fact>; time:number };
export type Change = {
  action:'추가'|'제외'|'변경'; before?:Fact; after?:Fact; missing:boolean; pending:boolean; resolved:boolean;
};
export type Batch = {
  time:number; from:number; rows:Change[]; counts:Record<Change['action'],number>;
  missing:number; pending:number; total:number;
};
export type HistoryLog = { baseline?:Snapshot; batches:Batch[]; message:string; held:boolean };

// Array keys preserve boundaries even when the display text contains punctuation.
const key = (...parts:unknown[]) => JSON.stringify(parts);
function snapshot(report:Report, names:string[], time:number):Snapshot | string {
  const c = report.convention;
  if (report.partial || report.nodes.some(n=>n.incomplete)) return '부분 분석';
  if (c && c.status !== 'valid' && c.status !== 'absent') return '선언 확인 필요';
  if (c?.roots?.some(r=>r.root == null)) return '폴더 미연결';
  if (c?.items?.some(i=>i.status === 'unknown' || i.status === 'unbound' || (!i.id && !i.path)))
    return '선언 대상 미확인';
  const roots = c?.roots?.map(r=>key(r.role,r.alias,r.root)).sort();
  const scope = key(names,c?.selected,c?.project_id,roots);
  const facts = new Map<string,Fact>();
  const declaredItems = new Map<number,string>();
  const discoveredItems = new Map<number,string>();
  const declaredLinks:string[] = [];
  const discoveredLinks:string[] = [];
  const directory = (i?:number) => i == null || i < 0 ? '' : (i + 1)+' · '+names[i]+'/';
  let collision = false;
  function add(id:string, fact:Fact) {
    if (facts.has(id)) collision = true;
    facts.set(id,fact);
    return id;
  }
  for (const item of c?.items ?? []) {
    const path = item.path && (item.alias ? item.alias+':' : directory(item.root))+item.path;
    const id = key('declared',item.kind,item.id ?? path?.toLowerCase());
    declaredItems.set(item.index,add(id,{
      source:'선언',kind:types[item.kind],label:nameOf(item),path,
      line:item.line,status:statusNames[item.status],
    }));
  }
  for (const node of report.nodes) {
    const id = key('auto',node.root,node.kind === 'scope' ? node.status : 'file',node.path.toLowerCase());
    discoveredItems.set(node.id,add(id,{
      source:'자동',kind:nodeKinds[node.kind] ?? '파일',
      label:directory(node.root)+node.path,line:0,status:automatic[node.status] ?? node.status,
    }));
  }
  function relation(source:Fact['source'],from:string,to:string,field:string,label:string,line:number) {
    return add(key(source,from,field,to),{source,kind:label,line,status:'연결',
      label:facts.get(from)!.label+' → '+facts.get(to)!.label});
  }
  for (const l of c?.links ?? []) {
    declaredLinks.push(relation('선언',declaredItems.get(l.from)!,declaredItems.get(l.to)!,l.field,fields[l.field],l.line));
  }
  for (const e of report.edges) {
    discoveredLinks.push(relation('자동',discoveredItems.get(e.from)!,discoveredItems.get(e.to)!,e.reason,e.reason,e.line));
  }
  if (collision) return '구분할 수 없는 중복 경로';
  for (const group of ['files','relations'] as const) {
    for (const row of report.comparison?.[group] ?? []) {
      const d = row.declaration, a = row.discovery;
      const ids = [
        d == null ? undefined : group === 'files' ? declaredItems.get(d) : declaredLinks[d],
        a == null ? undefined : group === 'files' ? discoveredItems.get(a) : discoveredLinks[a],
      ];
      for (const id of ids) {
        if (!id) continue;
        const fact = facts.get(id)!;
        fact.verdict = verdicts[row.state];
        fact.reason = row.reason;
      }
    }
  }
  return {scope,facts,time};
}

function changes(previous:Snapshot, current:Snapshot):Batch {
  const rows:Change[] = [];
  const counts = {추가:0,제외:0,변경:0};
  let missing = 0, pending = 0;
  for (const id of new Set([...previous.facts.keys(),...current.facts.keys()])) {
    const before = previous.facts.get(id), after = current.facts.get(id);
    if (before && after && before.status === after.status && before.verdict === after.verdict &&
        before.reason === after.reason && before.path?.toLowerCase() === after.path?.toLowerCase()) continue;
    const action = !before ? '추가' : !after ? '제외' : '변경';
    const lost = after?.status === '누락' && before?.status !== '누락';
    const held = after?.verdict === verdicts.pending && before?.verdict !== verdicts.pending;
    const resolved = !!before && !!after && before.path?.toLowerCase()===after.path?.toLowerCase() && (
      (before.status==='누락' && ['발견','빈 파일','실행 미확인','파일 확인'].includes(after.status)) ||
      (!!before.verdict && before.verdict!==verdicts.matched && after.verdict===verdicts.matched));
    counts[action]++;
    if (lost) missing++;
    if (held) pending++;
    rows.push({action,before,after,missing:lost,pending:held,resolved});
  }
  const rank = (r:Change) => r.missing ? 0 : r.pending ? 1 : (r.after ?? r.before)!.source === '선언' ? 2 : 3;
  rows.sort((a,b)=>rank(a)-rank(b));
  return {time:current.time,from:previous.time,counts,missing,pending,total:rows.length,rows:rows.slice(0,100)};
}

export function record(log:HistoryLog | undefined, report:Report, names:string[], time:number):HistoryLog {
  const current = snapshot(report,names,time);
  const previous = log?.baseline;
  const batches = log?.batches ?? [];
  if (typeof current === 'string')
    return {baseline:previous,batches,message:current+' · 비교 보류',held:true};
  if (!previous || previous.scope !== current.scope) {
    const message = previous ? '분석 범위 변경 · 새 기준 설정' : '첫 분석 · 기준 설정';
    return {baseline:current,batches:[],message,held:false};
  }
  const batch = changes(previous,current);
  if (!batch.total) return {baseline:current,batches,message:'구조 변화 없음',held:false};
  return {baseline:current,batches:[batch,...batches].slice(0,20),held:false,
    message:'근거 '+batch.total+'건 변경 · 새 누락 '+batch.missing+' · 새 보류 '+batch.pending};
}
