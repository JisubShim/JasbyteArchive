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
export type Caption = { title:string; description:string; source:'yaml'|'markdown' };
export type Entry = {
  index:number; kind:keyof typeof types; status:keyof typeof statusNames; line:number;
  id?:string; alias?:string; path?:string; root?:number; caption?:Caption;
};
export type Relation = {from:number; to:number; field:keyof typeof fields; line:number};

export function nameOf(item:Entry) {
  if (item.caption) return item.caption.title;
  if (item.kind === 'agent') return item.id === 'codex' ? 'Codex' : 'Claude Code';
  if (item.id) return item.id;
  const parts = item.path?.split('/');
  if (!parts) return types[item.kind] + ' · ' + item.line + '행';
  return parts.slice(item.kind === 'instruction' ? -1 : -2).join('/');
}

export function matches(item:Entry, text:string) {
  return [nameOf(item),item.caption?.description,item.id,item.alias,item.path,item.kind,types[item.kind],item.status,statusNames[item.status],
    item.alias && item.path ? item.alias + ':' + item.path : ''].join(' ').toLowerCase().includes(text.trim().toLowerCase());
}

// V1 relations run from agents to instructions/skills, and from skills/specs to leaves.
const rank = { agent:0, instruction:1, skill:1, specification:1, rule:2, check:2, plan:2, tasks:2 };
export type Card = {
  item:Entry; left:number; top:number; width:number; height:number; group?:string;
};
const labels = { agent:'연결한 도구', instruction:'먼저 읽는 지침', skill:'연결한 스킬',
  rule:'참고하는 규칙', check:'사용할 수 있는 검사', specification:'관련 명세', plan:'구현 계획', tasks:'작업 목록' };

export function layout(items:Entry[], links:Relation[], selected:number, overview:boolean, width=1000) {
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
  const mobile = width < 760 && !overview;
  const visible = columns.filter(column => column.length);
  const gap = Math.min(78, Math.round(width * .068));
  const available = width - 52 - gap * (visible.length-1);
  const points = new Map<number, Card>();
  let left = 0, top = 0;
  for (const column of visible) {
    const center = !overview && column === columns[1];
    const before = !overview && column === columns[0];
    const share = visible.length === 3 ? (before ? .22 : center ? .34 : .44) : .5;
    const size = mobile ? width - (center ? 24 : 52) : overview ? 228 :
      Math.min(center ? 304 : 360, Math.round(available * share));
    const height = overview ? 76 : center ? (mobile ? 124 : 152) : mobile ? 66 : 78;
    const cards:Card[] = [];
    if (!mobile) top = 0;
    const groups = Map.groupBy(column,item => item.kind);
    for (const [kind,group] of groups) {
      for (const [i,item] of group.entries()) {
        const label = !overview && !center && !i ? labels[kind] + ' · ' + group.length : undefined;
        if (label) top += 24;
        cards.push({item, left:mobile ? (center ? 12 : 40) : left, top, width:size, height, group:label});
        top += height + 10;
      }
    }
    for (const card of cards) {
      if (!mobile) card.top -= (top-10)/2;
      points.set(card.item.index,card);
    }
    if (mobile) top += 12;
    left += size + gap;
  }
  return {points, mobile, height:top, width:left-gap, incoming, outgoing,
    edges:overview ? links : [...incoming, ...outgoing]};
}
