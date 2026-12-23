import type { Output } from './draftReview';
import { widthOf, type Layout } from './noteImageLayout';

export interface Placement extends Layout { number:number; start:number; end:number }

const prefix = 'https://velog.velcdn.com/images/';
const limit = 256 * 1024;

function imageKey(url:string) {
  if (!url.startsWith(prefix) || url.length > 2048) return;
  const parts = url.slice(prefix.length).split('/');
  for (const part of parts) {
    if (!/^(?:[a-zA-Z0-9._~@-]|%[a-fA-F0-9]{2})+$/.test(part) ||
        part === '.' || part === '..' || /%2e/i.test(part)) return;
    try {
      if (!/^[\p{L}\p{Nd}._~@ -]+$/u.test(decodeURIComponent(part))) return;
    } catch { return; }
  }
  return decodeURIComponent(url);
}

function checkAddresses(urls:string[], count:number) {
  const seen = new Set<string>();
  for (const [i,url] of urls.entries()) {
    const key = imageKey(url);
    if (!key) throw new Error((i+1)+'번째 주소를 확인하세요. '+prefix+' 아래의 이미지 주소만 사용할 수 있습니다.');
    if (seen.has(key)) throw new Error((i+1)+'번째 주소가 중복됩니다. 같은 이미지는 한 번만 넣으세요.');
    seen.add(key);
  }
  if (urls.length !== count) throw new Error('이미지 '+count+'장에 주소 '+urls.length+'개를 입력했습니다. 번호마다 하나씩 넣으세요.');
}

export function readUploads(text:string, count:number) {
  if (text.length > limit) throw new Error('이미지 주소 목록이 너무 깁니다.');
  const source = text.trim();
  const item = /(?:!\[(?:\\.|[^\]\\\r\n])*\]\(([^()\s]+)\)|(https:\/\/[^\s]+))\s*/y;
  const urls:string[] = [];
  while (item.lastIndex < source.length) {
    const next = item.exec(source);
    if (!next) throw new Error('Velog 이미지 Markdown 또는 주소만 넣으세요. 본문과 HTML은 제외하세요.');
    urls.push(next[1] ?? next[2]);
  }
  checkAddresses(urls,count);
  return urls;
}

function picture(alt:string,url:string,layout:Layout) {
  const width = layout.width === 'auto' ? '' : widthOf(layout.width);
  if (width === undefined) throw new Error('너비는 1~8192px 또는 1~100%로 지정하거나 비워 두세요.');
  const escaped = alt.replaceAll('&','&amp;').replaceAll('"','&quot;').replaceAll('<','&lt;').replaceAll('>','&gt;');
  if (!layout.center && !width) return '!['+escaped+']('+url+')';
  const size = width ? ' width="'+width.replace(/px$/,'')+'"' : '';
  const img = '<img src="'+url+'"'+size+' alt="'+escaped+'">';
  return layout.center ? '<p align="center">'+img+'</p>' : img;
}

export function mappedBody(post:Output, urls:string[], layouts:Layout[]) {
  checkAddresses(urls,post.images.length);
  const {body,placements} = post;
  if (placements.length !== layouts.length || !placements.length) throw new Error('이미지 위치를 다시 검토하세요.');
  let cursor = 0;
  let result = '';
  for (const [i,{number,start,end}] of placements.entries()) {
    const image = post.images[number-1];
    if (image?.number !== number || start < cursor || end <= start || end > body.length ||
        !body.startsWith('[이미지 '+String(number).padStart(2,'0')+' 삽입',start))
      throw new Error('이미지 위치가 달라졌습니다. 다시 내보내세요.');
    result += body.slice(cursor,start);
    const markup = picture(image.alt,urls[number-1],layouts[i]);
    // Isolate centered blocks so the following Markdown stays outside the HTML paragraph.
    if (layouts[i].center && result && !result.endsWith('\n\n')) result += result.endsWith('\n') ? '\n' : '\n\n';
    result += markup;
    const block = layouts[i].center || (markup.startsWith('<') && (start === 0 || body[start-1] === '\n') && body[end] === '\n');
    if (block && end < body.length && !body.startsWith('\n\n',end))
      result += body[end] === '\n' ? '\n' : '\n\n';
    cursor = end;
    if (result.length > limit) break;
  }
  result += body.slice(cursor);
  if (new TextEncoder().encode(result).length > limit) throw new Error('완성한 본문이 256KiB를 넘습니다. 원고를 나누세요.');
  return result;
}
