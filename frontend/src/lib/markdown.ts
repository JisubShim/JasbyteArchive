import '../styles/markdown.css';
import { marked, type Token } from 'marked';
import { el, link } from './api';
import { htmlPictures, layoutImage, remoteSlot, savedLayout } from './noteImageLayout';

function destination(href: string) {
  if (/^#section-\d+$/.test(href)) return href;
  if (!/^https?:\/\//i.test(href) || /[\s\\]/.test(href)) return;
  try {
    const url = new URL(href);
    if (!url.username && !url.password) return url.href;
  } catch { return; }
}

const localImage = /^\.\.\/jasbyte-images\/([a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12})\.png$/;

export interface MarkdownOptions {
  imageUrl?: (href:string) => string | undefined;
  inertLinks?: boolean;
  noteReference?: (href:string, raw:string) => HTMLElement | undefined;
  pendingImage?: (id: string) => string | undefined;
  codeBlock?: (pre: HTMLPreElement, source: string, language?: string) => HTMLElement;
}

export function markdown(root: HTMLElement, source: string, { pendingImage, codeBlock, imageUrl, inertLinks, noteReference }: MarkdownOptions = {}) {
  // Reuse the same image during typing so each keystroke doesn't fetch it again.
  const existing = Array.from(root.querySelectorAll('img'));
  let headings = 0;
  function append(parent: HTMLElement, tokens: Token[] = []) {
    for (const token of tokens) {
      switch (token.type) {
        case 'space': break;
        case 'br': case 'hr': parent.append(el(token.type)); break;
        case 'escape': parent.append(token.text); break;
        case 'codespan': parent.append(el('code', token.text)); break;
        case 'code': {
          const pre = el('pre');
          pre.append(el('code', token.text));
          parent.append(codeBlock?.(pre, token.text, token.lang) ?? pre);
          break;
        }
        case 'heading': {
          const heading = el(('h' + token.depth) as 'h2');
          heading.id = 'section-' + ++headings;
          append(heading, token.tokens);
          parent.append(heading);
          break;
        }
        case 'paragraph': case 'strong': case 'em': case 'del': case 'blockquote': {
          const node = el(token.type === 'paragraph' ? 'p' : token.type);
          append(node, token.tokens);
          parent.append(node);
          break;
        }
        case 'list': {
          const list = el(token.ordered ? 'ol' : 'ul');
          for (const item of token.items) {
            const li = el('li');
            if (item.task) li.append(item.checked ? '☑ ' : '☐ ');
            append(li, item.tokens);
            list.append(li);
          }
          parent.append(list);
          break;
        }
        case 'table': {
          const box = el('div', '', 'scroll');
          const table = el('table');
          for (const row of [token.header, ...token.rows]) {
            const tr = el('tr');
            for (const cell of row) {
              const c = el(cell.header ? 'th' : 'td');
              append(c, cell.tokens);
              tr.append(c);
            }
            table.append(tr);
          }
          box.append(table);
          parent.append(box);
          break;
        }
        case 'html': {
          const pictures = !imageUrl && token.block && htmlPictures(token.raw);
          if (pictures) {
            for (const picture of pictures) parent.append(remoteSlot(picture.alt,picture));
          } else parent.append(token.raw);
          break;
        }
        case 'image': {
          const id = localImage.exec(token.href)?.[1];
          const alt = token.text || '[이미지]';
          const src = imageUrl ? imageUrl(token.href) : id ? pendingImage?.(id) ?? '/api/v1/images/' + id : undefined;
          if (!src) {
            parent.append(!imageUrl && /^https?:\/\//i.test(token.href)?remoteSlot(alt):alt);
            break;
          }
          const index = existing.findIndex(node => node.getAttribute('src') === src);
          const image = index < 0 ? el('img') : existing.splice(index, 1)[0];
          image.alt = alt;
          if(!imageUrl) {
            image.classList.remove('note-centered');
            image.style.removeProperty('width');
            layoutImage(image,savedLayout(token.title));
          }
          image.onerror = () => image.replaceWith(el('span', alt + ' (이미지를 열 수 없습니다)', 'muted'));
          if (index < 0) {
            image.loading = 'lazy';
            image.src = src;
          }
          parent.append(image);
          break;
        }
        case 'link': {
          const local = noteReference?.(token.href,token.raw);
          if (local) { parent.append(local); break; }
          const href = destination(token.href);
          if (!href || inertLinks) { append(parent, token.tokens); break; }
          const a = link('', href);
          if (!href.startsWith('#')) {
            a.target = '_blank';
            a.rel = 'noopener noreferrer';
            a.title = href;
            a.onclick = () => confirm('외부 사이트를 열까요?\n' + href);
          }
          append(a, token.tokens);
          parent.append(a);
          break;
        }
        case 'text':
          if (token.tokens) append(parent, token.tokens);
          else parent.append(token.text);
          break;
        default: parent.append(token.raw);
      }
    }
  }
  root.replaceChildren();
  try { append(root, marked.lexer(source)); }
  catch {
    if (noteReference) root.replaceChildren(el('p','본문을 표시할 수 없습니다. 편집에서 원문을 확인하세요.','error'));
    else root.replaceChildren(el('p', '미리보기를 만들 수 없어 원문을 표시합니다.', 'error'), el('pre', source));
  }
}
