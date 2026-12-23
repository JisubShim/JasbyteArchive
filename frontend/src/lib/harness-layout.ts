export const types = {
  agent:'도구', instruction:'지침', skill:'스킬', rule:'규칙',
  specification:'명세', check:'검사', plan:'계획', tasks:'작업',
};
export const statusNames = {
  declared:'선언됨', present:'파일 확인', missing:'누락', blocked:'차단', unknown:'확인 불가', unbound:'미연결',
};
export const fields = {
  instructions:'지침 지정', skills:'스킬 사용', requires:'규칙 필요', checks:'검사 지정',
  plan:'구현 계획', tasks:'작업 목록',
};
export type Entry = {
  index:number; kind:keyof typeof types; status:keyof typeof statusNames; line:number;
  id?:string; alias?:string; path?:string; root?:number;
};
export type Relation = {from:number; to:number; field:keyof typeof fields; line:number};

export function nameOf(item:Entry) {
  if (item.kind === 'agent') return item.id === 'codex' ? 'Codex' : 'Claude Code';
  if (item.id) return item.id;
  const parts = item.path?.split('/');
  if (!parts) return types[item.kind] + ' · ' + item.line + '행';
  return parts.slice(item.kind === 'instruction' ? -1 : -2).join('/');
}

export function matches(item:Entry, text:string) {
  return [nameOf(item),item.id,item.alias,item.path,item.kind,types[item.kind],item.status,statusNames[item.status],
    item.alias && item.path ? item.alias + ':' + item.path : ''].join(' ').toLowerCase().includes(text.trim().toLowerCase());
}

// V1 relations run from agents to instructions/skills, and from skills/specs to leaves.
const rank = { agent:0, instruction:1, skill:1, specification:1, rule:2, check:2, plan:2, tasks:2 };
export const cardHeight = 74;
const pitch = cardHeight + 14;
export function layout(items:Entry[], links:Relation[], selected:number, overview:boolean) {
  const incoming = links.filter(link => link.to === selected);
  const outgoing = links.filter(link => link.from === selected);
  const parents = new Set(incoming.map(link => link.from));
  const children = new Set(outgoing.map(link => link.to));
  const columns:Entry[][] = [[], [], []];
  for (const item of items) {
    const i = item.index;
    const column = overview ? rank[item.kind] :
      i === selected ? 1 : parents.has(i) ? 0 : children.has(i) ? 2 : -1;
    if (column >= 0) columns[column].push(item);
  }
  const visible = columns.filter(column => column.length);
  const rows = Math.max(3, ...visible.map(column => column.length));
  const height = rows * pitch + 22;
  const width = visible.length === 3 ? 26 : visible.length === 2 ? 34 : 44;
  const points = new Map<number, {item:Entry; left:number; top:number}>();
  visible.forEach((column,x) => {
    const left = visible.length === 1 ? (100-width)/2 : 3 + x*(94-width)/(visible.length-1);
    column.forEach((item,y) => {
      const top = (height - cardHeight - (column.length-1)*pitch)/2 + y*pitch;
      points.set(item.index, {item,left,top});
    });
  });
  return {points, height, width, incoming, outgoing, edges:overview ? links : [...incoming, ...outgoing]};
}
