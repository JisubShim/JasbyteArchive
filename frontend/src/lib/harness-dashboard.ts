import { button, el } from './api';
import type { Report } from './harness';
import { evidence, metrics, tools, windowStats, type Metric, type Totals } from './harness-metrics';

const keys = Object.keys(metrics) as Metric[];
const number = (n:number)=>n.toLocaleString('ko-KR');
function label(totals:Totals,key:Metric) {
  if (key==='missing') return number(totals.missing);
  const data = totals.alignment;
  if (!data) return '—';
  return key==='covered' ? data.specs ? data.covered+' / '+data.specs : '—' : number(data[key]);
}

function current(report:Report,names:string[],totals:Totals) {
  const panel = el('div','','hd-current');
  const cards = el('div','','hd-cards');
  const details = el('div','','hd-evidence');
  details.hidden = true;
  for (const key of keys) {
    const text = label(totals,key);
    const card = button('',()=>{
      const expand = card.getAttribute('aria-expanded')!=='true';
      for (const b of cards.querySelectorAll('button')) b.setAttribute('aria-expanded','false');
      details.replaceChildren();
      details.hidden = !expand;
      if (!expand) return;
      card.setAttribute('aria-expanded','true');
      const rows = evidence(report,names,key);
      const list = el('ul');
      let offset = 0;
      const more = button('다음 20건 보기',append);
      function append() {
        for (const item of rows.slice(offset,offset+20)) list.append(el('li',item));
        offset += 20;
        more.hidden = offset>=rows.length;
      }
      append();
      details.append(el('strong',metrics[key]+' · '+number(rows.length)+'건'),list,more);
    });
    card.dataset.metric = key;
    card.setAttribute('aria-expanded','false');
    card.disabled = text==='—' || text==='0';
    card.append(el('small',metrics[key]),el('b',text));
    cards.append(card);
  }
  panel.append(cards,details,el('small',totals.alignment ?
    '숫자를 눌러 근거를 확인하세요. 보류와 단독 근거는 파일·연결 행을 셉니다. 한쪽에만 있는 근거도 정상일 수 있어요.' :
    '선언과 비교할 수 없는 항목은 — 로 표시해요.','muted'));
  const group = el('div','','hd-tools');
  for (const tool of tools(report)) {
    const row = el('div');
    row.append(el('strong',tool.name),el('span',tool.declared?'선언됨':report.convention?.status==='valid'?'선언 없음':'선언 미확인'),
      el('small','자동 탐색 파일 '+tool.files+'개 · 누락 '+tool.missing+' · 확인 필요 '+tool.uncertain));
    group.append(row);
  }
  panel.append(group,el('small','도구별로 연결을 따라가며 공통 파일은 각 도구에 한 번씩 포함해요. 명세 검사 연결은 지정한 검사 파일이 모두 확인된 명세 수예요. 실제 실행 여부는 확인하지 않아요.','muted'));
  return panel;
}

