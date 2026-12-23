import { describe, expect, it } from 'vitest';
import type { Report } from '../src/lib/harness';
import { record, type HistoryLog } from '../src/lib/harness-history';

const roots = ['project','docs'];
function sample():Report {
  return {
    partial:false,reasons:[],unprocessed:0,
    nodes:[
      {id:0,root:-1,path:'Codex',kind:'tool',status:'entry',incomplete:false},
      {id:1,root:0,path:'AGENTS.md',kind:'instruction',status:'found',incomplete:false},
      {id:2,root:1,path:'AGENTS.md',kind:'instruction',status:'found',incomplete:false},
    ],
    edges:[{from:0,to:1,reason:'지침',line:0},{from:1,to:2,reason:'문서 링크',line:4}],
    convention:{status:'valid',selected:1,candidates:[1],project_id:'demo',
      roots:[{alias:'app',role:'source',root:0},{alias:'manual',role:'documentation',root:1}],
      items:[
        {index:0,kind:'agent',id:'claude-code',status:'declared',line:5},
        {index:1,kind:'skill',id:'test',path:'skills/review.md',alias:'manual',root:1,status:'present',line:8},
        {index:2,kind:'check',id:'test',path:'test.ps1',alias:'app',root:0,status:'present',line:11},
      ],
      links:[{from:0,to:1,field:'skills',line:6},{from:1,to:2,field:'checks',line:9}],
    },
    comparison:{files:[{declaration:2,state:'declared'}],relations:[{discovery:1,state:'discovered'}]},
  };
}
function start() { return record(undefined,sample(),roots,1); }

describe('project history',()=>{
  it('ignores response indexes, ordering, casing and line numbers',()=>{
    const r = sample();
    r.nodes[1].path = 'agents.MD';
    r.nodes[1].id = 7;
    r.edges[0].to = 7;
    r.edges[1].from = 7;
    r.edges[1].line = 44;
    r.convention!.items![1].index = 8;
    r.convention!.links![0].to = 8;
    r.convention!.links![1].from = 8;
    r.convention!.links!.reverse();
    r.convention!.roots!.reverse();
    const same = record(start(),r,roots,2);
    expect(same.batches).toHaveLength(0);
    expect(same.baseline?.time).toBe(2);
    r.edges[1].to = 7;
    r.edges[1].from = 2;
    const change = record(same,r,roots,3).batches[0];
    expect(change.counts).toEqual({추가:1,제외:1,변경:0});
    expect(change.rows.find(row=>row.before)?.before?.line).toBe(44);
  });

  it('retains before and after paths and highlights new missing and pending evidence',()=>{
    const r = sample();
    Object.assign(r.convention!.items![2],{status:'missing',path:'moved.ps1'});
    r.comparison!.files[0].state = 'pending';
    r.convention!.links!.pop();
    r.nodes[2].status = 'empty';
    const change = record(start(),r,roots,2).batches[0];
    expect(change.counts).toEqual({추가:0,제외:1,변경:2});
    expect(change.rows[0]).toMatchObject({missing:true,pending:true,
      before:{path:'app:test.ps1'},after:{path:'app:moved.ps1'}});
    expect(change.rows.some(row=>row.before?.kind==='검사 지정')).toBe(true);
  });

  it('skips incomplete and invalid reads and resets when roots are rebound',()=>{
    let log = start();
    const incomplete = sample();
    incomplete.edges = [];
    incomplete.partial = true;
    log = record(log,incomplete,roots,2);
    expect(log.held).toBe(true);
    incomplete.partial = false;
    incomplete.convention!.status = 'syntax';
    log = record(log,incomplete,roots,3);
    expect(log.baseline?.time).toBe(1);
    const r = sample();
    r.convention!.roots![0].root = undefined;
    log = record(log,r,roots,4);
    expect(log.held).toBe(true);
    r.convention!.roots![0].root = 0;
    r.convention!.links!.pop();
    log = record(log,r,roots,5);
    expect(log.batches[0].from).toBe(1);
    r.convention!.roots!.forEach(binding=>binding.root=1-binding.root!);
    expect(record(log,r,roots,6).batches).toHaveLength(0);
  });

  it('bounds automatic-only history and keeps critical rows first',()=>{
    const r = sample();
    delete r.comparison;
    delete r.convention;
    let log:HistoryLog|undefined;
    for (let i=0;i<24;i++) {
      r.nodes[2].status = i%2 ? 'found' : 'empty';
      log = record(log,r,roots,i);
    }
    for (let i=0;i<110;i++) r.nodes.push({...r.nodes[2],id:3+i,path:i+'.md',status:i===109?'missing':'found'});
    const result = record(log,r,roots,24);
    expect(result.batches).toHaveLength(20);
    expect(result.batches[0].total).toBe(110);
    expect(result.batches[0].rows).toHaveLength(100);
    expect(result.batches[0].rows[0].missing).toBe(true);
  });
});
