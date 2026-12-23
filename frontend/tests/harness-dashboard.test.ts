import { describe, expect, it } from 'vitest';
import { evidence, tools, windowStats } from '../src/lib/harness-metrics';
import { record } from '../src/lib/harness-history';
import type { Report } from '../src/lib/harness';

function sample():Report {
  const nodes = ['Codex','Claude Code','AGENTS.md','CLAUDE.md','shared.md'].map((path,id)=>({
    id,path,root:id<2?-1:0,kind:id<2?'tool':'document',status:id===4?'missing':'found',incomplete:false,
  }));
  const edges = [[0,2],[1,3],[2,4],[3,4],[4,2]].map(([from,to])=>({from,to,line:1,reason:'문서 링크'}));
  return {nodes,edges,partial:false,reasons:[],unprocessed:0,
    convention:{status:'valid',candidates:[0],items:[
      {index:0,kind:'agent',id:'claude-code',status:'declared',line:1},
      {index:1,kind:'specification',id:'shared',line:2,root:0,path:'SHARED.md',status:'missing'},
    ]},comparison:{files:[{discovery:4,declaration:1,state:'pending'}],relations:[]}};
}

describe('diagnostics',()=>{
  it('reports the source line and avoids assigning a root to a shared notice',()=>{
    const report = sample();
    const target = report.nodes[4];
    target.kind = 'scope';
    target.status = 'ambiguous';
    report.comparison!.files = [];
    report.comparison!.relations = [{state:'pending',discovery:2,reason:'참조 불명확'}];
    expect(evidence(report,['Demo'],'pending')).toEqual([
      '연결 · 1 · Demo/AGENTS.md → shared.md · 문서 링크 · 1행 · 동명 후보',
    ]);
    target.status = 'review';
    expect(evidence(report,['Demo'],'pending')[0]).toContain('후보 없음');
  });

  it('counts each reachable file once per tool and deduplicates missing paths',()=>{
    const report = sample();
    expect(tools(report)).toMatchObject([{declared:false,files:2,missing:1},{declared:true,files:3,missing:1}]);
    expect(evidence(report,['Demo'],'missing')).toHaveLength(1);
    expect(evidence(report,['Demo'],'covered')[0]).toContain('검사 미지정');
  });

  it('credits confirmed resolutions, never removed evidence',()=>{
    const report = sample();
    const before = record(undefined,report,['Demo'],10);
    report.nodes[4].status = 'found';
    report.convention!.items![1].status = 'present';
    report.comparison!.files[0].state = 'matched';
    report.edges.pop();
    const changes = record(before,report,['Demo'],11).batches[0];
    expect(changes.rows.filter(r=>r.resolved)).toHaveLength(2);
    expect(changes.rows.find(r=>r.action==='제외')?.resolved).toBe(false);
  });

  it('uses only consecutive observations inside the window, including its exact boundary',()=>{
    const day = 86400000;
    const points = [31,30,8,7,1,-1].map(n=>({time:-n*day,totals:{missing:0},new_missing:n,recovered:1}));
    expect(windowStats(points,7,0)).toMatchObject({changes:1,added:1,recovered:1});
    expect(windowStats(points,30,0)).toMatchObject({changes:3,added:16,recovered:3});
    expect(windowStats(points,7,10*day).points).toHaveLength(0);
    expect(windowStats(points,7,7*day).changes).toBe(0);
  });
});
