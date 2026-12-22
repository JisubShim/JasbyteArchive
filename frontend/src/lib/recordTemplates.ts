import { marked, type Token } from 'marked';

export const templates = [
  { type:'troubleshooting', label:'문제 해결', hint:'시도했지만 효과가 없던 방법과 확인된 원인을 구분해 보세요.',
    headings:['환경과 버전','증상과 오류','재현 조건','시도와 결과','확인한 원인','해결 방법','검증과 재발 방지'] },
  { type:'decision', label:'기술 결정', hint:'대안을 같은 기준으로 비교하고 어떤 조건에서 선택을 바꿀지 적어 보세요.',
    headings:['문제와 제약','대안과 비교 기준','선택과 이유','감수한 비용','검증 근거','재검토 조건'] },
  { type:'devlog', label:'적용 기록', hint:'예상한 효과와 직접 측정한 결과를 구분해 보세요.',
    headings:['프로젝트와 목표','적용한 개념','변경 내용','측정 조건과 결과','한계와 다음 작업'] },
];

export interface Addition {
  text:string;
  cursor:number;
  type?:string;
  duplicate?:boolean;
}

function blocks(markdown:string):Token[] {
  try { return marked.lexer(markdown).filter(t=>t.type!=='space'); }
  catch { throw new Error('Markdown 구조를 확인할 수 없습니다. 원문을 확인하세요.'); }
}

function append(body:string, content:string) {
  const gap = !body || body.endsWith('\n\n') ? '' : body.endsWith('\n') ? '\n' : '\n\n';
  const text = gap + content;
  if (new TextEncoder().encode(body+text).length>256*1024)
    throw new Error('추가하면 본문이 256 KiB를 넘습니다. 기존 내용을 줄여 주세요.');
  return text;
}

export function buildSource(body:string, title:string, value:string):Addition {
  if (!body.trim() && !title.trim()) throw new Error('먼저 제목이나 본문 한 줄을 입력하세요.');
  const memo=value.trim();
  if (!memo || [...memo].length>500) throw new Error('출처를 1~500자로 입력하세요.');
  if (/[\p{Cc}\p{Zl}\p{Zp}`]/u.test(value))
    throw new Error('줄바꿈, 제어 문자와 백틱을 빼고 한 줄로 입력하세요.');
  if (/(?:^|[/\\])jasbyte-images[/\\]/i.test(memo))
    throw new Error('내부 이미지 경로는 출처 메모에 넣을 수 없습니다. 이미지 붙여넣기를 이용하세요.');
  const text=append(body,'출처 메모 · `'+memo+'`\n');
  const last=blocks(body+text).at(-1);
  const code=last?.type==='paragraph' ? last.tokens?.at(-1) : undefined;
  if (code?.type!=='codespan' || code.text!==memo)
    throw new Error('출처를 추가할 수 없습니다. 끝나지 않은 코드나 HTML 블록을 확인하세요.');
  return {text,cursor:body.length+text.length};
}

export function buildTemplate(body:string, title:string, summary:string, template:typeof templates[number]):Addition {
  const {headings,type}=template;
  const needsSummary=!body.trim() && !title.trim();
  const first=needsSummary ? summary.trim() : '';
  if (needsSummary && (!first || [...first].length>200 || /[\r\n]/.test(summary)))
    throw new Error('첫 줄에 넣을 요약을 1~200자로 입력하세요.');
  const sections=headings.map(h=>'## '+h+'\n\n').join('\n');
  const text=append(body,(first ? first+'\n\n' : '')+sections);
  const tokens=blocks(body+text);
  if (tokens.length<headings.length || !tokens.slice(-headings.length).every((t,i)=>
    t.type==='heading' && t.depth===2 && t.text===headings[i]))
    throw new Error('양식을 추가할 수 없습니다. 끝나지 않은 코드나 HTML 블록을 확인하세요.');
  let matched=0;
  for (const t of tokens.slice(0,-headings.length)) {
    if (t.type==='heading' && t.depth===2 && t.text===headings[matched]) matched++;
  }
  return {text,type,duplicate:matched===headings.length,
    cursor:body.length+text.length-sections.length+headings[0].length+4};
}
