import { button, el } from './api';
import type { Report } from './harness';
import { types, statusNames } from './harness-layout';

export type Candidate = {root:number; path:string; basis:string; present:boolean};
type Edge = Report['edges'][number];

export function candidateLocation(names:string[], c:Candidate) {
  return (c.root+1)+' · '+names[c.root]+' / '+c.path;
}

// Inspection uses the current report only. It cannot bind a root or change an edge.
export function inspectReferences(report:Report, names:string[], edge:Edge) {
  const paths = edge.candidates ?? [];
  if (!paths.length) return;
  const details = el('details','','hr-inspect');
  const found = paths.some(c=>c.present);
  details.append(el('summary',found ? '동명 후보 '+paths.length+'개 대조' : '확인한 위치 '+paths.length+'곳'));
  const description = found ? '후보를 선택해 선언과 대조하세요. 선택은 판정에 반영되지 않아요.'
    : '확인한 위치에 파일이 없어요. 예시나 설치 예정 경로인지 확인하세요.';
  details.append(el('p',description,'muted'));
  const options = el('div','','hr-options');
  const preview = el('div','','hr-preview');
  preview.setAttribute('role','status');
  function inspect(candidate:Candidate) {
    Array.from(options.children).forEach((b,i)=>b.setAttribute('aria-pressed',String(paths[i]===candidate)));
    preview.replaceChildren(el('strong',candidateLocation(names,candidate)));
    const entries = report.convention?.items?.filter(item=>item.root===candidate.root &&
      item.path?.toLowerCase()===candidate.path.toLowerCase()) ?? [];
    for (const entry of entries) {
      const label = [types[entry.kind],entry.id,statusNames[entry.status],'harness.yaml '+entry.line+'행'];
      preview.append(el('p',label.filter(Boolean).join(' · ')));
    }
    if (!entries.length) preview.append(el('p',report.convention?.status==='valid' ?
      '이 경로에 대응하는 선언이 없어요.' : '대조할 선언이 없어요.'));
    const alias = report.convention?.roots?.find(b=>b.root===candidate.root)?.alias;
    const path = alias+':'+candidate.path;
    if (alias && alias.length>1 && path.length<=300 && !/\s/.test(path))
      preview.append(el('p','인라인 표기 예'),el('code','`'+path+'`'));
  }
  for (const c of paths) {
    if (!c.present) {
      options.append(el('p',c.basis+' · '+candidateLocation(names,c)));
      continue;
    }
    const pick = button('',()=>inspect(c),'h-item');
    pick.setAttribute('aria-pressed','false');
    pick.append(el('small',c.basis),el('strong',candidateLocation(names,c)));
    options.append(pick);
  }
  details.append(options,preview);
  return details;
}
