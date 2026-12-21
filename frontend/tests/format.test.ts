import { describe, expect, it } from 'vitest';
import { format, type Format } from '../src/lib/format';

function apply(value: string, from: number, to: number, kind: Format) {
  const edit = format(value, from, to, kind);
  const next = value.slice(0, edit.from) + edit.text + value.slice(edit.to);
  return [next, next.slice(edit.start, edit.end)];
}

describe('Markdown selection edits', () => {
  it('keeps adjacent text, selects the contents and unwraps emphasis', () => {
    expect(apply('🍀 한글 끝', 2, 6, 'bold')).toEqual(['🍀 **한글** 끝', '한글']);
    expect(apply('🍀 **한글** 끝', 5, 7, 'bold')).toEqual(['🍀 한글 끝', '한글']);
    expect(apply('**한글**', 2, 4, 'italic')).toEqual(['***한글***', '한글']);
    expect(apply('', 0, 0, 'italic')).toEqual(['*텍스트*', '텍스트']);
    expect(apply('문서', 0, 2, 'link')).toEqual(['[문서](https://)', 'https://']);
  });

  it('formats whole lines without touching the next row or duplicating headings', () => {
    expect(apply('가\n나\n다', 0, 4, 'numbers')[0]).toBe('1. 가\n2. 나\n다');
    expect(apply('# 제목', 3, 3, 'h2')[0]).toBe('## 제목');
    expect(apply('\n본문', 0, 0, 'quote')[0]).toBe('> \n본문');
    expect(apply('목록\n둘', 0, 4, 'bullets')[0]).toBe('- 목록\n- 둘');
  });

  it('keeps literal backticks in fenced code and escapes table cells', () => {
    expect(apply('a```b', 0, 5, 'block')).toEqual(['````\na```b\n````','a```b']);
    expect(apply('a|b', 0, 3, 'table')[0]).toContain('| a\\|b |  |');
  });
});
