import { marked } from 'marked';
import { button, el, failure } from './api';
import { insertText } from './formatBar';
import { findTitles } from './related';
import { folderPath, getTree } from './organization';
import type { Summary } from './notes';
import '../styles/wikiPicker.css';

// Probe the parser only at the start of a suggestion, without sending the editor text.
function inProse(value:string, start:number) {
  const marker = 'probe'+crypto.randomUUID();
  const before = value.slice(0,start);
  if (/!$/.test(before) || (before.match(/\\+$/)?.[0].length ?? 0)%2) return false;
  const line = before.slice(before.lastIndexOf('\n')+1);
  if (/\[[^\]]*$|\]\([^)]*$/.test(line)) return false;
  try {
    const tokens = marked.lexer(before+marker+value.slice(start+2));
    let allowed = false;
    let blocked = false;
    marked.walkTokens(tokens, token=>{
      if (!token.raw.includes(marker)) return;
      if (token.type==='text') allowed = true;
      if (['link','image','code','codespan','html','escape'].includes(token.type)) blocked = true;
    });
    return allowed && !blocked;
  } catch { return false; }
}

function label(title:string) {
  return title.replace(/[\r\n]+/g,' ').replace(/[\\[\]*_`~<>&|!]/g,'\\$&');
}

function position(body:HTMLTextAreaElement, box:HTMLElement) {
  const rect = body.getBoundingClientRect();
  const style = getComputedStyle(body);
  const mirror = el('div');
  Object.assign(mirror.style,{position:'fixed',visibility:'hidden',pointerEvents:'none',
    left:'0',top:'0',width:body.clientWidth+'px',boxSizing:'border-box',padding:style.padding,
    font:style.font,lineHeight:style.lineHeight,whiteSpace:'pre-wrap',overflowWrap:'break-word'});
  const caret = el('span','\u200b');
  mirror.append(body.value.slice(0,body.selectionEnd),caret);
  document.body.append(mirror);
  const y = rect.top + caret.offsetTop - body.scrollTop;
  const x = rect.left + caret.offsetLeft;
  mirror.remove();
  const viewport = window.visualViewport;
  const top = (viewport?.offsetTop ?? 0)+8;
  const bottom = top+(viewport?.height ?? innerHeight)-16;
  const below = y + parseFloat(style.lineHeight) + 4;
  const flip = bottom-below < 210 && y-top > bottom-below;
  const height = Math.min(340,Math.max(86,flip ? y-top-6 : bottom-below));
  box.style.maxHeight = height+'px';
  box.style.left = Math.max(8,Math.min(x,innerWidth-box.offsetWidth-8))+'px';
  box.style.top = Math.max(top,Math.min(bottom-box.offsetHeight,flip ? y-box.offsetHeight-6 : below))+'px';
}

export function bindWikiPicker(body:HTMLTextAreaElement, current:string|null, signal?:AbortSignal) {
  const box = el('div','','wiki-picker');
  const message = el('div','','wiki-hint');
  message.setAttribute('role','status');
  const list = el('div');
  list.id = 'wiki-options';
  list.setAttribute('role','listbox');
  list.setAttribute('aria-label','연결할 문서');
  const pages = el('div','','row');
  box.append(message,list,pages);
  box.hidden = true;
  document.body.append(box);
  body.setAttribute('aria-controls',list.id);
  body.setAttribute('aria-autocomplete','list');

  let start = -1;
  let composing = false;
  let timer = 0;
  let active = -1;
  let currentPage = 1;
  let more = false;
  let options:HTMLButtonElement[] = [];
  let request:AbortController|undefined;

  function clear() {
    clearTimeout(timer);
    request?.abort();
    options = [];
    more = false;
    active = -1;
    body.removeAttribute('aria-activedescendant');
    list.replaceChildren();
    pages.replaceChildren();
  }
  function close() {
    start = -1;
    clear();
    box.hidden = true;
  }
  function valid() {
    return start>=0 && body.selectionStart===body.selectionEnd && body.selectionStart>=start+2 &&
      body.value.slice(start,start+2)==='[[' && !body.readOnly && !body.matches(':disabled');
  }
  function select(index:number) {
    if (index<0 || !options.length) return;
    active = index;
    options.forEach((row,i)=>row.setAttribute('aria-selected',String(i===index)));
    body.setAttribute('aria-activedescendant',options[index].id);
    options[index].scrollIntoView({block:'nearest'});
  }
  function show(text:string) {
    message.textContent = text;
    box.hidden = false;
    position(body,box);
  }
  function update(page=1) {
    clear();
    if (!valid()) return close();
    const end = body.selectionEnd;
    const value = body.value;
    const text = value.slice(start+2,end);
    if (/[\r\n[\]]/.test(text)) return close();
    const q = text.trim();
    if (!q) return show('문서 연결 · 제목을 입력하세요');
    if ([...q].length>200) return show('제목은 200자까지 검색할 수 있어요.');
    show('문서 찾는 중…');
    const controller = request = new AbortController();
    const pending = () => !controller.signal.aborted && valid() && body.selectionEnd===end && body.value===value;

    function choose(item:Summary) {
      if (!pending() || composing) return;
      const from = start;
      const scroll = body.scrollTop;
      close();
      body.focus({preventScroll:true});
      body.setSelectionRange(from,end);
      insertText(body,'['+label(item.title)+'](#jasbyte-note-'+item.id+')');
      body.scrollTop = scroll;
    }

    timer = window.setTimeout(async()=>{
      try {
        const data = await findTitles(q,page,AbortSignal.any([controller.signal,AbortSignal.timeout(10000)]));
        if (!pending()) return;
        const tree = await getTree().catch(()=>undefined);
        if (!pending()) return;
        for (const item of data.items) {
          const row = button('',()=>choose(item),'wiki-choice');
          row.disabled = item.id===current;
          row.id = 'wiki-'+item.id;
          row.setAttribute('role','option');
          row.tabIndex = -1;
          const path = tree && tree.revision===item.organization?.revision
            ? folderPath(tree,item.organization.folder_id) : '위치 확인 불가';
          row.append(el('strong',item.title+(row.disabled?' · 현재 문서':'')),
            el('small',path+' · '+item.category),el('span',item.excerpt ?? ''));
          list.append(row);
          if (!row.disabled) options.push(row);
        }
        currentPage = page;
        more = page*data.limit<data.total;
        if (page>1) pages.append(button('이전',()=>update(page-1)));
        if (more) pages.append(button('다음',()=>update(page+1)));
        show(data.total ? '문서 '+data.total+'개 · ↑ ↓ 선택 · Enter 연결 · Esc 닫기' : '일치하는 제목이 없습니다.');
        select(0);
      } catch (error) {
        if (!pending()) return;
        failure(message,error,()=>update(page));
        position(body,box);
      }
    },200);
  }

  body.addEventListener('compositionstart',()=>{ composing = true; clear(); box.hidden = true; });
  body.addEventListener('compositionend',()=>{ composing = false; if (start>=0) update(); });
  body.addEventListener('input',event=>{
    if (body.form?.hasAttribute('data-compact') || composing || !(event instanceof InputEvent) || event.isComposing) return;
    if (!['insertText','insertCompositionText','deleteContentBackward','deleteContentForward'].includes(event.inputType))
      return close();
    const offset = body.selectionStart-2;
    if (event.inputType==='insertText' && event.data?.endsWith('[') && offset>=0 &&
        body.value.slice(offset,offset+2)==='[[' && inProse(body.value,offset)) start = offset;
    if (start>=0) update();
  });
  body.addEventListener('keydown',event=>{
    if (start<0 || composing || event.isComposing || event.key==='Process') return;
    if (event.key==='Escape') { event.preventDefault(); event.stopPropagation(); close(); }
    else if (event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return;
    else if (event.key==='PageDown' && more) { event.preventDefault(); update(currentPage+1); }
    else if (event.key==='PageUp' && currentPage>1) { event.preventDefault(); update(currentPage-1); }
    else if (event.key==='Enter' && active>=0) { event.preventDefault(); options[active].click(); }
    else if (options.length && ['ArrowUp','ArrowDown'].includes(event.key)) {
      event.preventDefault();
      select((active+(event.key==='ArrowUp'?-1:1)+options.length)%options.length);
    } else if (['Enter','Tab','Home','End','ArrowLeft','ArrowRight','ArrowUp','ArrowDown'].includes(event.key)) close();
  });
  box.addEventListener('mousedown',event=>event.preventDefault());
  body.addEventListener('pointerdown',close);
  body.addEventListener('paste',close);
  body.addEventListener('blur',close);
  body.addEventListener('selectionchange',()=>{ if (start>=0 && !composing && !valid()) close(); });
  function realign() { if (!box.hidden) position(body,box); }
  body.addEventListener('scroll',realign);
  window.addEventListener('scroll',realign,{signal});
  window.visualViewport?.addEventListener('resize',realign,{signal});
  signal?.addEventListener('abort',()=>{ close(); box.remove(); });
  return close;
}
