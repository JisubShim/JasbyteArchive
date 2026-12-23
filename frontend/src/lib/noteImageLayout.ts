export interface Layout { center:boolean; width:string }
export interface HtmlPicture extends Layout { src:string; alt:string }

export function widthOf(value:string) {
  const m=/^([1-9]\d{0,3})(px|%)?$/i.exec(value);
  if (!m || Number(m[1])>(m[2]==='%'?100:8192)) return;
  return m[1]+(m[2]==='%'?'%':'px');
}

export function savedLayout(title?:string|null):Layout|undefined {
  const m=/^jasbyte-image-v1 (center|default) (auto|[1-9]\d{0,3}(?:px|%))$/.exec(title??'');
  if (m && (m[2]==='auto'||widthOf(m[2]))) return {center:m[1]==='center',width:m[2]};
}

// Read values only. Never create a parser DOM or let pasted attributes reach an element.
export function htmlPicture(raw:string):HtmlPicture|undefined {
  const block=raw.trim();
  const wrapper=/^<p(?:\s+align\s*=\s*(['"])center\1)?\s*>\s*(<img\b[^<>]*>)\s*<\/p\s*>$/i.exec(block);
  const image=/^<img(\s[^<>]*?)\s*\/?>$/i.exec(wrapper?.[2]??block);
  if (!image) return;
  const fields = new Map<string,string>();
  const attr=/\s+(src|alt|width)\s*=\s*(?:"([^"]*)"|'([^']*)')/iy;
  let cursor=0;
  while(cursor<image[1].length) {
    attr.lastIndex=cursor;
    const part=attr.exec(image[1]);
    if(!part || fields.has(part[1].toLowerCase())) return;
    fields.set(part[1].toLowerCase(),part[2]??part[3]);
    cursor=attr.lastIndex;
  }
  const src=fields.get('src');
  const width=fields.has('width')?widthOf(fields.get('width')!):'auto';
  const alt=fields.get('alt')??'';
  if(!src || !/^https?:\/\/[^\s<>]+$/i.test(src) || !width || /[\r\n]/.test(alt)) return;
  return {src,width,alt,center:!!wrapper?.[1]};
}

export function htmlPictures(source:string) {
  const block=source.trim();
  const item=/(?:<p\b[^<>]*>\s*<img\b[^<>]*>\s*<\/p\s*>|<img\b[^<>]*>)(?:\s+|$)/iy;
  const result:HtmlPicture[]=[];
  while(item.lastIndex<block.length) {
    const next=item.exec(block);
    const picture=next && htmlPicture(next[0]);
    if(!picture) return;
    result.push(picture);
  }
  return result;
}

export function layoutImage(node:HTMLElement,layout?:Layout) {
  if (!layout) return;
  if(layout.center) node.classList.add('note-centered');
  if(layout.width!=='auto') node.style.width=layout.width;
}

export function remoteSlot(alt:string,layout?:Layout) {
  const slot=document.createElement('span');
  slot.className='remote-slot';
  layoutImage(slot,layout);
  slot.textContent=['외부 이미지',alt||'이미지',layout?.width==='auto'?'':layout?.width].filter(Boolean).join(' · ');
  return slot;
}
