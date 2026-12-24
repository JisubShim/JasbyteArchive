import { button, el } from './api';
import type { Batch, Change, HistoryLog } from './harness-history';

const time = (stamp:number) => new Date(stamp).toLocaleTimeString('ko-KR',{hour12:false});

function detail(change:Change) {
  const item = (change.after ?? change.before)!;
  const row = el('li');
  const tag = el('strong',change.action);
  tag.dataset.action = change.action;
  const content = el('div');
  const title = el('div','','row');
  title.append(el('b',item.source+' · '+item.kind));
  if (change.missing) title.append(el('span','새 누락','badge'));
  if (change.pending) title.append(el('span','새 보류','badge'));
  if (change.resolved) title.append(el('span','해결 근거','hh-resolved'));
  content.append(title,el('p',item.label));
  for (const [label, fact] of [['이전',change.before],['현재',change.after]] as const) {
    if (!fact) continue;
    content.append(el('small',[label,fact.path,fact.status,fact.verdict,fact.reason,
      fact.line ? fact.line+'행' : ''].filter(Boolean).join(' · ')));
  }
  row.append(tag,content);
  return row;
}

export function batchView(batch:Batch) {
  const pane = el('div','','hh-batch');
  const filters = el('div','','row h-tabs');
  const rows = el('ul');
  const selected = el('small');
  const counts = batch.counts;
  const summary = el('div','','row between');
  summary.append(el('b',time(batch.from)+' → '+time(batch.time)),
    el('small','추가 '+counts.추가+' · 제외 '+counts.제외+' · 변경 '+counts.변경));
  const tests:Record<string,(r:Change)=>boolean> = {
    전체:()=>true, 선언:r=>(r.after ?? r.before)!.source === '선언',
    자동:r=>(r.after ?? r.before)!.source === '자동',
    '새 누락':r=>r.missing, '새 보류':r=>r.pending, '해결 근거':r=>r.resolved,
  };
  function filter(name:string) {
    for (const tab of filters.querySelectorAll('button'))
      tab.setAttribute('aria-pressed',String(tab.dataset.name === name));
    const hits = batch.rows.filter(tests[name]);
    selected.textContent = '상세 '+hits.length+'건';
    rows.replaceChildren(...hits.map(detail));
    if (!hits.length) rows.append(el('li','조건에 맞는 상세 내역이 없어요.','muted'));
    rows.scrollTop = 0;
  }
  for (const [name,test] of Object.entries(tests)) {
    const tab = button(name+' '+batch.rows.filter(test).length,()=>filter(name));
    tab.dataset.name = name;
    filters.append(tab);
  }
  pane.append(summary);
  if (batch.total > batch.rows.length)
    pane.append(el('p','새 누락 '+batch.missing+' · 새 보류 '+batch.pending+
      ' · 우선순위에 따라 상세 '+(batch.total-batch.rows.length)+'건 생략. 필터는 표시된 내역 기준입니다.','h-alert'));
  pane.append(filters,selected,rows);
  filter('전체');
  return pane;
}

export function historyPanel(root:HTMLElement) {
  const bar = el('div','','row');
  const open = button('변경 이력',()=>{
    body.hidden = !body.hidden;
    open.setAttribute('aria-expanded',String(!body.hidden));
  });
  const state = el('span');
  state.setAttribute('aria-live','polite');
  bar.append(open,state);
  const body = el('div','','hh-body');
  const entries = el('div','','hh-entries');
  body.append(el('small','페이지 이력은 최근 변경 20회를 기억해요. 선언과 자동 근거를 따로 셉니다. 제외는 분석에서 더 이상 보이지 않는다는 뜻이에요.'),entries);
  root.append(bar,body);
  let shown:Batch[] | undefined;
  function reset() {
    root.hidden = true;
    open.textContent = '변경 이력';
    open.setAttribute('aria-expanded','false');
    body.hidden = true;
    entries.replaceChildren();
    state.textContent = '';
    shown = undefined;
  }
  function update(log:HistoryLog) {
    root.hidden = false;
    state.textContent = log.message;
    state.className = log.held ? 'hh-held' : '';
    if (shown === log.batches) return;
    shown = log.batches;
    open.textContent = '변경 이력 · '+shown.length+'회';
    entries.replaceChildren();
    if (!shown.length) {
      entries.append(el('p',log.baseline ? '프로젝트를 변경한 뒤 다시 읽기를 누르면 차이를 표시해요.' :
        '분석이 완료되면 비교 기준을 설정해요.','muted'));
      return;
    }
    const timeline = el('div','','hh-timeline');
    const content = el('div');
    const choose = (batch:Batch,tab:HTMLButtonElement)=>{
      for (const child of timeline.children) child.setAttribute('aria-pressed',String(child === tab));
      content.replaceChildren(batchView(batch));
    };
    for (const batch of shown) {
      const tab = button('',()=>choose(batch,tab));
      tab.append(el('b',time(batch.time)+' · '+batch.total+'건'),
        el('small','새 누락 '+batch.missing+' · 새 보류 '+batch.pending));
      timeline.append(tab);
    }
    entries.append(timeline,content);
    choose(shown[0],timeline.querySelector('button')!);
  }
  reset();
  return {reset, update};
}
