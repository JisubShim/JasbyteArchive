import { createRef, useImperativeHandle, useLayoutEffect, useRef, useState, type Ref, type TouchEvent } from 'react';
import { createRoot } from 'react-dom/client';
import { Handle, MarkerType, Position, ReactFlow, type Node, type NodeProps,
  type ReactFlowInstance } from '@xyflow/react';
import '@xyflow/react/style.css';
import type { Sections } from './harness-sections';
import { fields, layout, matches, nameOf, statusNames, types, type Entry, type Relation } from './harness-layout';

const symbols = {
  agent:'M4 5h16v14H4z M7 10l3 2-3 2m6 0h4',
  skill:'M13 2L4 14h7l-1 8 10-13h-8z',
  check:'M4 12l5 5L20 6',
  rule:'M12 2L4 5v6q0 7 8 11 8-4 8-11V5z M9 11l2 2 4-4',
  specification:'M5 3h10l4 4v14H5z M9 11h6M9 15h6M14 3v5h5',
  instruction:'M12 6Q7 3 2 5v14q5-2 10 1 5-3 10-1V5q-5-2-10 1v14',
  plan:'M4 5h16M4 12h10M4 19h6',
  tasks:'M3 6l2 2 3-4m3 2h10M3 16l2 2 3-4m3 2h10',
};
const notes = {
  declared:'도구의 실제 실행 여부는 확인하지 않습니다.',
  present:'지정한 경로의 파일을 확인했습니다.',
  missing:'대응한 폴더에 파일이 없습니다. 선언 경로를 확인하세요.',
  blocked:'읽기 범위 또는 파일 보호 정책으로 확인을 차단했습니다.',
  unbound:'위에서 이 별칭에 대응할 폴더를 지정하세요.',
  unknown:'접근 오류 또는 분석 한도로 확인하지 못했습니다. 다시 읽어 보세요.',
};

const hints = {
  agent:'프로젝트 지침과 스킬을 사용하는 AI 도구예요.',
  instruction:'도구가 작업을 시작할 때 참고하는 지침이에요.',
  skill:'반복 작업의 방법과 순서를 안내해요.',
  rule:'작업할 때 지킬 기준을 정해요.',
  check:'연결된 작업을 검증하는 절차예요.',
  specification:'기대하는 동작과 확인 조건을 정해요.',
  plan:'구현 순서와 검증 방법을 정리해요.',
  tasks:'할 일과 진행 상태를 확인해요.',
};
function describe(item:Entry) {
  return [types[item.kind], nameOf(item), statusNames[item.status], item.id, item.alias, item.path,
    item.line+'행',item.caption?.description].filter(Boolean).join(' · ');
}
function Icon({kind}:{kind:Entry['kind']}) {
  return <svg viewBox="0 0 24 24" aria-hidden="true" className="hg-icon"><path d={symbols[kind]}/></svg>;
}

type FlowCard = Node<{item:Entry; active:boolean; vertical:boolean; group?:string; compact:boolean},'card'>;
function Card({data:{item,active,vertical,group,compact}}:NodeProps<FlowCard>) {
  const warning = item.status !== 'declared' && item.status !== 'present';
  const text = item.caption?.description ?? hints[item.kind];
  return <>
    <Handle type="target" position={vertical && active ? Position.Top : Position.Left}/>
    <button className="hg-node" data-kind={item.kind} data-index={item.index} data-compact={compact}
      aria-pressed={active} aria-label={describe(item)} title={describe(item)}>
      {group && <span className="hg-group">{group}</span>}
      <span className="hg-type"><Icon kind={item.kind}/>{(active || compact) && types[item.kind]}</span>
      <span className="hg-copy">
        <strong>{item.path?.split('/').at(-1) ?? nameOf(item)}</strong>
        <span className={warning ? 'hg-warning' : ''}>{warning ? statusNames[item.status] :
          item.path?.includes('/') ? item.path.split('/').slice(0,-1).join('/') : compact ? statusNames[item.status] : item.kind === 'agent' && !active ? 'AI 도구' : text}</span>
      </span>
    </button>
    <Handle type="source" position={vertical ? (active ? Position.Left : Position.Bottom) : Position.Right}/>
  </>;
}
const nodeTypes = {card:Card};
type GraphModel = ReturnType<typeof layout>;
type Commands = { select:(id:number)=>void; center:()=>void };
type Props = {open?:(root?:number,path?:string)=>void; items:Entry[]; links:Relation[]; names:string[]; groups:Sections['groups']; related:(id:number)=>void; ref:Ref<Commands>};

