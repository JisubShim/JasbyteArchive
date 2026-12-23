import { useRef, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { nameOf, statusNames, types, type Entry } from './harness-layout';
import type { Route, Sections, Workflow } from './harness-sections';

const icons = {
  start:'M12 6Q7 3 2 5v14q5-2 10 1 5-3 10-1V5q-5-2-10 1v14',
  task:'M7 7l-5 5 5 5m10-10 5 5-5 5M14 4l-4 16',
  choice:'M6 8v8m0-8a3 3 0 1 0 0-6 3 3 0 0 0 0 6m0 8a3 3 0 1 0 0 6 3 3 0 0 0 0-6m12-8a3 3 0 1 0 0-6 3 3 0 0 0 0 6m0 0q0 10-9 10',
  check:'M9 5H5v16h14V5h-4 M9 3h6v4H9z M8 14l3 3 5-6',
  finish:'M5 22V3q4-2 8 0t7 0v11q-3 2-7 0t-8 0',
  doc:'M5 2h9l5 5v15H5z M14 2v6h5 M9 12h6 M9 16h5',
  retry:'M4 5v6h6M4 11a8 8 0 1 1 2 7',
};
function Icon({kind}:{kind:keyof typeof icons}) {
  return <svg aria-hidden="true" viewBox="0 0 24 24"><path d={icons[kind]}/></svg>;
}
type Props = {data:Sections;open:(index:number)=>void};
function Evidence({entry,line,open}:{entry:Entry;line?:number;open:Props['open']}) {
  return <details>
    <summary>{nameOf(entry)} <small>{types[entry.kind]} · {statusNames[entry.status]}</small></summary>
    {entry.caption && <p>{entry.caption.description}</p>}
    <code>{[entry.alias,entry.path].filter(Boolean).join(':') || '경로 비공개'}</code>
    <small>{line && '작성자가 지정한 '+line+'행 · '}선언 위치 harness.yaml {entry.line}행</small>
    <button onClick={()=>open(entry.index)}>구성 요소에서 보기 →</button>
  </details>;
}

function Diagram({route,data,open}:Props & {route:Route}) {
  const [id,setId] = useState(route.focus);
  const [branch,setBranch] = useState(false);
  const [options,setOptions] = useState(new Map<string,number>());
  const heading = useRef<HTMLHeadingElement>(null);
  const map = useRef<HTMLDivElement>(null);
  const position = route.steps.findIndex(step=>step.id===id);
  const active = route.steps[position];
  const decision = branch ? active.branch : undefined;
  const option = active.options[options.get(id) ?? 0];
  const check = option && data.index.get(option.check);
  const target = decision ? route.steps.find(step=>step.id===decision.resume) : route.steps[position+1];
  function select(step:string, side=false) {
    setId(step);
    setBranch(side);
    heading.current?.focus({preventScroll:true});
    if ((map.current?.clientWidth ?? 0) < 390) heading.current?.scrollIntoView({block:'nearest'});
  }
  return <div className="hw-stage">
    <div className="hw-map" ref={map}>
      <div className="row between hw-legend"><span><Icon kind="choice"/> 선언된 흐름</span>
        <span><i/>진행<i/>조건 분기</span></div>
      <ol aria-label="작업 순서">
        {route.steps.map((step,i)=>{
          const end = i===route.steps.length-1;
          const kind = step.options.length ? 'check' : !i ? 'start' : end ? 'finish' : step.branch ? 'choice' : 'task';
          const other = step.branch;
          const resume = route.steps.find(s=>s.id===other?.resume);
          const back = route.steps[i+1]?.branch?.resume===step.id;
          return <li key={step.id}>
            <div className="hw-main">
              <button className="hw-step" aria-pressed={id===step.id && !branch} onClick={()=>select(step.id)}>
                <span className={'hw-symbol hw-'+kind}><Icon kind={kind}/></span>
                <span><strong>{step.title}</strong><small>{step.summary}</small></span>
                <span className="hw-number">{String(i+1).padStart(2,'0')}</span>
              </button>
              {!end && <span className="hw-down">{step.next}</span>}
            </div>
            {other && <>
              <span className="hw-side">{other.when}</span>
              <button className="hw-fork" aria-pressed={id===step.id && branch}
                aria-label={other.when+' · '+other.title} onClick={()=>select(step.id,true)}>
                <strong>{other.title}</strong>
                <small>{resume ? '↩ '+resume.title : '여기서 종료'}</small>
              </button>
            </>}
            {back && !other && <div className="hw-return" aria-hidden="true"><span>복귀</span></div>}
          </li>;
        })}
      </ol>
    </div>
    <div className="hw-detail" aria-live="polite">
      <div>
        <div className="hw-caption"><Icon kind={decision ? 'retry':'check'}/>
          {decision ? decision.when+' · 조건 분기' : '단계 '+(position+1)+' / '+route.steps.length}</div>
        <h2 ref={heading} tabIndex={-1}>{decision?.title ?? active.title}</h2>
        <p>{decision?.description ?? active.description}</p>
      </div>
      {!decision && option && check && <div>
        <h3>위험도별 검사 예시</h3>
        <div className="hw-risk" role="group" aria-label="변경 위험도">
          {active.options.map((item,i)=><button key={item.label} aria-pressed={option===item}
            onClick={()=>setOptions(new Map(options).set(id,i))}>{item.label}</button>)}
        </div>
        <div className="hw-tip">
          <strong>{nameOf(check)} · {statusNames[check.status]}</strong>
          <p>{option.description}</p>
          <button onClick={()=>open(check.index)}>검사 파일 보기 →</button>
        </div>
      </div>}
      <div className="hw-refs" key={active.id}>
        <h3>단계 근거</h3>
        {active.refs.map(ref=><Evidence key={ref.index+'-'+ref.line} entry={data.index.get(ref.index)!} line={ref.line} open={open}/>)}
        <small>harness.workflow.yaml · {active.line}행</small>
      </div>
      <button className="hw-next" onClick={()=>select(target?.id ?? route.steps[0].id)}>
        {target ? (decision?'복귀':active.next ?? '다음 단계')+' · '+target.title+' →' : '흐름 종료 · 처음으로 ↺'}
      </button>
    </div>
  </div>;
}

function WorkflowView({routes,...props}:Props & {routes:Route[]}) {
  const [current,setCurrent] = useState(routes[0]);
  const label = (route:Route)=>(route.agent==='codex'?'Codex':'Claude Code')+' · '+route.title;
  return <>
    <div className="row between hw-bar">
      <small>읽기 전용 · 실제 실행 상태와 승인 여부는 추적하지 않아요.</small>
      {routes.length>1 ? <label className="row">요청 유형
        <select value={current.id} onChange={event=>setCurrent(routes.find(r=>r.id===event.target.value)!)}>
          {routes.map(route=><option key={route.id} value={route.id}>{label(route)}</option>)}
        </select>
      </label> : <strong>{label(current)}</strong>}
    </div>
    <Diagram key={current.id} route={current} {...props}/>
  </>;
}

export function workflow(model:Workflow|undefined,data:Sections,open:Props['open']) {
  const root = document.createElement('section');
  root.className = 'hw-flow';
  root.setAttribute('aria-label','하네스 워크플로우');
  const instance = createRoot(root);
  const routes = model?.routes;
  if (routes?.length) instance.render(<WorkflowView {...{routes,data,open}}/>);
  else {
    const reason = !model ? '선언된 워크플로우가 없어요.' : model.status==='limit' ? '파일 크기나 분석 한도를 초과했어요.' :
      model.error?.message ?? '절차 파일에 접근할 수 없어요.';
    instance.render(<div className="hw-empty"><h2>{reason}</h2>
      <p>harness.yaml과 같은 폴더의 harness.workflow.yaml {model?.error?.line && model.error.line+'행'}을 확인하세요.</p>
      <p>구성 요소와 산출물은 계속 탐색할 수 있어요.</p></div>);
  }
  return {root,dispose:()=>instance.unmount()};
}
