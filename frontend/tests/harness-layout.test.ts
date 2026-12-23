import { sections } from '../src/lib/harness-sections';
import { describe, expect, it } from 'vitest';
import { layout, matches, nameOf, type Entry, type Relation } from '../src/lib/harness-layout';

const items:Entry[] = [
  {index:6,kind:'rule',id:'lint',status:'blocked',line:13},
  {index:2,kind:'agent',id:'codex',status:'declared',line:3},
  {index:4,kind:'agent',id:'claude-code',status:'declared',line:3},
  {index:7,kind:'skill',id:'check',status:'present',alias:'docs',path:'skills/check.md',line:6},
  {index:3,kind:'check',id:'check',status:'missing',path:'check.ps1',line:9},
  {index:9,kind:'specification',id:'search',status:'unbound',line:10},
  {index:10,kind:'tasks',path:'specs/search/tasks.md',status:'unknown',line:12},
];
const links:Relation[] = [
  {from:2,to:7,field:'skills',line:3}, {from:4,to:7,field:'skills',line:3},
  {from:7,to:3,field:'checks',line:7}, {from:9,to:3,field:'checks',line:11},
  {from:9,to:10,field:'tasks',line:12},
];

describe('declaration layout', () => {
  it('keeps shared targets unique and does not turn reverse navigation into new edges', () => {
    const shared = layout(items,links,7,false);
    expect(shared.points.size).toBe(4);
    expect(shared.incoming.map(e=>e.from)).toEqual([2,4]);
    expect(shared.outgoing.map(e=>e.to)).toEqual([3]);
    const check = layout(items,links,3,false);
    expect(check.incoming.map(e=>e.from)).toEqual([7,9]);
    expect(check.edges).toHaveLength(2);
    expect(check.outgoing).toHaveLength(0);
  });
  it('includes disconnected items and gives every edge a left-to-right path', () => {
    const all = layout(items,links,3,true);
    expect(all.points.size).toBe(items.length);
    expect(all.edges).toHaveLength(links.length);
    for (const edge of all.edges)
      expect(all.points.get(edge.from)!.left+all.points.get(edge.from)!.width).toBeLessThan(all.points.get(edge.to)!.left);
    const orphan = layout(items,links,6,false);
    expect(orphan.points.size).toBe(1);
    expect(orphan.edges).toEqual([]);
  });
  it('stacks narrow cards without overlap and finds their role as well as the original ID', () => {
    const caption = {title:'검사 선택',description:'필요한 검사를 골라요.',source:'yaml' as const};
    const skill = {...items[3],caption};
    for (const term of ['검사 선택','골라요','check']) expect(matches(skill,term)).toBe(true);
    const small = layout(items,links,7,false,300);
    const cards = [...small.points.values()];
    cards.forEach((card,i) => {
      expect(card.left+card.width).toBeLessThan(300);
      if (i) expect(card.top).toBeGreaterThan(cards[i-1].top+cards[i-1].height);
    });
  });
  it('preserves every original index and every edge when separating shared outputs', () => {
    const second:Entry = {index:14,kind:'specification',id:'other',status:'present',line:13};
    const more:Relation[] = [...links,{from:14,to:10,field:'tasks',line:15}];
    const split = sections([...items,second],more);
    expect(split.core.map(e=>e.index)).toEqual([6,2,4,7,3]);
    expect(split.ids.size).toBe(3);
    expect(split.groups.map(g=>g.documents[0].entry.index)).toEqual([10,10]);
    expect(split.groups[0].checks[0].entry.index).toBe(3);
    const docs = split.groups.flatMap(g=>[...g.documents,...g.checks].map(d=>d.edge));
    expect([...split.links,...docs].sort((a,b)=>a.line-b.line)).toEqual(more);
  });
  it('supports state, type, ID, alias and relative path searches', () => {
    for (const [query,index] of [['차단',6],['미연결',9],['누락',3],['확인 불가',10],['스킬',7],
      ['DOCS:SKILLS/',7],['Claude Code',4],['lint',6]] as const)
      expect(items.filter(n=>matches(n,query)).map(n=>n.index)).toEqual([index]);
    expect(nameOf(items[6])).toBe('search/tasks.md');
  });
});