function Canvas({model,selected,overview,select,width,reset}:{
  model:GraphModel; selected:number; overview:boolean; select:(id:number)=>void; width:number; reset:()=>void;
}) {
  const flow = useRef<ReactFlowInstance<FlowCard> | null>(null);
  const [percent,setPercent] = useState(100);
  const nodes:FlowCard[] = [...model.points.values()].map(card=>({
    id:String(card.item.index), type:'card', position:{x:card.left,y:card.top},
    width:card.width, height:card.height,
    data:{item:card.item, active:card.item.index===selected, vertical:model.mobile,
      group:card.group, compact:overview},
  }));
  const edges = model.edges.map(({from,to,field})=>{
    const active = from===selected || to===selected;
    const color = !active ? '#bdcfca' : field==='requires' ? '#9465cc' : field==='checks' ? '#5085d9' : '#138571';
    return {id:from+'-'+field+'-'+to,source:String(from),target:String(to),
      type:model.mobile ? 'smoothstep' : 'default', zIndex:active ? 1 : 0,
      pathOptions:model.mobile ? {offset:5, borderRadius:4} : undefined,
      markerEnd:{type:MarkerType.ArrowClosed,color,width:14,height:14},style:{stroke:color,strokeWidth:active ? 1.6 : 1}};
  });
  const height = model.mobile ? Math.max(340,Math.min(model.height+76,760)) : 580;
  const current = model.points.get(selected)!;
  const initial = {
    zoom:1,
    x:model.mobile ? 0 : overview ? (width-current.width)/2-current.left : (width-model.width)/2,
    y:model.mobile ? Math.min(12,Math.max(height-64-model.height,120-current.top)) :
      height/2-22-(overview ? current.top+current.height/2 : 0),
  };
  // React Flow excludes draggable nodes from pane gestures. Keep the same focal point
  // for two fingers starting on a card. Single-finger dragging stays with React Flow.
  const pinch = useRef<{distance:number; x:number; y:number; zoom:number} | null>(null);
  function pinchCard(event:TouchEvent<HTMLDivElement>) {
    const api = flow.current;
    if (!api || event.touches.length!==2) { pinch.current=null; return; }
    const a = event.touches[0];
    const b = event.touches[1];
    const rect = event.currentTarget.getBoundingClientRect();
    const x = (a.clientX+b.clientX)/2-rect.left;
    const y = (a.clientY+b.clientY)/2-rect.top;
    const distance = Math.hypot(a.clientX-b.clientX,a.clientY-b.clientY);
    if (event.type==='touchstart' && a.target instanceof Element && a.target.closest('.hg-node')) {
      const view = api.getViewport();
      pinch.current = {distance:Math.max(distance,1),x:(x-view.x)/view.zoom,y:(y-view.y)/view.zoom,zoom:view.zoom};
    }
    const start = pinch.current;
    if (!start || event.type!=='touchmove') return;
    const zoom = Math.min(2,Math.max(.05,start.zoom*distance/start.distance));
    void api.setViewport({x:x-start.x*zoom,y:y-start.y*zoom,zoom});
  }
  const zoom = (n:number)=>void flow.current?.zoomTo(Math.max(.05,Math.min(2,n/100)));
  return <div className="hg-canvas" style={{height}}>
    <div className="hg-view" onTouchStartCapture={pinchCard} onTouchMoveCapture={pinchCard}
        onTouchEndCapture={()=>{pinch.current=null;}} onTouchCancelCapture={()=>{pinch.current=null;}}
        role="group" aria-label="선언 항목과 방향선">
      <ReactFlow<FlowCard> defaultNodes={nodes} edges={edges} nodeTypes={nodeTypes}
        onInit={instance=>{flow.current=instance;}} defaultViewport={initial}
        onViewportChange={view=>setPercent(Math.round(view.zoom*100))}
        onNodeClick={(_,node)=>select(node.data.item.index)}
        nodesConnectable={false} elementsSelectable={false} deleteKeyCode={null}
        nodesFocusable={false} edgesFocusable={false} disableKeyboardA11y
        nodesDraggable nodeDragThreshold={4} panOnDrag zoomOnPinch zoomOnDoubleClick={false}
        zoomOnScroll={false} preventScrolling={false} minZoom={.05} maxZoom={2}/>
    </div>
    <div className="hg-zoom">
      <button aria-label="그래프 축소" disabled={percent<=5} onClick={()=>zoom(percent-15)}>−</button>
      <button aria-label="기본 배율로 선택 항목 보기" onClick={()=>void flow.current?.setViewport(initial)}>{percent}%</button>
      <button aria-label="그래프 확대" disabled={percent>=200} onClick={()=>zoom(percent+15)}>＋</button>
      <button aria-label="화면에 맞추기" title="화면에 맞추기" onClick={()=>void flow.current?.fitView({padding:.14,maxZoom:1})}>
        <svg className="hg-icon" viewBox="0 0 24 24" aria-hidden="true"><path d="M9 4H4v5m11-5h5v5M4 15v5h5m11-5v5h-5"/></svg>
      </button>
    </div>
    <button className="hg-reset" onClick={reset}>다시 정렬</button>
  </div>;
}