export function dashboard(root:HTMLDetailsElement,compare:(a:number,b:number)=>void) {
  let days = 7;
  let refresh = ()=>{};
  root.ontoggle = ()=>{if (root.open) refresh();};
  function reset() {
    root.hidden = true;
    root.open = false;
    days = 7;
    refresh = ()=>{};
    root.replaceChildren();
  }
  function show(report:Report,names:string[],error='') {
    const state = report.archive;
    if (!state?.current) { reset(); return; }
    const totals = state.current;
    const summary = el('summary','상태 진단 및 추세');
    const held = state.status==='held';
    const note = held ? '진단 보류' : '누락 '+totals.missing+' · 보류 '+label(totals,'pending');
    summary.append(el('span',note));
    root.hidden = false;
    root.replaceChildren(summary);
    refresh = ()=>{};
    if (held) root.append(el('p','부분 분석 또는 선언 확인이 필요해요. 아래 수치는 확인된 범위만 포함하며 추세 비교는 보류합니다.','h-alert'));
    root.append(current(report,names,totals));
    if (held) return;
    if (state.status!=='ready' || error) {
      root.append(el('p','보관 상태를 확인한 뒤 다시 읽으면 추세를 볼 수 있어요.','h-alert'));
      return;
    }
    const trend = state.trend ?? [];
    const header = el('div','','row between hd-title');
    const range = el('div','','row');
    const chart = el('div');
    chart.setAttribute('aria-live','polite');
    header.append(el('strong','보관 시점별 추세'),range);
    for (const period of [7,30]) {
      const tab = button('최근 '+period+'일',()=>{days=period; refresh();});
      tab.dataset.days = String(period);
      range.append(tab);
    }
    root.append(header,chart);
    if (!state.enabled && trend.length) root.append(el('small','보관 중지 상태예요. 마지막 보관 값은 현재 진단과 다를 수 있어요.','muted'));
    let rendered = '';
    refresh = ()=>{
      for (const tab of range.querySelectorAll('button'))
        tab.setAttribute('aria-pressed',String(days===Number(tab.dataset.days)));
      const {points,changes,added,recovered} = windowStats(trend,days,Date.now());
      const windowKey = days+'-'+points[0]?.time+'-'+points.length;
      if (windowKey===rendered) return;
      rendered = windowKey;
      chart.replaceChildren();
      if (!points.length) {
        chart.append(el('p',trend.length || state.enabled ? '기간 내 보관 시점이 없어요.' : '이력 보관을 켜면 첫 시점부터 추세를 기록해요.','hd-empty'));
        return;
      }
      const stats = el('div','','row hd-stats');
      stats.append(el('b','보관 시점 '+points.length+'개'));
      if (changes) stats.append(el('span','구조 변화 '+changes+'회'),el('span','새 누락 '+added+'건'),el('span','누락 복구 '+recovered+'건'));
      else stats.append(el('span','변화 확인에는 두 시점이 필요해요.'));
      const rows = el('div','','hd-series');
      const headings = el('div','','hd-point');
      headings.append(el('span','보관 시각'),...keys.map(k=>el('span',metrics[k])),el('span','직전 대비'));
      rows.append(headings);
      const values = (t:Totals,k:Metric)=>k==='missing' ? t.missing : t.alignment?.[k] ?? 0;
      const max = keys.map(k=>Math.max(1,...points.map(p=>values(p.totals,k))));
      for (const [index,point] of points.entries()) {
        const row = el('div','','hd-point');
        const date = new Date(point.time).toLocaleString('ko-KR',{hour12:false});
        row.append(el('time',date));
        for (const [i,key] of keys.entries()) {
          const cell = el('div','','hd-value');
          cell.append(el('small',metrics[key]),el('b',label(point.totals,key)));
          const before = points[index-1]?.totals;
          if (before && label(before,key)!=='—' && label(point.totals,key)!=='—') {
            const delta = values(point.totals,key)-values(before,key);
            if (delta) cell.append(el('span',(delta>0?'+':'')+number(delta),'hd-delta'));
          }
          const bar = el('i');
          const scale = key==='covered' ? point.totals.alignment?.specs || 1 : max[i];
          bar.style.width = (100*values(point.totals,key)/scale)+'%';
          cell.append(bar);
          row.append(cell);
        }
        if (index===0) row.append(el('small','첫 관측'));
        else {
          const control = button('변화 상세',()=>compare(points[index-1].time,point.time));
          control.setAttribute('aria-label',date+' 직전 대비 변화 상세');
          row.append(control);
        }
        rows.append(row);
      }
      chart.append(stats,rows,el('small','증감은 직전 시점과 비교한 수입니다. 막대는 각 열의 최댓값 기준이며 명세는 연결 비율입니다. 관측 사이의 변경은 알 수 없어요.','muted'));
    };
    refresh();
  }
  return {show,reset,refresh:()=>refresh()};
}
