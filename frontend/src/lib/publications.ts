import { api, button, byId, el, failure, link, load, RequestError } from './api';
import { match } from './blog';

export interface Post { title:string; tags:string[]; body:string }
interface Copy { id:string; at:string; post:Post; images:number }
interface EventRow { action:string; at:string; url:string; export_id?:string; final?:Post; replaced:boolean }
export interface Summary {
  id:string; draft_id?:string; title:string; url?:string; status:string; confirmed_at?:string;
  pending?:boolean; recovery?:Post; note?:{id:string;title?:string;state:string};
  changed:boolean; source_issue:boolean; prepared:boolean;
}
interface History extends Summary { revision:string; exports:Copy[]; events:EventRow[]; current?:Post }

const path = '/blog/publications';
export const historyUrl = (id:string)=>'/blog/?publication=' + id;
const date = (stamp:string)=>new Date(stamp).toLocaleString('ko-KR');
export function label(item:Summary) {
  if (item.pending) return '연결 미완료';
  return [item.status === 'withdraw' ? '내림 확인' : item.confirmed_at ? '게시 확인' : '미게시',
    item.confirmed_at && date(item.confirmed_at),item.prepared && '내보내기 준비됨',
    item.changed && '원고 변경',item.source_issue && '출처 확인 필요'].filter(Boolean).join(' · ');
}

export function guard(root:HTMLElement) {
  let dirty = false;
  root.addEventListener('input',()=>{ dirty = true; });
  window.addEventListener('beforeunload',event=>{
    if (dirty && root.isConnected) event.preventDefault();
  });
  return ()=>{ dirty = false; };
}

export function field<T extends HTMLElement>(text:string,node:T) {
  const host = el('label',text);
  host.append(node);
  return host;
}

export function check(root:HTMLElement,text:string) {
  const input = el('input');
  input.type = 'checkbox';
  const row = el('label','','row confirmation');
  row.append(input,el('span',text));
  root.append(row);
  return input;
}

export function postView(name:string,post:Post) {
  const view = el('div','','stack');
  view.append(el('strong',name),el('p',post.title),el('small',post.tags.join(', ')),el('pre',post.body,'post-text'));
  return view;
}

export function comparison(a:Post,b:Post,left:string,right:string) {
  const host = el('div','','stack');
  const fields = [a.title !== b.title && '제목',JSON.stringify(a.tags)!==JSON.stringify(b.tags) && '태그',
    a.body !== b.body && '본문'].filter(Boolean);
  host.append(el('p',fields.length ? '달라진 항목 · ' + fields.join(', ') : '제목·태그·본문 일치','muted'));
  const pair = el('div','','comparison');
  pair.append(postView(left,a),postView(right,b));
  if (a.body !== b.body) {
    const x = a.body.split('\n'), y = b.body.split('\n');
    let start = 0, end = 0;
    const length = Math.min(x.length,y.length);
    while (start < length && x[start] === y[start]) start++;
    while (end < length-start && x[x.length-end-1] === y[y.length-end-1]) end++;
    [x,y].forEach((lines,i)=>{
      const pre = pair.querySelectorAll('pre')[i];
      const mark = el('mark',lines.slice(start,lines.length-end).join('\n') || '∅');
      pre.replaceChildren(lines.slice(0,start).join('\n') + (start ? '\n' : ''),mark,
        (end ? '\n' : '') + lines.slice(lines.length-end).join('\n'));
    });
  }
  host.append(pair);
  return host;
}

