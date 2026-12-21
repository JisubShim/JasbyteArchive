import { api, byId, el, failure } from './api';
import { noteLink, type Note } from './notes';

export function editor() {
  const form = byId<HTMLFormElement>('editor');
  const fields = byId<HTMLFieldSetElement>('fields');
  const title = byId<HTMLInputElement>('title');
  const body = byId<HTMLTextAreaElement>('body');
  const message = byId('message');

  form.oninput = () => { form.dataset.dirty = 'true'; };
  window.addEventListener('beforeunload', event => {
    if (form.dataset.dirty) { event.preventDefault(); event.returnValue = true; }
  });
  body.focus();
  form.onsubmit = async event => {
    event.preventDefault();
    if (fields.disabled) return;
    if (!body.value.trim()) {
      message.replaceChildren(el('p','본문을 입력하세요.', 'error'));
      body.focus();
      return;
    }
    const input = { body: body.value, title: title.value.trim() || undefined };
    fields.disabled = true;
    message.textContent = '저장 중…';
    try {
      const result = await api<Note>('/documents', {
        method: 'POST', body: JSON.stringify(input),
      });
      delete form.dataset.dirty;
      if (result.index_state === 'dirty') {
        message.replaceChildren(el('p','저장되었습니다. 검색하려면 재색인이 필요합니다.'),
          noteLink(result.id, '저장한 문서 열기'));
      } else location.replace('/notes/view/?id=' + result.id);
    } catch (error) {
      fields.disabled = false;
      failure(message, error);
    }
  };
}
