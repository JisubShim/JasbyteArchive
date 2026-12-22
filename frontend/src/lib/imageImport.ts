import { marked } from 'marked';
import { api, byId, button, el, request, RequestError } from './api';
import { toPng, type bindClipboardImages } from './clipboardImages';
import { insertText } from './formatBar';
import { htmlPictures } from './noteImageLayout';
import { dialog } from './organization';
import '../styles/imageImport.css';

interface Item {
  occurrence_id:number; start:number; end:number; url:string; alt:string;
  html:boolean; center:boolean; width:string; allowed:boolean;
}
interface Preview { preview_id:string; items:Item[] }
interface Entry { entry_id:string; occurrence_ids:number[]; url:string }
interface Batch { batch_id:string; entries:Entry[] }
interface Ready { id:string; png:Blob; preview:string }
interface Context { attempt_id?:string; note_id?:string; etag?:string }
const limit=32*1024*1024;

function replacement(source:string,item:Item,id:string) {
  const path='../jasbyte-images/'+id+'.png';
  const raw=source.slice(item.start,item.end);
  if(!item.html) {
    const at=raw.indexOf(item.url,raw.indexOf('](')+2);
    if(at<0) throw new Error('주소를 확인할 수 없습니다.');
    return raw.slice(0,at)+path+raw.slice(at+item.url.length);
  }
  const title=item.center || item.width!=='auto'
    ? ' "jasbyte-image-v1 '+(item.center?'center':'default')+' '+item.width+'"' : '';
  const alt=item.alt.replace(/[\\[\]*_!<>|]/g,'\\$&');
  // A preceding HTML block can absorb the new Markdown until the next blank line.
  const gap=item.start>0 && !source.slice(0,item.start).endsWith('\n\n') ? '\n\n' : '';
  return gap+'!['+alt+']('+path+title+')';
}

