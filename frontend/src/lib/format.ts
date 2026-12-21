export type Format = 'h1' | 'h2' | 'h3' | 'bold' | 'italic' | 'strike' | 'quote'
  | 'bullets' | 'numbers' | 'link' | 'code' | 'block' | 'table';

const prefixes = {
  h1: '# ', h2: '## ', h3: '### ', quote: '> ', bullets: '- ', numbers: '1. ',
};

function edit(from: number, to: number, text: string, start = 0, end = text.length) {
  return { from, to, text, start: from + start, end: from + end };
}

function lines(value: string, from: number, to: number, kind: keyof typeof prefixes) {
  const left = value.slice(0, from).lastIndexOf('\n') + 1;
  const limit = to > from && value[to - 1] === '\n' ? to - 1 : to;
  const next = value.indexOf('\n', limit);
  const right = next < 0 ? value.length : next;
  const rows = value.slice(left, right).split('\n');
  const remove = rows.every(row => kind === 'numbers' ? /^\d+\. /.test(row) : row.startsWith(prefixes[kind]));
  const formatted = rows.map((row, i) => {
    if (remove) return kind === 'numbers' ? row.replace(/^\d+\. /, '') : row.slice(prefixes[kind].length);
    if (kind.startsWith('h')) row = row.replace(/^#{1,6} /, '');
    if (kind === 'bullets' || kind === 'numbers') row = row.replace(/^(?:[-+*]|\d+\.) /, '');
    return (kind === 'numbers' ? (i + 1) + '. ' : prefixes[kind]) + row;
  });
  const text = formatted.join('\n');
  if (from !== to) return edit(left, right, text);
  const caret = Math.max(0, from - left + text.length - (right - left));
  return edit(left, right, text, caret, caret);
}

function ticks(content: string, min: number) {
  let n = min;
  for (const match of content.matchAll(/`+/g)) n = Math.max(n, match[0].length + 1);
  return '`'.repeat(n);
}

export function format(value: string, from: number, to: number, kind: Format) {
  const selected = value.slice(from, to);
  switch (kind) {
    case 'h1': case 'h2': case 'h3': case 'quote': case 'numbers': case 'bullets':
      return lines(value, from, to, kind);
  }

  if (kind === 'link') {
    const label = selected || '링크 제목';
    const url = 'https://';
    const text = '[' + label + '](' + url + ')';
    return selected ? edit(from, to, text, label.length + 3, text.length - 1)
      : edit(from, to, text, 1, 1 + label.length);
  }

  if (kind === 'block' || kind === 'table') {
    const before = from && value[from - 1] !== '\n' ? '\n\n' : '';
    const after = to < value.length && value[to] !== '\n' ? '\n\n' : '';
    if (kind === 'table') {
      const rows = selected.split('\n').map(row => '| ' + row.replaceAll('|', '\\|') + ' |  |');
      const header = '| 항목 | 설명 |\n| --- | --- |\n';
      const text = before + header + (selected ? rows.join('\n') : '| 값 | 내용 |') + after;
      const start = before.length + 2;
      return edit(from, to, text, start, start + 2);
    }
    const fence = ticks(selected, 3);
    const content = selected || '코드';
    const start = before.length + fence.length + 1;
    const text = before + fence + '\n' + content + (content.endsWith('\n') ? '' : '\n') + fence + after;
    return edit(from, to, text, start, start + content.length);
  }

  if (kind !== 'code' && selected.trim() && selected !== selected.trim()) {
    return format(value, from + selected.length - selected.trimStart().length,
      to - (selected.length - selected.trimEnd().length), kind);
  }
  const marker = kind === 'bold' ? '**' : kind === 'italic' ? '*' : kind === 'strike' ? '~~' : ticks(selected, 1);
  const padding = kind === 'code' && /^`|`$/.test(selected) ? ' ' : '';
  const open = marker + padding;
  const close = padding + marker;
  const boldOnly = kind === 'italic' && value.slice(0, from).endsWith('**') &&
    value.startsWith('**', to) && !value.startsWith('***', to);
  if (!boldOnly && selected && value.slice(0, from).endsWith(open) && value.startsWith(close, to)) {
    return edit(from - open.length, to + close.length, selected);
  }
  const content = selected || (kind === 'code' ? '코드' : '텍스트');
  return edit(from, to, open + content + close, open.length, open.length + content.length);
}