function Graph({items,links,names,groups,related,ref,open}:Props) {
  const initial = items.find(item=>item.kind==='skill' && links.some(link=>link.from===item.index))
    ?? items.find(item=>item.kind==='agent') ?? items[0];
  const [trail,setTrail] = useState([initial.index]);
  const [cursor,setCursor] = useState(0);
  const [query,setQuery] = useState('');
  const [overview,setOverview] = useState(false);
  const [revision,setRevision] = useState(0);
  const [width,setWidth] = useState(0);
  const shell = useRef<HTMLDivElement>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  const focus = useRef(false);
  const index = new Map(items.map(item=>[item.index,item]));
  const selected = trail[cursor];
  const current = index.get(selected)!;
  const count = groups.filter(group=>group.checks.some(check=>check.entry.index===selected)).length;
  const model = layout(items,links,selected,overview,width);
  const results = query.trim() ? items.filter(item=>matches(item,query)) : [];
  const path = current.alias && current.path ? current.alias+':'+current.path : current.path;
  const file = [current.root == null ? null : names[current.root],path ?? current.alias].filter(Boolean).join(' · ');
  function center() { setRevision(n=>n+1); }
  function jump(position:number) {
    focus.current = true;
    setQuery('');
    setCursor(position);
    center();
  }
  function select(id:number) {
    if (!index.has(id)) return;
    if (selected!==id) setTrail([...trail.slice(0,cursor+1),id]);
    jump(selected===id ? cursor : cursor+1);
  }
  useImperativeHandle(ref,()=>({select,center}));
  useLayoutEffect(()=>{
    const observer = new ResizeObserver(([entry])=>{
      if (entry.contentRect.width) setWidth(Math.round(entry.contentRect.width));
    });
    observer.observe(shell.current!);
    return ()=>observer.disconnect();
  },[]);
  useLayoutEffect(()=>{
    if (!focus.current) return;
    focus.current = false;
    heading.current?.focus({preventScroll:true});
    const canvas = shell.current?.querySelector('.hg-canvas');
    if (canvas && canvas.getBoundingClientRect().bottom < 100) canvas.scrollIntoView({block:'center'});
  },[revision]);

  function branch(group:Relation[],incoming:boolean) {
    if (!group.length) return null;
    const label = incoming ? '들어오는 연결' : '나가는 연결';
    return <section aria-label={label}>
      <h3>{label} · {group.length}</h3>
      {group.map(edge=>{
        const other = index.get(incoming ? edge.from : edge.to)!;
        return <button key={other.index} title={describe(other)} onClick={()=>select(other.index)}>
          <span>{incoming ? '← ' : '→ '}{nameOf(other)}</span>
          <small>{fields[edge.field]} · {edge.line}행</small>
        </button>;
      })}
    </section>;
  }

  return <div ref={shell}>
    <div className="hg-toolbar row between">
      <div className="row">
        <div className="hg-nav">
          <button aria-label="← 이전" disabled={!cursor} onClick={()=>jump(cursor-1)}>←</button>
          <button aria-label="다음 →" disabled={cursor===trail.length-1} onClick={()=>jump(cursor+1)}>→</button>
        </div>
        <div className="row h-tabs">
          <button aria-pressed={!overview} onClick={()=>setOverview(false)}>주변 연결</button>
          <button aria-pressed={overview} onClick={()=>setOverview(true)}>전체 구조</button>
        </div>
        <small>연결 {model.edges.length}개</small>
      </div>
      <input type="search" placeholder="이름·역할·경로 검색" aria-label="선언 항목 검색" value={query}
        onChange={e=>setQuery(e.target.value)}
        onKeyDown={e=>{
          if (e.key==='Enter' && !e.nativeEvent.isComposing && results.length) select(results[0].index);
        }}/>
    </div>
    {query.trim() && <div className="hg-results">
      {!results.length && <p>일치하는 선언 항목이 없습니다.</p>}
      {results.map(item=><button key={item.index} onClick={()=>select(item.index)}>
        <strong>{nameOf(item)}</strong><small>{describe(item)}</small>
      </button>)}
    </div>}
    {width>0 && <Canvas key={[width,overview,revision].join('-')} {...{model,selected,overview,width}} select={id=>{
      select(id);
      const file=index.get(id);
      if (file?.status==='present' && file.path?.toLowerCase().endsWith('.md')) open?.(file.root,file.path);
    }} reset={center}/>}
    <div className="hg-details" data-kind={current.kind}>
      <Icon kind={current.kind}/>
      <div>
        <div className="row">
          <h2 tabIndex={-1} ref={heading}>{nameOf(current)}</h2>
          {current.id && current.id!==nameOf(current) && <code>{current.id}</code>}
        </div>
        <small>{types[current.kind]} · {statusNames[current.status]} · harness.yaml · {current.line}행</small>
      </div>
      <details>
        <summary>상세 보기</summary>
        <p>{current.caption?.description ?? hints[current.kind]}</p>
        <small>설명 출처 · {current.caption ? current.caption.source==='yaml' ? '선언 주석' : '문서 역할' : '종류별 안내'}</small>
        {file && <p>{file}</p>}
        <p>{current.kind==='check' && current.status==='present' ?
          '파일만 확인했으며 검사를 실행하지 않았습니다.' : notes[current.status]}</p>
      </details>
    </div>
    {count>0 && <button className="hw-related" onClick={()=>related(selected)}>연결된 명세 {count}개 · 산출물 보기 →</button>}
    <div className="hg-evidence">
      {branch(model.incoming,true)}{branch(model.outgoing,false)}
      {!model.incoming.length && !model.outgoing.length && !count && <small>이 항목에 선언된 연결이 없습니다.</small>}
    </div>
  </div>;
}

// Astro owns the page. Each live report owns one React root, independent of the other panels.
export function graph(items:Entry[], links:Relation[], names:string[], groups:Sections['groups'], related:Props['related'],open?:Props['open']) {
  const root = document.createElement('section');
  root.className = 'hg';
  root.setAttribute('aria-label','하네스 선언 그래프');
  const instance = createRoot(root);
  const ref = createRef<Commands>();
  instance.render(<Graph {...{items,links,names,groups,related,ref,open}}/>);
  return {root, center:()=>ref.current?.center(), select:(id:number)=>ref.current?.select(id),
    dispose:()=>instance.unmount()};
}
