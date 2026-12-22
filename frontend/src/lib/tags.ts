import { button, byId } from './api';

export function bindTags(initial: string[], reveal: () => void) {
  const input = byId<HTMLTextAreaElement>('tags');
  const list = byId('tag-list');
  const error = byId('tag-error');
  let values = [...initial];
  let composing = false;

  function report(reason = '') {
    error.textContent = reason;
    input.setAttribute('aria-invalid', String(!!reason));
    if (reason) {
      reveal();
      input.focus();
      input.scrollIntoView({block:'center'});
    }
  }

  function draw() {
    list.replaceChildren();
    for (const tag of values) {
      const remove = button(tag + ' ×', () => {
        values.splice(values.indexOf(tag), 1);
        draw();
        report();
        input.focus();
        input.dispatchEvent(new Event('input', {bubbles:true}));
      });
      remove.setAttribute('aria-label', tag + ' 태그 삭제');
      list.append(remove);
    }
  }

  function commit() {
    if (composing) return false;
    // Existing tags can contain newlines. Only split the text typed in this field.
    const additions = input.value.split('\n').map(value => value.trim()).filter(Boolean);
    const next = [...new Set([...values, ...additions])];
    if (next.some(tag => [...tag].length > 40)) {
      report('태그 하나는 40자까지 입력할 수 있습니다.');
      return false;
    }
    if (next.length > 20) {
      report('태그는 20개까지 추가할 수 있습니다.');
      return false;
    }
    if (input.value) {
      values = next;
      input.value = '';
      draw();
      input.dispatchEvent(new Event('input', {bubbles:true}));
    }
    return true;
  }

  input.addEventListener('compositionstart', () => { composing = true; });
  input.addEventListener('compositionend', () => { composing = false; });
  input.onkeydown = event => {
    if (event.key !== 'Enter' || composing || event.isComposing) return;
    event.preventDefault();
    commit();
  };
  input.oninput = event => {
    report();
    if (event instanceof InputEvent && event.inputType === 'insertFromPaste' && input.value.includes('\n')) commit();
  };
  byId('add-tag').onclick = () => { if (commit()) input.focus(); };
  draw();
  return { get values() { return values; }, commit, hasInput: () => !!input.value.trim() };
}
