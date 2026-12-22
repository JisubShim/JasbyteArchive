import { api, byId, button, el } from './api';
import { match, type Asset, type Content } from './blog';
import { insertText } from './formatBar';

export function draftImages(draftId:string, path:string, body:HTMLTextAreaElement, changed:()=>void) {
  const root = byId('draft-images');
  const pending = new Map<string,{blob:Blob;url:string}>();
  let images:Asset[] = [];
  let cover:string | undefined;
  const ref = (id:string) => '../assets/' + draftId + '/' + id + '.png';
  const endpoint = (id:string) => path + '/images/' + id;
  const url = (id:string) => pending.get(id)?.url ?? '/api/v1' + endpoint(id);
  function insert(id:string) {
    body.focus();
    insertText(body,'![이미지](' + ref(id) + ')');
  }
  function draw() {
    root.replaceChildren();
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
      const use = el('label','','row');
      const check = el('input');
      check.type = 'checkbox';
      check.checked = cover === image.id;
      check.onchange = () => {
        cover = check.checked ? image.id : undefined;
        draw();
        changed();
      };
      use.append(check,'대표 이미지');
      row.append(thumbnail,label,use,button('본문에 넣기',()=>insert(image.id)));
      root.append(row);
    }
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
      cover = content.cover;
      draw();
    },
    attach(id:string,blob:Blob) {
      pending.set(id,{blob,url:URL.createObjectURL(blob)});
      images.push({id,hash:'',alt:''});
      insert(id);
      draw();
      changed();
    },
    imageUrl(href:string) {
      const image = images.find(item => ref(item.id) === href);
      return image ? url(image.id) : undefined;
    },
    read: () => ({images, cover}),
    async upload(revision:string) {
      for (const asset of images) {
        const file = pending.get(asset.id);
        if (!file || asset.hash) continue;
        const response = await api<{hash:string}>(endpoint(asset.id),{
          method:'PUT', body:file.blob, headers:{...match(revision),'Content-Type':'image/png'},
        });
        asset.hash = response.hash;
      }
    },
  };
}
