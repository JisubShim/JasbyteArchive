import { api, button, byId, el, failure } from './api';
import { bindFormatting } from './formatBar';
import { markdown } from './markdown';
import type { Report } from './harness';
import type { Project } from './project-connections';

export type HarnessFile = { key:string; root:number; path:string; kind:string };
type Document = {body:string; revision:string};
type Link = {file:HarnessFile; reason:string; line:number};
type Session = {selected?:string; saved?:string};
const labels:Record<string,string> = {instruction:'지침',skill:'스킬',rule:'규칙',check:'검사'};
const identity = (root:number,path:string)=>root+':'+path.toLowerCase();
const basename = (file:HarnessFile)=>file.path.split('/').at(-1)!;
const isFlow = (file:HarnessFile)=>/^(workflow|workflows|절차|작업[ -]?흐름)\.md$/i.test(basename(file));

function connections(report:Report, files:HarnessFile[]) {
  const index = new Map(files.map(file=>[identity(file.root,file.path),file]));
  const find = (root?:number,path?:string)=>root===undefined || !path ? undefined : index.get(identity(root,path));
  const outgoing = new Map<string,Link[]>();
  const tools = new Map<string,Set<string>>();
  function add(source:HarnessFile|string|undefined,target:HarnessFile|undefined,reason:string,line:number) {
    if (!source || !target) return;
    if (typeof source==='string') {
      if (!tools.has(target.key)) tools.set(target.key,new Set());
      tools.get(target.key)!.add(source);
    } else if (source!==target) {
      const links = outgoing.get(source.key) ?? [];
      if (!links.some(link=>link.file===target)) links.push({file:target,reason,line});
      outgoing.set(source.key,links);
    }
  }
  for (const edge of report.edges) {
    const a=report.nodes[edge.from], b=report.nodes[edge.to];
    add(a.kind==='tool' ? a.path : find(a.root,a.path),find(b.root,b.path),edge.reason,edge.line);
  }
  const declared=report.convention?.items ?? [];
  for (const edge of report.convention?.links ?? []) {
    const a=declared[edge.from], b=declared[edge.to];
    add(a.kind==='agent' ? (a.id==='codex' ? 'Codex' : 'Claude Code') : find(a.root,a.path),
      find(b.root,b.path),'harness.yaml',edge.line);
  }
  return {find,tools,outgoing};
}