async function detail(root:HTMLElement, id:string) {
  const item = await api<History>(path + '/' + id);
  root.replaceChildren(el('h2','게시 결과 기록'),el('strong',label(item)));
  if (item.pending) {
    root.append(button('기존 글 연결 재개',()=>byId('velog-import').dispatchEvent(new CustomEvent('resume',{detail:item}))));
    return;
  }
  if (item.note) {
    if (item.note.state === 'active') root.append(link(item.note.title || '연결한 기록','/notes/view/?id=' + item.note.id));
    else root.append(el('p','연결한 기록을 열 수 없습니다. 휴지통·보관·색인 상태를 확인하세요.'));
    root.append(el('p','이 글을 수정했거나 다시 게시했다면 기존 Velog 글 연결에서 같은 주소로 확인하세요.'));
  }
  const last = item.events.findLast(event=>event.action !== 'withdraw');
  const baseline = item.exports.find(copy=>copy.id === last?.export_id);
  if (baseline && item.current) root.append(comparison(baseline.post,item.current,'게시 당시 원고','현재 원고'));
  for (const event of [...item.events].reverse()) {
    const row = el('details');
    const title = event.action === 'withdraw' ? '내림' : event.action === 'update' ? '수정' : '게시';
    row.append(el('summary',title + ' 확인 · ' + date(event.at) + ' · ' + event.url));
    const copy = item.exports.find(c=>c.id === event.export_id);
    if (event.final && copy) row.append(comparison(copy.post,event.final,'준비본','직접 입력한 게시본'));
    else if (event.final) row.append(postView('직접 입력한 게시본',event.final));
    else if (copy) row.append(postView('준비본과 동일하게 게시',copy.post));
    if (event.replaced) row.append(el('p','이미지 직접 교체 확인'));
    root.append(row);
  }
  const active = !!last && item.status !== 'withdraw';
  const form = el('fieldset','','stack');
  const clear = guard(form);
  const action = el('select');
  action.add(new Option(active ? '수정 확인' : '게시 확인',active ? 'update' : 'publish'));
  if (active) action.add(new Option('내림 확인','withdraw'));
  const edit = el('div','','stack');
  const url = el('input');
  url.value = item.url ?? '';
  url.placeholder = 'https://velog.io/@author/post';
  const copies = el('select');
  for (const copy of [...item.exports].reverse()) copies.add(new Option(date(copy.at) + ' · ' + copy.post.title,copy.id));
  const selected = ()=>item.exports.find(c=>c.id === copies.value)!;
  if (item.draft_id) edit.append(field('사용한 준비본',copies));
  edit.append(field('실제 글 URL',url));
  const change = check(edit,'기존 주소에서 변경했습니다.');
  change.parentElement!.hidden = !item.url;
  const replaced = check(edit,'이미지를 올리고 본문의 삽입 표식을 지웠습니다.');
  const different = check(edit,'제목·태그·본문을 Velog에서 수정했습니다.');
  const values = el('div','','stack');
  const title = el('input'), tags = el('input'), body = el('textarea');
  body.rows = 7;
  if (!item.draft_id && last?.final) {
    replaced.parentElement!.hidden = different.parentElement!.hidden = true;
    different.checked = true;
    title.value = last.final.title;
    body.value = last.final.body;
    tags.value = last.final.tags.join(', ');
  }
  values.append(field('게시한 제목',title),field('게시한 태그 (쉼표 구분)',tags),field('게시한 본문',body));
  const final = ():Post=>({title:title.value,body:body.value,tags:tags.value.split(',').map(t=>t.trim()).filter(Boolean)});
  const compare = el('div');
  edit.append(values,compare);
  form.append(field('기록할 작업',action),edit);
  const verified = check(form,'Velog에서 직접 처리했고 위 내용과 일치합니다.');
  function update() {
    verified.checked = false;
    edit.hidden = action.value === 'withdraw';
    values.hidden = !different.checked;
    if (!selected()) {
      if (last?.final) compare.replaceChildren(comparison(last.final,final(),'이전 게시본','직접 입력한 게시본'));
      return;
    }
    replaced.parentElement!.hidden = !selected()?.images;
    compare.replaceChildren(different.checked ? comparison(selected().post,final(),'준비본','직접 입력한 게시본')
      : postView('준비본과 동일하게 게시',selected().post));
  }
  copies.onchange = ()=>{ replaced.checked = false; update(); };
  form.addEventListener('input',e=>{ if (e.target !== verified) update(); });
  update();
  const message = el('div');
  let previous = '', requestId = '';
  const save = button('결과 기록',async ()=>{
    if (!verified.checked || (!edit.hidden && selected()?.images && !replaced.checked)) {
      message.textContent = '직접 처리한 내용과 이미지 교체 여부를 확인하세요.'; return;
    }
    const fields = edit.hidden ? {} : {url:url.value.trim(),export_id:copies.value || undefined,
      same:!different.checked,final:different.checked ? final() : undefined,
      replaced:!!selected()?.images && replaced.checked,change_url:change.checked};
    const payload = {action:action.value,verified:true,...fields};
    if (JSON.stringify(payload) !== previous) { previous = JSON.stringify(payload); requestId = crypto.randomUUID(); }
    form.disabled = true;
    try {
      await api(path + '/' + id + '/confirm',{method:'POST',headers:match(item.revision),
        body:JSON.stringify({...payload,request_id:requestId})});
      clear();
      location.reload();
    } catch (e) {
      form.disabled = false;
      failure(message,e);
      if (e instanceof RequestError && e.status === 409) {
        const latest = link('새 창에서 최신 이력 확인',historyUrl(id),'btn');
        latest.target = '_blank';
        latest.rel = 'noopener';
        message.append(latest);
      }
    }
  },'primary');
  const controls = el('div','','row');
  controls.append(save,link('취소','/blog/','btn'));
  form.append(controls,message);
  root.append(form);
}

export function showHistory() {
  const id = new URLSearchParams(location.search).get('publication');
  if (id && /^[a-f0-9-]{36}$/.test(id)) {
    const panel = byId('publication');
    panel.hidden = false;
    load(panel,async node=>{ await detail(node,id); node.focus(); node.scrollIntoView(); });
  }
  window.addEventListener('publication-saved',showList);
}

export function showList() {
  load(byId('history'),async node=>{
    const {items} = await api<{items:Summary[]}>(path);
    node.replaceChildren();
    const byDraft = new Map(items.map(row=>[row.draft_id,row]));
    for (const status of document.querySelectorAll<HTMLElement>('[data-draft]')) {
      const item = byDraft.get(status.dataset.draft);
      status.replaceChildren(item ? link('게시 결과 기록 · ' + label(item),historyUrl(item.id),'textlink') : el('small','미게시'));
    }
    if (!items.length) node.append(el('p','원고에서 Velog로 내보내면 여기에 준비본이 남습니다.','muted'));
    for (const row of items) {
      const entry = el('div','','entry');
      entry.append(link((row.pending ? '연결 복구 · ' : '게시 결과 기록 · ') + row.title,historyUrl(row.id),'note-link'),el('small',label(row)));
      if (row.url) entry.append(el('small',row.url));
      node.append(entry);
    }
  });
}
