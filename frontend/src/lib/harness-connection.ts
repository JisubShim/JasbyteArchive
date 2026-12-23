import { button, el } from './api';
import type { Entry, Relation } from './harness-layout';

type Binding = { alias:string; role:'source'|'documentation'; root?:number };
export type Convention = {
  status:string; candidates:number[]; selected?:number; project_id?:string;
  roots?:Binding[]; links?:Relation[]; items?:Entry[];
  error?:{message:string; line?:number; column?:number};
};

export function connection(root:HTMLElement, names:string[], data:Convention, apply:(path:string)=>void) {
  if (data.status === 'absent' && data.selected === undefined) return;
  const panel = el('section', '', 'panel h-convention');
  panel.setAttribute('aria-label', '하네스 선언 연결');
  const folder = (i:number) => (i+1) + ' · ' + names[i];
  const selected = data.selected;
  const header = el('div', '', 'row between');
  header.append(el('strong', 'harness.yaml' + (data.project_id ? ' · ' + data.project_id : '')));
  if (selected !== undefined && data.candidates.includes(selected))
    header.append(el('small', '선언 위치 ' + folder(selected), 'muted'));
  panel.append(header);
  if (data.status === 'valid') {
    const labels = {present:'파일 확인', unbound:'미연결', missing:'누락', blocked:'차단', unknown:'확인 불가'};
    const summary = ['선언 연결 ' + data.links!.length + '개'];
    for (const [status, label] of Object.entries(labels)) {
      const count = data.items!.filter(item => item.status === status).length;
      if (count) summary.push(label + ' ' + count + '개');
    }
    header.append(el('p', summary.join(' · ')));
    if (data.roots?.length === 2) {
      const row = el('div', '', 'row');
      const selects = new Map<string, HTMLSelectElement>();
      for (const role of ['source', 'documentation']) {
        const binding = data.roots.find(b => b.role === role)!;
        const label = el('label', binding.alias + (role === 'source' ? ' · 소스' : ' · 문서'));
        const select = el('select');
        select.add(new Option('미연결', '-'));
        names.forEach((_, i) => select.add(new Option(folder(i), String(i))));
        select.value = String(binding.root ?? '-');
        selects.set(role, select);
        label.append(select);
        row.append(label);
      }
      const source = selects.get('source')!;
      const docs = selects.get('documentation')!;
      const save = button('폴더 대응 적용', () => apply([selected, source.value, docs.value].join('/')), 'primary');
      const warning = el('p', '두 별칭에 서로 다른 폴더를 지정하세요.', 'h-alert');
      warning.hidden = true;
      source.onchange = docs.onchange = () => {
        save.disabled = source.value !== '-' && source.value === docs.value;
        warning.hidden = !save.disabled;
      };
      row.append(save);
      const settings = el('details');
      settings.open = data.roots.some(binding => binding.root === undefined);
      settings.append(el('summary','폴더 대응 설정'),row, warning);
      panel.append(settings);
      if (names.length === 1) panel.append(el('small', '다른 폴더는 자료 폴더 추가로 연결하세요.', 'muted'));
    }
  } else {
    const error = data.error;
    const location = error?.line ? ' · ' + error.line + '행' + (error.column ? ' ' + error.column + '열' : '') : '';
    const message = data.status === 'conflict' ? '사용할 선언 파일을 선택하세요.' :
      data.status === 'absent' ? '선택한 선언 파일이 없습니다.' :
      error?.message ?? '선언 파일을 읽을 수 없습니다. 파일과 접근 권한을 확인하세요.';
    panel.append(el('p', message + location + ' 자동 분석만 표시합니다.', 'h-alert'));
  }
  const candidates = el('div', '', 'row');
  for (const index of data.candidates) {
    if (index !== selected) candidates.append(button(folder(index) + ' 선언 선택', () => apply(index + '/-/-')));
  }
  if (selected !== undefined && !data.candidates.includes(selected))
    candidates.append(button('선언 선택 초기화', () => apply('-/-/-')));
  if (candidates.childElementCount) panel.append(candidates);
  root.prepend(panel);
}
