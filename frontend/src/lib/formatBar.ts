import { format, type Format } from './format';

export function insertText(body: HTMLTextAreaElement, text: string) {
  // Native text insertion preserves Ctrl+Z history in Chromium.
  if (!document.execCommand?.('insertText', false, text)) {
    body.setRangeText(text, body.selectionStart, body.selectionEnd, 'end');
    body.dispatchEvent(new Event('input', {bubbles:true}));
  }
}

export function bindFormatting(form: HTMLFormElement, body: HTMLTextAreaElement, signal?:AbortSignal) {
  const bar = form.querySelector<HTMLElement>('#formats')!;
  function apply(kind: Format) {
    if (body.readOnly || body.matches(':disabled')) return;
    const change = format(body.value, body.selectionStart, body.selectionEnd, kind);
    body.focus({preventScroll:true});
    body.setSelectionRange(change.from, change.to);
    insertText(body, change.text);
    body.setSelectionRange(change.start, change.end);
  }

  for (const control of bar.querySelectorAll<HTMLButtonElement>('button[data-format]')) {
    control.onmousedown = event => event.preventDefault();
    control.onclick = () => apply(control.dataset.format as Format);
  }

  const keys: Record<string, Format> = { KeyB:'bold', KeyI:'italic', KeyK:'link', 'Shift+KeyX':'strike' };
  // Disabling a focused submit button moves focus outside the form while saving.
  document.addEventListener('keydown', event => {
    if (event.isComposing || event.key === 'Process' || event.altKey || !(event.ctrlKey || event.metaKey)) return;
    if (form.hasAttribute('data-home') && event.target instanceof Node && !form.contains(event.target)) return;
    if (!event.shiftKey && event.code === 'KeyS') {
      if (event.target !== document.body && event.target instanceof Node && !form.contains(event.target)) return;
      event.preventDefault();
      if (!event.repeat && !body.matches(':disabled')) form.requestSubmit();
      return;
    }
    if (event.target !== body) return;
    if (form.hasAttribute('data-compact')) return;
    const command = keys[(event.shiftKey ? 'Shift+' : '') + event.code];
    if (command) {
      event.preventDefault();
      if (!event.repeat) apply(command);
    }
  },{signal});
}
