import type { Entry, Relation } from './harness-layout';

export type Workflow = {
  status:'valid'|'invalid'|'limit'|'unreadable';
  error?:{line?:number; message:string};
  routes?:Route[];
};
export type Route = {
  id:string; agent:string; title:string; focus:string;
  steps:{
    id:string; title:string; summary:string; description:string; line:number;
    refs:{index:number; line?:number}[];
    next?:string;
    branch?:{when:string; title:string; description:string; resume?:string};
    options:{label:string; description:string; check:number}[];
  }[];
};

// Keep the original response indexes for comparison, shared files and cross-view navigation.
export function sections(items:Entry[], links:Relation[]) {
  const index = new Map(items.map(entry=>[entry.index,entry]));
  const files = items.filter(e=>['specification','plan','tasks'].includes(e.kind));
  const ids = new Set(files.map(e=>e.index));
  const groups = files.filter(e=>e.kind==='specification').map(spec=>{
    const edges = links.filter(l=>l.from===spec.index);
    const documents = edges.filter(l=>ids.has(l.to)).map(edge=>({entry:index.get(edge.to)!,edge}));
    const checks = edges.filter(l=>l.field==='checks').map(edge=>({entry:index.get(edge.to)!,edge}));
    return {spec,documents,checks};
  });
  return {
    index, ids, groups,
    core:items.filter(e=>!ids.has(e.index)),
    links:links.filter(l=>!ids.has(l.from) && !ids.has(l.to)),
  };
}
export type Sections = ReturnType<typeof sections>;
