import { el } from './api';

export function excerptText(title: string, excerpt: string) {
  const [first, ...lines] = excerpt.trim().split(/\r?\n/);
  const heading = first.replace(/^#{1,6}\s+/, '').trim();
  const rest = lines.join(' ').trim();
  if (heading === title.trim() && rest) return rest;
  return [heading, rest].filter(Boolean).join(' ');
}

export function highlight(node: HTMLElement, query: string) {
  const source = node.textContent ?? '';
  const text = source.toLowerCase();
  // Only use offsets that still correspond to the original text.
  if (!query || text.length !== source.length) return;
  const matches: { start:number; end:number }[] = [];
  for (const term of new Set(query.toLowerCase().split(/\s+/))) {
    if (!term) continue;
    let start = text.indexOf(term);
    while (start !== -1) {
      matches.push({ start, end:start + term.length });
      start = text.indexOf(term, start + term.length);
    }
  }
  if (!matches.length) return;
  matches.sort((a,b) => a.start - b.start || b.end - a.end);
  node.replaceChildren();
  let cursor = 0;
  for (const {start, end} of matches) {
    if (start < cursor) continue;
    node.append(source.slice(cursor, start), el('mark', source.slice(start, end)));
    cursor = end;
  }
  node.append(source.slice(cursor));
}
