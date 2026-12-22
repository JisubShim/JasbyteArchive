import { byId, request, RequestError } from './api';
import { insertText } from './formatBar';

const maxBytes = 8 * 1024 * 1024;
const sizeError = '이미지 한 장은 PNG 변환 전후 각각 8 MiB까지 가능합니다.';

export async function toPng(file: Blob) {
  if (file.size>maxBytes) throw new RangeError(sizeError);
  const bitmap = await createImageBitmap(file);
  try {
    const { width, height } = bitmap;
    if (width > 8192 || height > 8192 || width * height > 16777216) {
      throw new RangeError('이미지 한 변은 8192px, 전체는 16,777,216픽셀까지 가능합니다.');
    }
    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    canvas.getContext('2d')!.drawImage(bitmap, 0, 0);
    const png = await new Promise<Blob | null>(resolve => canvas.toBlob(resolve, 'image/png'));
    if (!png) throw new Error();
    if (png.size > maxBytes) throw new RangeError(sizeError);
    return png;
  } finally {
    bitmap.close();
  }
}

export function bindClipboardImages(body: HTMLTextAreaElement, onPreparing: (active:boolean) => void,
  attach?: (id:string, png:Blob) => void, signal?:AbortSignal) {
  const status = byId('image-status');
  let saveRequested = false;
  // Keep removed images available for undo until this editor is closed.
  const pending = new Map<string, {png: Blob; url: string}>();

  function report(message: string, error = true) {
    status.classList.toggle('error', error);
    status.textContent = message;
  }

  body.addEventListener('paste', async event => {
    if (!event.clipboardData || body.matches(':disabled')) return;
    const item = Array.from(event.clipboardData.items).find(
      item => item.kind === 'file' && item.type.startsWith('image/'));
    if (!item) return;
    event.preventDefault();
    if (body.readOnly) return;
    const file = item.getAsFile();
    if (!file || !['image/png', 'image/jpeg', 'image/webp'].includes(file.type)) {
      report('PNG, JPEG, WebP 이미지를 복사해 붙여 넣으세요.');
      return;
    }
    if (file.size > maxBytes) { report(sizeError); return; }

    const { selectionStart, selectionEnd } = body;
    body.readOnly = true;
    onPreparing(true);
    report('이미지 준비 중…', false);
    try {
      const png = await toPng(file);
      const id = crypto.randomUUID();
      if (!attach) pending.set(id, {png, url:URL.createObjectURL(png)});
      body.readOnly = false;
      body.focus({preventScroll:true});
      body.setSelectionRange(selectionStart, selectionEnd);
      if (attach) attach(id, png);
      else insertText(body, `![이미지](../jasbyte-images/${id}.png)`);
      report('', false);
    } catch (error) {
      report(error instanceof RangeError ? error.message : '이미지를 읽지 못했습니다. 다시 복사해 주세요.');
      saveRequested = false;
    } finally {
      body.readOnly = false;
      onPreparing(false);
    }
    if (saveRequested) {
      saveRequested = false;
      body.form?.requestSubmit();
    }
  });

  function release() {
    for (const image of pending.values()) URL.revokeObjectURL(image.url);
    pending.clear();
  }
  signal?.addEventListener('abort',release);
  window.addEventListener('pagehide', event => {
    if (!event.persisted) release();
  },{signal});

  return {
    deferSave() {
      if (!body.readOnly) return false;
      saveRequested = true;
      report('이미지 준비가 끝나면 저장합니다…', false);
      return true;
    },
    preview: (id: string) => pending.get(id)?.url,
    pendingBytes: () => Array.from(pending.values()).reduce((sum,item)=>sum+item.png.size,0),
    add(id:string,png:Blob) {
      if(!pending.has(id)) pending.set(id,{png,url:URL.createObjectURL(png)});
    },
    async save(source: string) {
      for (const [id, image] of pending) {
        if (!source.includes(`../jasbyte-images/${id}.png`)) continue;
        try {
          await request('/images/' + id, {
            method:'PUT', headers:{'Content-Type':'image/png'}, body:image.png,
          });
        } catch (error) {
          if (error instanceof RequestError && error.status === 403) throw error;
          const reason = error instanceof RequestError && error.status !== 404
            ? error.message : '최신 실행기가 켜져 있는지 확인한 뒤 다시 저장하세요.';
          throw new RequestError(503, 'IMAGE_SAVE_FAILED', '이미지를 저장하지 못했습니다. ' + reason);
        }
      }
    },
  };
}
