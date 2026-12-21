import '../styles/markdown.css';
import { marked, type Token } from 'marked';
import { el, link } from './api';

function destination(href: string) {
  if (/^#section-\d+$/.test(href)) return href;
  if (!/^https?:\/\//i.test(href) || /[\s\\]/.test(href)) return;
  try {
    const url = new URL(href);
    if (!url.username && !url.password) return url.href;
  } catch { return; }
}

export function markdown(root: HTMLElement, source: string, outline?: HTMLElement) {
  let headings = 0;
  outline?.replaceChildren();
  function append(parent: HTMLElement, tokens: Token[] = []) {
    for (const token of tokens) {
      switch (token.type) {
        case 'space': break;
        case 'br': case 'hr': parent.append(el(token.type)); break;
        case 'codespan': parent.append(el('code', token.text)); break;
        case 'code': {
          const pre = el('pre');
          pre.append(el('code', token.text));
          parent.append(pre);
          break;
        }
        case 'heading': {
          const heading = el(('h' + token.depth) as 'h2');
          heading.id = 'section-' + ++headings;
          append(heading, token.tokens);
          parent.append(heading);
          outline?.append(link(heading.textContent || '제목', '#' + heading.id));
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
        case 'image': parent.append(token.text || '[이미지]'); break;
        case 'link': {
          const href = destination(token.href);
          if (!href) { append(parent, token.tokens); break; }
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
    outline?.replaceChildren();
    root.replaceChildren(el('p', '미리보기를 만들 수 없어 원문을 표시합니다.', 'error'), el('pre', source));
  }
  if (outline) outline.hidden = !outline.childElementCount;
}