function summarize(source:string) {
  if(!/https?:\/\//i.test(source)) return 0;
  let count=0;
  try {
    marked.walkTokens(marked.lexer(source),token=>{
      if(token.type==='image' && /^https?:\/\//i.test(token.href)) count++;
      if(token.type==='html' && token.block) count+=htmlPictures(token.raw)?.length??0;
    });
  } catch { return 0; }
  return count;
}

export function bindImageImport(body:HTMLTextAreaElement,images:ReturnType<typeof bindClipboardImages>,
    context:()=>Context,showSource:()=>void,signal:AbortSignal) {
  const trigger=byId<HTMLButtonElement>('import-images');
  let composing=false;
  let timer=0;
  function refresh() {
    const count=summarize(body.value);
    trigger.hidden=!count;
    trigger.textContent='외부 이미지 가져오기 · '+count;
  }
  refresh();
  body.addEventListener('input',()=>{
    clearTimeout(timer);
    timer=window.setTimeout(refresh,180);
  });
  body.addEventListener('compositionstart',()=>{composing=true;});
  body.addEventListener('compositionend',()=>{composing=false;});
  signal.addEventListener('abort',()=>clearTimeout(timer));
  trigger.onclick=()=>{
    if(composing || body.readOnly || body.matches(':disabled')) return;
    const source=body.value;
    const {selectionStart,selectionEnd,selectionDirection,scrollTop}=body;
    const {etag,...identity}=context();
    const headers:Record<string,string>=etag?{'If-Match':etag}:{};
    const {box,form,fields,message,save}=dialog('외부 이미지 가져오기');
    box.classList.add('image-import');
    const status=el('p','본문에서 이미지 위치를 확인하고 있습니다.','muted');
    status.setAttribute('role','status');
    const list=el('div','','picture-list');
    const tools=el('div','','row');
    const note=el('small','','muted');
    fields.append(status,tools,list,note);
    const ready=new Map<string,Ready>();
    const selected=new Set<number>();
    const failures=new Map<string,string>();
    let items:Item[]=[];
    let applied=false;
    let task=new AbortController();
    let batchId='';
    save.disabled=true;
    save.textContent='선택 확인';
    box.oncancel=e=>{if(composing) e.preventDefault();};
    box.addEventListener('keydown',event=>{
      if(event.isComposing && ['Enter','Escape'].includes(event.key)) event.preventDefault();
      if((event.ctrlKey||event.metaKey) && event.code==='KeyS') event.preventDefault();
    });
    function stop() {
      task.abort();
      if(batchId) void apiCancel(batchId);
      batchId='';
    }
    async function apiCancel(batch_id:string) {
      try { await request('/image-imports/cancel',{method:'POST',body:JSON.stringify({batch_id})}); }
      catch { byId('image-status').textContent='서버 중단 확인 실패 · 남은 요청은 보내지 않습니다.'; }
    }
    const leave=()=>box.close();
    window.addEventListener('pagehide',leave,{once:true});
    signal.addEventListener('abort',leave,{once:true});
    box.addEventListener('close',()=>{
      stop();
      window.removeEventListener('pagehide',leave);
      signal.removeEventListener('abort',leave);
      for(const r of ready.values()) URL.revokeObjectURL(r.preview);
      if(!applied && body.value===source) {
        body.setSelectionRange(selectionStart,selectionEnd,selectionDirection);
        body.scrollTop=scrollTop;
        trigger.focus({preventScroll:true});
      }
    });
    function check() {
      if(!box.open || task.signal.aborted || body.value!==source || context().etag!==etag)
        throw new Error('입력이 변경됐습니다. 닫고 다시 선택하세요.');
    }
    function post(data:object) {
      return {method:'POST',headers,body:JSON.stringify({...identity,...data}),
        signal:AbortSignal.any([task.signal,AbortSignal.timeout(30000)])};
    }
    async function preview() {
      const result=await api<Preview>('/image-imports/preview',post({body:source}));
      check();
      let end=0;
      for(const item of result.items) {
        if(item.start<end || item.start>=item.end || item.end>source.length ||
            !source.slice(item.start,item.end).includes(item.url))
          throw new Error('이미지 표기 위치가 바뀌었습니다. 본문을 확인하세요.');
        end=item.end;
      }
      return result;
    }
    function report(e:unknown) {
      if(!box.open) return;
      save.disabled=true;
      status.textContent='가져오기를 계속할 수 없습니다.';
      message.textContent=e instanceof Error ? e.message : '목록을 다시 확인하세요.';
    }
    function run(label:string,action:()=>Promise<void>) {
      save.textContent=label;
      save.disabled=false;
      form.onsubmit=event=>{
        event.preventDefault();
        if(save.disabled) return;
        save.disabled=true;
        message.textContent='';
        void action().catch(report);
      };
    }
    function row(item:Item) {
      const line=el('div','','picture-row');
      const label=el('label');
      const name=item.alt||'이미지 '+item.occurrence_id;
      label.append(el('strong',item.occurrence_id+'. '+name));
      const meta=[URL.parse(item.url)?.hostname || '잘못된 주소',item.center?'가운데':'기본 정렬',item.width==='auto'?'원래 너비':item.width];
      const duplicates=items.filter(i=>i.url===item.url).length;
      if(duplicates>1) meta.push('같은 주소 '+duplicates+'곳');
      const pos=source.slice(0,item.start).split('\n').length;
      const url=el('details');
      url.append(el('summary',pos+'행 · 주소 보기'),el('code',item.url));
      line.append(label,el('small',meta.join(' · '),'muted'),url);
      if(!item.allowed) line.append(el('small','지원하지 않는 주소입니다. 이미지 자체를 복사해 붙여넣으세요.','error'));
      list.append(line);
      return {label,line};
    }
    const chosen=()=>items.filter(i=>selected.has(i.occurrence_id));
    function choose(previewId:string) {
      list.replaceChildren();
      const checks=new Map<number,HTMLInputElement>();
      function update() {
        const total=new Set(chosen().map(i=>i.url)).size;
        status.textContent=items.length ? '전체 '+items.length+'곳 중 '+selected.size+'곳 선택 · 주소 '+total+'개' :
          '지원하는 이미지가 없습니다. 이미지 자체를 붙여넣거나 원문 표기를 확인하세요.';
        save.disabled=total===0 || total>20;
      }
      function all(value:boolean) {
        selected.clear();
        for(const [id,check] of checks) {
          check.checked=value;
          if(value) selected.add(id);
        }
        update();
      }
      tools.replaceChildren(button('전체 선택',()=>all(true)),button('선택 해제',()=>all(false)));
      for(const item of items) {
        const {label}=row(item);
        const input=el('input');
        input.type='checkbox';
        input.disabled=!item.allowed;
        input.checked=selected.has(item.occurrence_id);
        if(item.allowed) checks.set(item.occurrence_id,input);
        input.onchange=()=>{
          if(input.checked) selected.add(item.occurrence_id); else selected.delete(item.occurrence_id);
          update();
        };
        label.prepend(input);
      }
      note.textContent='한 번에 주소 20개까지 · 장당 8 MiB · 합계 32 MiB. 아직 외부에 요청하지 않습니다.';
      run('선택 확인',()=>prepare(previewId,chosen()));
      update();
    }
    async function prepare(previewId:string,targets:Item[]) {
      check();
      tools.replaceChildren();
      list.querySelectorAll('input').forEach(input=>input.disabled=true);
      const batch=await api<Batch>('/image-imports/prepare',post({
        preview_id:previewId,body:source,occurrence_ids:targets.map(i=>i.occurrence_id)
      }));
      check();
      batchId=batch.batch_id;
      list.replaceChildren();
      for(const entry of batch.entries) {
        const line=el('div','','picture-row');
        line.append(el('strong','위치 '+entry.occurrence_ids.join(', ')),el('code',entry.url));
        list.append(line);
      }
      status.textContent=targets.length+'곳의 이미지 주소 '+batch.entries.length+'개를 요청합니다.';
      note.textContent='Velog 이미지 서버에서 요청 주소와 접속 IP, 시각을 알 수 있습니다. 노트 본문은 전송하지 않습니다. 보낸 요청은 취소해도 회수되지 않습니다.';
      tools.append(button('선택으로 돌아가기',async()=>{
        stop();
        task=new AbortController();
        ready.forEach(r=>URL.revokeObjectURL(r.preview));
        ready.clear();
        failures.clear();
        try { choose((await preview()).preview_id); } catch(e) {report(e);}
      }));
      run('선택한 주소 '+batch.entries.length+'개 가져오기',()=>receive(batch.entries));
      save.focus();
    }
    async function receive(entries:Entry[]) {
      tools.replaceChildren(button('남은 요청 중단',stop));
      let done=0;
      for(const entry of entries) {
        if(task.signal.aborted) break;
        check();
        status.textContent='이미지 가져오는 중 · '+(done+1)+' / '+entries.length;
        try {
          const response=await request('/image-imports/fetch',post({batch_id:batchId,entry_id:entry.entry_id,confirmed:true}));
          const png=await toPng(await response.blob());
          check();
          const size=[...ready.values()].reduce((n,v)=>n+v.png.size,images.pendingBytes());
          if(size+png.size>limit) throw new RangeError('저장 대기 이미지가 32 MiB를 넘습니다. 나눠서 저장하세요.');
          ready.set(entry.url,{id:crypto.randomUUID(),png,preview:URL.createObjectURL(png)});
          failures.delete(entry.url);
        } catch(error) {
          if(task.signal.aborted) break;
          if(error instanceof RequestError && [403,404,409].includes(error.status)) throw error;
          failures.set(entry.url,error instanceof RequestError || error instanceof RangeError ?
            error.message : '이미지를 읽지 못했습니다.');
          if(error instanceof RequestError && error.code==='IMAGE_BATCH_LIMIT') break;
        }
        done++;
      }
      if(!box.open) return;
      stop();
      task=new AbortController();
      review();
    }
    function review() {
      check();
      list.replaceChildren();
      tools.replaceChildren();
      const ok=chosen().filter(i=>ready.has(i.url));
      const missing=chosen().filter(i=>!ready.has(i.url));
      for(const item of chosen()) {
        const {line}=row(item);
        const image=ready.get(item.url);
        if(!image) line.append(el('small',failures.get(item.url)??'중단됨 · 원문 유지','error'));
        else {
          const thumb=el('img');
          thumb.alt=item.alt;
          thumb.src=image.preview;
          line.append(thumb,el('code',replacement(source,item,image.id)));
        }
      }
      status.textContent='준비 완료 '+ok.length+'곳 · 실패 또는 중단 '+missing.length+'곳';
      note.textContent='적용한 위치의 원격 표기는 글을 저장하면 로컬 링크로 바뀝니다. 원본이 필요하면 먼저 Markdown을 내보내세요. 기존 게시본은 유지됩니다.';
      if(missing.length) tools.append(button('실패·중단 항목 다시 확인',async()=>{
        save.disabled=true;
        tools.replaceChildren();
        try { await prepare((await preview()).preview_id,missing); } catch(e) {report(e);}
      }));
      run(ok.length+'곳 본문에 적용',async()=>{
        check();
        let text=source;
        for(const item of [...ok].reverse()) text=text.slice(0,item.start)+
          replacement(source,item,ready.get(item.url)!.id)+text.slice(item.end);
        if(new TextEncoder().encode(text).length>256*1024) throw new Error('본문이 256 KiB를 넘습니다. 선택을 줄여 주세요.');
        const references=new Map<string,number>();
        marked.walkTokens(marked.lexer(text),token=>{
          if(token.type==='image') references.set(token.href,(references.get(token.href)??0)+1);
        });
        for(const [url,image] of ready) {
          if(references.get('../jasbyte-images/'+image.id+'.png')!==ok.filter(i=>i.url===url).length)
            throw new Error('변환한 링크를 읽을 수 없습니다. 이미지 위아래에 빈 줄을 추가한 뒤 다시 시도하세요.');
        }
        for(const image of ready.values()) images.add(image.id,image.png);
        applied=true;
        box.close();
        showSource();
        body.focus({preventScroll:true});
        body.select();
        insertText(body,text);
        body.scrollTop=scrollTop;
        byId('image-status').textContent=ok.length+'곳 적용 · 글을 저장하면 이미지도 보관됩니다.';
      });
      save.disabled=!ok.length;
      if(ok.length) save.focus();
    }
    form.onsubmit=event=>event.preventDefault();
    box.showModal();
    void preview().then(p=>{
      items=p.items;
      choose(p.preview_id);
    }).catch(report);
  };
  return trigger;
}
