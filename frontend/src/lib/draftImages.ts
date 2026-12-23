import { api, byId, button, el } from './api';
import { match, type Asset, type Content } from './blog';
import { insertText } from './formatBar';
import type { Layout } from './noteImageLayout';

export function draftImages(draftId:string, path:string, body:HTMLTextAreaElement, changed:()=>void) {
  const root = byId('draft-images');
  const pending = new Map<string,{blob:Blob;url:string;started:boolean}>();
  let images:Asset[] = [];
  const ref = (id:string) => '../assets/' + draftId + '/' + id + '.png';
  const endpoint = (id:string) => path + '/images/' + id;
  const url = (id:string) => pending.get(id)?.url ?? '/api/v1' + endpoint(id);
  const sourceCopies = new Map<string,string>();
  function insert(id:string,layout?:Layout) {
    body.focus();
    const title = layout ? ' "jasbyte-image-v1 ' + (layout.center?'center':'default') + ' ' + layout.width + '"' : '';
    insertText(body,'![이미지](' + ref(id) + title + ')');
  }
  const indicators: Array<() => void> = [];
  function refresh() { for (const update of indicators) update(); }
  body.addEventListener('input',refresh);
  function draw() {
    indicators.length = 0;
    root.replaceChildren();
    if (images.length) root.append(el('small','본문에서 뺀 이미지도 원고와 백업에 보관됩니다. 공개할 이미지는 Velog 검토에서 확인하세요.'));
    for (const image of images) {
      const row = el('div','','asset-row');
      const thumbnail = el('img');
      thumbnail.src = url(image.id);
      thumbnail.alt = image.alt || '원고 이미지';
      const label = el('label','대체 텍스트');
      const alt = el('input');
      alt.value = image.alt;
      alt.placeholder = '이미지 내용을 설명하세요';
      alt.oninput = () => { image.alt = alt.value; };
      label.append(alt);
      const status = el('small');
      const file = pending.get(image.id);
      const used = () => body.value.includes(ref(image.id));
      const exclude = button('저장에서 제외',()=>{
        if (!file || file.started || used()) return;
        pending.delete(image.id);
        URL.revokeObjectURL(file.url);
        images = images.filter(item=>item !== image);
        draw();
        changed();
      });
      indicators.push(()=>{
        const storage = !file ? '보관됨' : image.hash ? '전송됨' : file.started ? '전송 확인 필요' : '저장 예정';
        status.textContent = (used() ? '본문에 경로 있음' : '본문 미사용') + ' · ' + storage;
        exclude.hidden = !file || file.started || used();
      });
      row.append(thumbnail,label,button('본문에 넣기',()=>insert(image.id)),status,exclude);
      root.append(row);
    }
    refresh();
  }
  function clear() {
    for (const image of pending.values()) URL.revokeObjectURL(image.url);
    pending.clear();
  }
  window.addEventListener('pagehide', event => { if (!event.persisted) clear(); });
  return {
    reset(content:Content) {
      clear();
      images = content.images.map(image => ({...image}));
      draw();
    },
    fromSource(sourceId:string,blob:Blob,layout?:Layout) {
      const existing = sourceCopies.get(sourceId);
      if (existing && images.some(asset=>asset.id===existing)) return insert(existing,layout);
      const id = crypto.randomUUID();
      sourceCopies.set(sourceId,id);
      this.attach(id,blob,layout);
    },
    attach(id:string,blob:Blob,layout?:Layout) {
      pending.set(id,{blob,url:URL.createObjectURL(blob),started:false});
      images.push({id,hash:'',alt:''});
      insert(id,layout);
      draw();
      changed();
    },
    imageUrl(href:string) {
      const image = images.find(item => ref(item.id) === href);
      return image ? url(image.id) : undefined;
    },
    read: () => ({images}),
    async upload(revision:string) {
      for (const asset of images) {
        const file = pending.get(asset.id);
        if (!file || asset.hash) continue;
        file.started = true;
        refresh();
        const response = await api<{hash:string}>(endpoint(asset.id),{
          method:'PUT', body:file.blob, headers:{...match(revision),'Content-Type':'image/png'},
        });
        asset.hash = response.hash;
        refresh();
      }
    },
  };
}