// A spanning forest gives each file one place. All outgoing references stay navigable in the reader.
export function fileWorkspace(project:Project,report:Report,session:Session,lock:(value:boolean)=>void,saved:()=>void) {
  const files=report.documents!;
  const {find,tools,outgoing}=connections(report,files);
  const root=el('section','','hf');
  root.setAttribute('aria-label','하네스 파일 연결도');
  const directory=el('div','','hf-directory');
  const reader=el('div','','hf-reader');
  reader.tabIndex=-1;
  const tree=el('div','','hf-tree');
  const search=el('input');
  search.type='search';
  search.placeholder='파일명 또는 경로 검색';
  search.setAttribute('aria-label','Markdown 파일 검색');
  const folder=(file:HarnessFile)=>[project.names.length>1 ? project.names[file.root] : '',
    ...file.path.split('/').slice(0,-1)].filter(Boolean).join('/');
  const location=(file:HarnessFile)=>[folder(file),basename(file)].filter(Boolean).join('/');
  const controls=el('div','','hf-controls');
  controls.append(el('strong','파일 연결도'), search);
  directory.append(controls,tree);
  root.append(directory,reader);
  let pending:AbortController|undefined;
  let editing:AbortController|undefined;
  let saving=false;
  let disposed=false;
  const main=files.filter(f=>labels[f.kind] || isFlow(f));
  const order=(f:HarnessFile)=>f.kind==='instruction'?0:isFlow(f)?1:f.kind==='skill'?3:2;
  main.sort((a,b)=>order(a)-order(b) || location(a).localeCompare(location(b)));
  const core=new Set(main);
  const rest=files.filter(f=>!core.has(f));

  function item(file:HarnessFile) {
    const row=button('',()=>void open(file),'hf-file');
    row.dataset.key=file.key;
    row.title=location(file);
    row.setAttribute('aria-pressed',String(file.key===session.selected));
    const role=isFlow(file)?'절차':labels[file.kind] ?? '문서';
    const info=el('span');
    info.append(el('strong',basename(file)));
    const detail=[folder(file),...(tools.get(file.key) ?? [])].filter(Boolean).join(' · ');
    if (detail) info.append(el('small',detail));
    row.append(info,el('small',role,'hf-role'));
    return row;
  }
  function draw() {
    tree.replaceChildren();
    const query=search.value.toLowerCase().trim();
    if (query) {
      for (const file of files) if (location(file).toLowerCase().includes(query)) tree.append(item(file));
      if (!tree.childElementCount) tree.append(el('p','일치하는 파일이 없어요.','muted'));
      return;
    }
    const placed=new Set<HarnessFile>();
    function branch(file:HarnessFile,parent:HTMLElement,depth:number) {
      if (placed.has(file)) return;
      placed.add(file);
      const group=el('div','','hf-branch');
      group.append(item(file));
      parent.append(group);
      if (depth<3) for (const link of outgoing.get(file.key) ?? []) {
        if (core.has(link.file)) branch(link.file,group,depth+1);
      }
    }
    const sources=main.filter(f=>f.kind==='instruction' || tools.has(f.key));
    for (const file of [...sources,...main]) branch(file,tree,0);
    if (rest.length) {
      const more=el('details');
      more.append(el('summary','기타 문서와 산출물 · '+rest.length));
      for (const file of rest) more.append(item(file));
      tree.append(more);
    }
  }
  search.oninput=draw;
  draw();

  function mark(file:HarnessFile) {
    session.selected=file.key;
    for (const row of tree.querySelectorAll<HTMLButtonElement>('.hf-file')) {
      row.setAttribute('aria-pressed',String(row.dataset.key===file.key));
      if (row.dataset.key===file.key) {
        const more=row.closest('details');
        if (more) more.open=true;
        const box=row.getBoundingClientRect(), area=tree.getBoundingClientRect();
        if (box.top<area.top || box.bottom>area.bottom) tree.scrollTop+=box.top-area.top-10;
      }
    }
  }
  function paint(target:HTMLElement,body:string,source?:HarnessFile) {
    markdown(target,body,{inertLinks:true,imageUrl:()=>undefined,noteReference:href=>{
      if (!source || /^(?:[\\/]|[^/]*:)/.test(href)) return;
      const path=source.path.split('/').slice(0,-1);
      for (const part of href.split('#')[0].replaceAll('%20',' ').split('/')) {
        if (part==='..') {
          if (!path.length) return;
          path.pop();
        } else if (part!=='.') path.push(part);
      }
      // Only follow an existing scan edge. Never send the href to the file API.
      const file=find(source.root,path.join('/'));
      if (!file || !outgoing.get(source.key)?.some(link=>link.file===file)) return;
      const jump=button(basename(file),()=>void open(file),'hf-jump');
      jump.title=location(file);
      return jump;
    }});
  }
  function render(file:HarnessFile,doc:Document) {
    const header=el('div','','row between hf-header');
    const heading=el('div');
    heading.append(el('h2',basename(file)),el('small',location(file)));
    const edit=button('편집',()=>startEdit(file,doc,content,status,edit),'primary');
    const status=el('div','','hf-status');
    status.setAttribute('role','status');
    if (session.saved===file.key) status.textContent='프로젝트 원본에 저장했어요.';
    session.saved=undefined;
    const content=el('div','','hf-content');
    const article=el('article','','markdown');
    if (doc.body.trim()) paint(article,doc.body,file);
    else article.append(el('p','빈 문서입니다.','muted'));
    const steps=el('details','','hf-outline');
    const lists=[...article.querySelectorAll(':scope > ol')].filter(list=>list.children.length>1);
    if (lists.length) {
      steps.append(el('summary',isFlow(file)?'작업 순서 · 문서 기준':'문서의 번호 목록'));
      steps.open=isFlow(file);
      for (const list of lists) {
        const group=el('div','','hf-steps');
        for (const [i,li] of [...list.children].entries()) {
          const title=li.querySelector(':scope > strong:first-child, :scope > p:first-child > strong:first-child')?.textContent || li.textContent || '';
          const label=title.length>38?title.slice(0,38)+'…':title;
          const jump=button((i+1)+'. '+label,()=>{
            li.scrollIntoView({block:'center'});
            li.setAttribute('tabindex','-1');
            (li as HTMLElement).focus({preventScroll:true});
          });
          group.append(jump);
        }
        steps.append(group);
      }
      content.append(steps);
    }
    const links=outgoing.get(file.key) ?? [];
    // Exact inline skill names are hints only. Keep duplicate installations distinct.
    const mentions=new Set([...article.querySelectorAll('code')].filter(c=>!c.closest('pre')).map(c=>c.textContent));
    const skills=main.filter(f=>f.kind==='skill' && mentions.has(f.path.split('/').at(-2) ?? '') &&
      !links.some(link=>link.file===f));
    if (links.length || skills.length) {
      const refs=el('details','','hf-refs');
      refs.append(el('summary','연결 문서 '+links.length+(skills.length?' · 스킬 이름 일치 '+skills.length:'')));
      for (const link of links) refs.append(button(location(link.file)+' · '+link.reason+' '+link.line+'행',()=>void open(link.file)));
      for (const skill of skills) refs.append(button(location(skill)+' · 이름 일치',()=>void open(skill)));
      content.append(refs);
    }
    content.append(article);
    header.append(heading,edit);
    reader.replaceChildren(header,status,content);
    reader.scrollTop=0;
  }
  async function open(file:HarnessFile,move=true) {
    if (editing || disposed) return;
    if (search.value && !location(file).toLowerCase().includes(search.value.trim().toLowerCase())) {
      search.value='';draw();
    }
    mark(file);
    pending?.abort();
    const request=pending=new AbortController();
    reader.replaceChildren(el('p',basename(file)+' 여는 중…','muted'));
    if (move && (root.clientWidth<740 || reader.getBoundingClientRect().top < -60))
      reader.scrollIntoView({block:'start'});
    try {
      const doc=await api<Document>(url(file),{method:'POST',signal:AbortSignal.any([request.signal,AbortSignal.timeout(30000)])});
      if (!request.signal.aborted) render(file,doc);
    } catch (error) {
      if (!request.signal.aborted) failure(reader,error,()=>void open(file));
    }
  }
  const url=(file:HarnessFile)=>'/harness/'+project.id+'/documents/'+file.key;

  function startEdit(file:HarnessFile,doc:Document,content:HTMLElement,status:HTMLElement,edit:HTMLButtonElement) {
    const form=byId<HTMLTemplateElement>('harness-editor').content.firstElementChild!.cloneNode(true) as HTMLFormElement;
    const body=form.querySelector('textarea')!;
    const toggle=form.querySelector<HTMLButtonElement>('[data-preview]')!;
    const cancel=form.querySelector<HTMLButtonElement>('[data-cancel]')!;
    const save=form.querySelector<HTMLButtonElement>('button[type=submit]')!;
    const preview=el('article','','markdown');
    body.value=doc.body;
    preview.hidden=true;
    body.after(preview);
    content.replaceChildren(form);
    edit.hidden=true;
    directory.inert=true;
    lock(true);
    status.textContent='저장하면 프로젝트의 파일이 변경됩니다.';
    reader.scrollTop=0;
    const controller=editing=new AbortController();
    bindFormatting(form,body,controller.signal);
    const dirty=()=>body.value!==doc.body;
    function reset() {
      controller.abort();
      editing=undefined;
      directory.inert=false;
      lock(false);
    }
    body.oninput=()=>{save.disabled=!dirty();};
    save.disabled=true;
    body.focus({preventScroll:true});
    window.addEventListener('beforeunload',event=>{
      if (dirty() || saving) {event.preventDefault();event.returnValue=true;}
    },{signal:controller.signal});
    toggle.onclick=()=>{
      body.hidden=!body.hidden;
      preview.hidden=!body.hidden;
      form.querySelector<HTMLElement>('#formats')!.hidden=body.hidden;
      toggle.textContent=body.hidden?'원문 편집':'미리보기';
      if (body.hidden) paint(preview,body.value);
      else body.focus();
    };
    cancel.onclick=()=>{
      if (saving || (dirty() && !confirm('저장하지 않은 변경을 버리고 원본을 다시 열까요?'))) return;
      reset();
      void open(file);
    };
    form.onsubmit=async event=>{
      event.preventDefault();
      if (saving || !dirty()) return;
      saving=true;
      body.readOnly=true;
      cancel.disabled=save.disabled=toggle.disabled=true;
      status.textContent='원본 확인 후 저장 중…';
      try {
        await api(url(file),{method:'PUT',body:JSON.stringify({revision:doc.revision,body:body.value})});
        if (disposed) return;
        reset();
        session.saved=file.key;
        saved();
      } catch (error) {
        if (!disposed) {
          failure(status,error);
          status.append(el('small','입력은 유지했어요. 취소하면 현재 원본을 다시 엽니다.'));
          body.readOnly=false;
          cancel.disabled=save.disabled=toggle.disabled=false;
        }
      } finally { saving=false; }
    };
  }

  const previous=files.find(file=>file.key===session.selected);
  if (previous) void open(previous,false);
  else {
    const intro=el('div','','hf-intro');
    intro.append(el('strong','어디서 시작할까요?'),el('p','파일을 선택하면 본문과 연결된 문서를 볼 수 있어요. 선은 문서 참조를 나타냅니다.'));
    for (const file of main.filter(f=>isFlow(f) || f.kind==='instruction').slice(0,5))
      intro.append(button('열기  →  '+location(file),()=>void open(file)));
    reader.append(intro);
  }
  return {root,openPath:(slot?:number,path?:string)=>{
    const file=find(slot,path);
    if (file) { root.scrollIntoView({block:'start'}); void open(file); }
  },dispose:()=>{
    disposed=true;
    pending?.abort();
    if (editing) { editing.abort(); lock(false); }
  }};
}
