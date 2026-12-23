import { api, button, el, RequestError } from './api';
import type { Report } from './harness';
import { record } from './harness-history';
import { batchView } from './harness-monitor';
import type { Totals, Point } from './harness-metrics';

export type ArchiveState = {
  status:'ready'|'held'|'unavailable'; enabled:boolean; days:number; times?:number[];
  ticket?:string; due:boolean;
  current?:Totals; trend?:Point[];
};
type Saved = {state:ArchiveState; pair?:{time:number;report:Report}[]};
const date = (value:number)=>new Date(value).toLocaleString('ko-KR',{hour12:false});

function command(id:string, state:ArchiveState, action:string, range = '', signal?:AbortSignal) {
  return api<Saved>('/harness/'+id+'/history/'+action+'/'+state.ticket+range,
    {method:'POST',...(signal ? {signal} : {})});
}

export async function syncArchive(id:string, report:Report, signal?:AbortSignal) {
  const state = report.archive;
  if (state?.status !== 'ready' || !state.due) return '';
  try {
    report.archive = (await command(id,state,'sync','',signal)).state;
    return '';
  } catch (error) {
    if (error instanceof RequestError && [403,404].includes(error.status)) throw error;
    return problem(error);
  }
}

function problem(error:unknown) {
  return (error instanceof RequestError ? error.message : '이력 보관 요청의 결과를 확인할 수 없어요.')+' 다시 읽기로 확인하세요.';
}

export function archivePanel(root:HTMLDetailsElement, lock:(value:boolean)=>void, failed:(error:unknown)=>void,
  changed:(state:ArchiveState)=>void) {
  let openPair:((a:number,b:number)=>void) | undefined;
  let generation = 0;
  let active = false;
  const notice = el('p','','h-alert');
  notice.setAttribute('role','status');
  function reset() {
    openPair = undefined;
    generation++;
    if (active) lock(false);
    active = false;
    root.hidden = true;
    root.open = false;
    root.replaceChildren();
  }
  function show(id:string, names:string[], state?:ArchiveState, error = '') {
    if (!state) { reset(); return; }
    const run = ++generation;
    openPair = undefined;
    root.hidden = false;
    const times = state.times ?? [];
    const summary = el('summary','이력 보관');
    const status = state.status === 'held' ? '분석 완료 후 사용 가능' : state.status === 'unavailable' ?
      '보관 파일 확인 필요' : (state.enabled ? state.days+'일 보관 중' : times.length ? '보관 중지' : '꺼짐');
    summary.append(el('span',state.status === 'ready' ? status+' · '+times.length+'시점' : status,'badge'));
    root.replaceChildren(summary);
    if (state.status !== 'ready') {
      root.append(el('p',state.status === 'held' ? '폴더 대응과 분석 상태를 확인하세요. 기존 보관본은 유지됩니다.' :
        '보관 파일을 읽지 못했어요. Windows 계정과 파일 권한을 확인하세요. 기존 파일은 덮어쓰지 않습니다.'));
      return;
    }
    const controls = el('fieldset','','ha-controls');
    const settings = el('div','','row');
    const period = el('select');
    period.setAttribute('aria-label','보관 기간');
    for (const days of [30,90,365]) period.add(new Option(days+'일',String(days)));
    period.value = String(state.days);
    const output = el('div','','ha-result');
    notice.textContent = error;
    notice.hidden = !error;
    if (error) root.open = true;
    async function act(action:string,range='') {
      if (active || run !== generation) return;
      active = true;
      lock(true);
      controls.disabled = true;
      notice.hidden = true;
      output.replaceChildren();
      try {
        const result = await command(id,state!,action,range);
        if (run !== generation) return;
        if (result.pair) {
          const [a,b] = result.pair;
          const initial = record(undefined,a.report,names,a.time);
          const log = record(initial,b.report,names,b.time);
          const batch = log.batches[0];
          output.append(el('p',date(a.time)+' → '+date(b.time),'muted'));
          if (batch) output.append(batchView(batch));
          else output.append(el('p',log.held || initial.held ? '이 시점은 비교할 수 없어요.' : '두 시점의 구조가 같아요.'));
        } else {
          show(id,names,result.state);
          changed(result.state);
          root.querySelector('summary')?.focus();
        }
      } catch (e) {
        if (run !== generation) return;
        notice.textContent = problem(e);
        notice.hidden = false;
        failed(e);
      } finally {
        controls.disabled = false;
        if (active) {
          active = false;
          lock(false);
        }
      }
    }
    const enable = button(state.enabled ? '기간 변경' : '보관 켜기',()=>{
      if (Number(period.value) < state.days && times.length &&
          !window.confirm('새 기간을 넘긴 보관 시점은 삭제됩니다. 기간을 줄일까요?')) return;
      void act(period.value);
    },'primary');
    const adjust = ()=>{enable.disabled = state.enabled && Number(period.value) === state.days;};
    period.onchange = adjust;
    adjust();
    settings.append(period,enable);
    if (state.enabled) settings.append(button('보관 중지',()=>void act('off')));
    if (state.enabled || times.length) settings.append(button('보관 기록 삭제',()=>{
      if (window.confirm('이 범위의 보관 기록을 모두 삭제하고 보관을 끌까요? 되돌릴 수 없습니다. 프로젝트 파일은 유지됩니다.'))
        void act('clear');
    },'ha-delete'));
    controls.append(settings);
    if (times.length) {
      const latest = times[times.length-1];
      controls.append(el('small','최근 보관 · '+date(latest)));
    }
    if (times.length >= 2) {
      const row = el('div','','row');
      function picker(label:string, index:number) {
        const field = el('label',label);
        const select = el('select');
        for (const time of times) select.add(new Option(date(time),String(time)));
        select.selectedIndex = index;
        field.append(select);
        row.append(field);
        return select;
      }
      const from = picker('이전 시점',times.length-2);
      const to = picker('이후 시점',times.length-1);
      const compare = button('시점 비교',()=>void act('compare','/'+from.value+'/'+to.value));
      const warning = el('small','이전 시점보다 늦은 시점을 선택하세요.','error');
      warning.hidden = true;
      from.onchange = to.onchange = ()=>{
        output.replaceChildren();
        compare.disabled = Number(from.value) >= Number(to.value);
        warning.hidden = !compare.disabled;
      };
      openPair = async (a,b)=>{
        if (active || root.inert || !times.includes(a) || !times.includes(b) || a>=b) return;
        root.open = true;
        from.value = String(a);
        to.value = String(b);
        compare.disabled = false;
        warning.hidden = true;
        await act('compare','/'+a+'/'+b);
        if (run!==generation) return;
        const destination = notice.hidden ? output : notice;
        destination.tabIndex = -1;
        destination.focus();
        destination.scrollIntoView({block:'center'});
      };
      row.append(compare,warning);
      controls.append(el('b','보관 시점 비교'),row);
    } else if (state.enabled) {
      controls.append(el('small','구조가 바뀐 뒤 다시 읽으면 두 시점을 비교할 수 있어요.'));
    }
    root.append(el('p','이 프로젝트의 상대 경로·ID·연결·상태·근거 행을 현재 Windows 계정으로 보호해 저장해요. 선택한 기간 안에서 최근 30개까지 보관합니다.'),
      el('p','연결 해제와 보관 중지는 기록을 남겨요. 같은 폴더를 같은 순서로 다시 연결하고 동일하게 대응하세요.','muted'),
      controls,notice,output);
  }
  return {reset,show,compare:(a:number,b:number)=>openPair?.(a,b)};
}
