import { expect, test } from 'vitest';
import { buildSource, buildTemplate, templates } from '../src/lib/recordTemplates';

test('sources are a single literal line outside code and cannot activate pending images',()=>{
  const make=(value:string)=>buildSource('근거','',value);
  for (const bad of ['  ','a\nb','a\t','a`b','\u0000','😀'.repeat(501),'../jasbyte-images/file.png'])
    expect(()=>make(bad)).toThrow();
  expect(()=>buildSource('','','실험')).toThrow();
  expect(()=>buildSource('~~~ts','','근거')).toThrow();
  expect(make('😀'.repeat(500)).text).toContain('😀'.repeat(500));
  expect(make(' a ').text).toBe('\n\n출처 메모 · `a`\n');
});

test('templates preserve prose, start on a blank line and detect repeated sections',()=>{
  const body='기존 문장\n\n```cs\nOnHit();\n```';
  for (const t of templates) {
    const result=buildTemplate(body,'','',t);
    expect(result.text.startsWith('\n\n## '+t.headings[0])).toBe(true);
    expect((body+result.text).slice(result.cursor-1,result.cursor+1)).toBe('\n\n');
    expect(result.duplicate).toBe(false);
    expect(buildTemplate(body+result.text,'','',t).duplicate).toBe(true);
    expect(buildTemplate('','','한 줄',t).text.startsWith('한 줄\n\n')).toBe(true);
    expect(()=>buildTemplate('','','',t)).toThrow(/요약/);
    expect(()=>buildTemplate('~~~cs\n','','',t)).toThrow(/코드/);
  }
});

test('summary and appended body respect Unicode and UTF-8 limits',()=>{
  const make=(body:string,summary='')=>buildTemplate(body,'',summary,templates[0]);
  expect(make('','😀'.repeat(200)).type).toBe('troubleshooting');
  expect(()=>make('','😀'.repeat(201))).toThrow(/요약/);
  const prefix='한😀';
  const remaining=256*1024-new TextEncoder().encode(prefix+make(prefix).text).length;
  expect(make(prefix+'x'.repeat(remaining)).text).toBeTruthy();
  expect(()=>make(prefix+'x'.repeat(remaining+1))).toThrow(/256/);
});
