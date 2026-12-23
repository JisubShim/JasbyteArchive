import { createRef, useImperativeHandle, useLayoutEffect, useRef, useState, type Ref } from 'react';
import { createRoot } from 'react-dom/client';
import { fields, matches, nameOf, statusNames, types, type Entry } from './harness-layout';
import type { Sections } from './harness-sections';

type Selection = {file?:number; check?:number};
type Navigate = {show:(target:Selection)=>void};
type Props = {data:Sections; open:(index:number)=>void; ref:Ref<Navigate>};

function FileRow({item,line,focus}:{item:Entry;line?:number;focus?:number}) {
  return <div className="hw-file" data-file={item.index} data-focus={focus===item.index}>
    <strong>{types[item.kind]}</strong>
    <div>
      <span>{nameOf(item)}</span>
      {item.caption && <small>{item.caption.description}</small>}
      <code>{[item.alias,item.path].filter(Boolean).join(':') || '경로 비공개'}</code>
      <small>harness.yaml · {item.line}행{line && line!==item.line && ' · 연결 '+line+'행'}</small>
    </div>
    <span data-state={item.status}>{statusNames[item.status]}</span>
  </div>;
}

function Library({data,open,ref}:Props) {
  const [query,setQuery] = useState('');
  const [target,setTarget] = useState<Selection>({});
  const root = useRef<HTMLDivElement>(null);
  const check = target.check==null ? undefined : data.index.get(target.check);
  const visible = data.groups.filter(({spec,documents,checks})=>
    (!check || checks.some(c=>c.entry.index===check.index)) &&
    [spec,...documents.map(d=>d.entry),...checks.map(c=>c.entry)].some(e=>matches(e,query)));
  useImperativeHandle(ref,()=>({show(next){setQuery('');setTarget(next);}}));
  useLayoutEffect(()=>{
    if (target.file==null && target.check==null) return;
    const selected = root.current?.querySelector<HTMLElement>('[data-file="'+target.file+'"]');
    const group = selected?.closest('details') ?? root.current?.querySelector('details');
    if (!group) return;
    group.open=true;
    group.querySelector('summary')?.focus({preventScroll:true});
    (selected ?? group).scrollIntoView({block:'nearest'});
  },[target]);

  return <div ref={root}>
    <div className="row between hw-libbar">
      <h2>기능별 산출물 · 명세 {visible.length}개</h2>
      <input type="search" aria-label="산출물 검색" placeholder="명세·경로·상태·검사 검색" value={query}
        onChange={event=>setQuery(event.target.value)}/>
    </div>
    {check && <div className="row hw-filter">{nameOf(check)}에 연결된 명세
      <button onClick={()=>{setTarget({});setQuery('');}}>모두 보기</button></div>}
    {!visible.length && <p>일치하는 산출물이 없습니다.</p>}
    {visible.map(({spec,documents,checks})=>{
      const problems = [spec,...documents.map(d=>d.entry)].filter(e=>e.status!=='present');
      return <details key={spec.index} className="hw-bundle">
        <summary>
          {nameOf(spec)} <small>{spec.id!==nameOf(spec) && spec.id} · 문서 {documents.length+1}개 · 검사 {checks.length}개</small>
          {!!problems.length && <span className="h-alert">확인 필요 {problems.length}개</span>}
        </summary>
        <FileRow item={spec} focus={target.file}/>
        {documents.map(({entry,edge})=><FileRow item={entry} focus={target.file} line={edge.line} key={entry.index}/>)}
        <div className="row hw-checks">
          {checks.length ? '연결된 검사' : '지정된 검사 없음'}
          {checks.map(({entry,edge})=><button key={entry.index} onClick={()=>open(entry.index)}>
            {nameOf(entry)} · {statusNames[entry.status]} · {fields[edge.field]} {edge.line}행 →
          </button>)}
        </div>
      </details>;
    })}
  </div>;
}

export function artifacts(data:Sections,open:Props['open']) {
  const root = document.createElement('section');
  root.setAttribute('aria-label','하네스 산출물');
  root.className = 'hw-library';
  const instance = createRoot(root);
  const ref = createRef<Navigate>();
  instance.render(<Library {...{data,open,ref}}/>);
  return {root, show:(target:Selection)=>ref.current?.show(target),dispose:()=>instance.unmount()};
}
