import { byId, el } from './api';
import { insertText } from './formatBar';
import { typeLabels } from './notes';
import { dialog } from './organization';
import { buildSource, buildTemplate, templates, type Addition } from './recordTemplates';

export function bindRecordTools(body:HTMLTextAreaElement, title:HTMLInputElement, type:HTMLSelectElement,
    showSource:()=>void) {
  const tools=byId('record-tools');
  const undo=byId<HTMLButtonElement>('undo-addition');
  const hint=byId('addition-hint');
  const form=body.form!;
  tools.hidden=false;
  let composing=false;
  body.addEventListener('compositionstart',()=>{ composing=true; });
  body.addEventListener('compositionend',()=>{ composing=false; });

  function clearUndo() {
    undo.hidden=true;
    undo.onclick=null;
    hint.textContent='';
  }
  body.addEventListener('input',clearUndo);
  type.addEventListener('input',clearUndo);
  form.addEventListener('submit',clearUndo,true);

  function open(source:boolean) {
    if (composing || body.readOnly || body.matches(':disabled')) return;
    const original=body.value;
    const previous=type.value;
    const initialTitle=title.value;
    const {selectionStart,selectionEnd,selectionDirection,scrollTop}=body;
    function restore() {
      body.setSelectionRange(selectionStart,selectionEnd,selectionDirection);
      body.scrollTop=scrollTop;
    }
    const {box,fields,form:prompt,save,message}=dialog(source ? '출처 메모' : '기록 양식');
    box.classList.add('record-dialog');
    save.textContent='본문 끝에 추가';
    let applied=false;
    box.addEventListener('close',()=>{ if (!applied) restore(); });
    const selection=el('select');
    selection.setAttribute('aria-label','양식 선택');
    selection.add(new Option('양식 선택',''));
    for (const t of templates) selection.add(new Option(t.label,t.type));
    const summary=el('input');
    summary.placeholder='첫 줄에 넣을 한 줄 요약';
    summary.setAttribute('aria-label','한 줄 요약');
    summary.hidden=!!original.trim() || !!initialTitle.trim();
    const description=el('div','','stack');
    const memo=el('textarea');
    if (source) {
      memo.rows=2;
      memo.setAttribute('aria-label','출처 한 줄');
      memo.placeholder='예) 재사용 실험 03 · Unity 6';
      const result=el('p','','memo-preview');
      const update=()=>{ result.textContent='출처 메모 · '+memo.value.trim(); };
      memo.oninput=update;
      update();
      fields.append(el('small','참고한 자료나 실험 이름을 한 줄로 남기세요. 주소는 열지 않습니다.','muted'),
        memo,result,el('small','본문과 함께 개인 사본과 원고에 들어갈 수 있어요. 공개 전에 확인하세요.','muted'));
    } else fields.append(selection,summary,description);
    const chosen=()=>templates.find(t=>t.type===selection.value);
    function preview() {
      const template=chosen();
      message.textContent='';
      description.replaceChildren();
      if (!template) return;
      const list=el('ol');
      for (const heading of template.headings) list.append(el('li',heading));
      description.append(el('strong','유형 · '+typeLabels[previous]+' → '+typeLabels[template.type]),
        list,el('small',template.hint,'muted'));
    }
    selection.onchange=preview;
    function build():Addition {
      if (source) return buildSource(original,initialTitle,memo.value);
      const template=chosen();
      if (!template) throw new Error('추가할 양식을 선택하세요.');
      return buildTemplate(original,initialTitle,summary.value,template);
    }

    prompt.onsubmit=event=>{
      event.preventDefault();
      if (body.readOnly || body.matches(':disabled') || body.value!==original ||
          type.value!==previous || title.value!==initialTitle) {
        message.textContent='편집 상태가 달라졌습니다. 취소하고 다시 열어 주세요.';
        return;
      }
      let addition:Addition;
      try { addition=build(); }
      catch (error) {
        message.textContent=error instanceof Error ? error.message : '입력 내용을 확인하세요.';
        return;
      }
      if (addition.duplicate && !confirm('같은 양식의 소제목이 이미 있습니다. 한 번 더 추가할까요?')) return;
      applied=true;
      box.close();
      showSource();
      body.focus();
      body.setSelectionRange(original.length,original.length);
      insertText(body,addition.text);
      if (addition.type) {
        type.value=addition.type;
        type.dispatchEvent(new Event('input',{bubbles:true}));
      }
      body.setSelectionRange(addition.cursor,addition.cursor);
      undo.hidden=false;
      hint.textContent=source ? '출처 메모를 본문에 추가했습니다.' : '유형 · '+typeLabels[type.value]+' · Ctrl+Z는 본문만 되돌립니다.';
      undo.onclick=()=>{
        clearUndo();
        showSource();
        type.value=previous;
        body.value=original;
        body.dispatchEvent(new Event('input',{bubbles:true}));
        body.focus();
        restore();
      };
    };
    box.showModal();
    (source ? memo : selection).focus();
  }
  byId('add-template').onclick=()=>open(false);
  byId('add-source').onclick=()=>open(true);
}
