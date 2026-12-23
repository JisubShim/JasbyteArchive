import { button, el } from './api';
import { cardHeight, fields, layout, matches, nameOf, statusNames, types, type Entry, type Relation } from './harness-layout';

const symbols = {
  agent:'M4 5h16v14H4z M7 10l3 2-3 2m6 0h4',
  skill:'M13 2L4 14h7l-1 8 10-13h-8z',
  check:'M4 12l5 5L20 6',
  rule:'M12 2L4 5v6q0 7 8 11 8-4 8-11V5z M9 11l2 2 4-4',
  specification:'M5 3h10l4 4v14H5z M9 11h6M9 15h6M14 3v5h5',
  instruction:'M12 6Q7 3 2 5v14q5-2 10 1 5-3 10-1V5q-5-2-10 1v14',
  plan:'M4 5h16M4 12h10M4 19h6',
  tasks:'M3 6l2 2 3-4m3 2h10M3 16l2 2 3-4m3 2h10',
};
const notes = {
  declared:'도구의 실제 실행 여부는 확인하지 않습니다.',
  present:'지정한 경로의 파일을 확인했습니다.',
  missing:'대응한 폴더에 파일이 없습니다. 선언 경로를 확인하세요.',
  blocked:'읽기 범위 또는 파일 보호 정책으로 확인을 차단했습니다.',
  unbound:'위에서 이 별칭에 대응할 폴더를 지정하세요.',
  unknown:'접근 오류 또는 분석 한도로 확인하지 못했습니다. 다시 읽어 보세요.',
};

function svg(tag:string, attrs: Record<string, string>) {
  const node = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const [name, value] of Object.entries(attrs)) node.setAttribute(name, value);
  return node;
}

function icon(kind:Entry['kind']) {
  const node = svg('svg', {viewBox:'0 0 24 24', 'aria-hidden':'true', class:'hg-icon'});
  node.append(svg('path', {d:symbols[kind]}));
  return node;
}

function wires(model: ReturnType<typeof layout>, selected:number) {
  const plane = svg('svg', {'aria-hidden':'true',viewBox:'0 0 1000 ' + model.height, preserveAspectRatio:'none'});
  for (const {from,to} of model.edges) {
    const a = model.points.get(from)!;
    const b = model.points.get(to)!;
    const x = (a.left + model.width)*10;
    const y = a.top + cardHeight/2;
    const end = b.left*10;
    const bottom = b.top + cardHeight/2;
    const mid = (x+end)/2;
    const hot = from === selected || to === selected;
    const group = svg('g', {class:hot ? 'hg-active' : 'hg-muted'});
    group.append(svg('path', {d:`M${x} ${y} C${mid} ${y} ${mid} ${bottom} ${end-8} ${bottom}`,
      fill:'none',stroke:'currentColor','vector-effect':'non-scaling-stroke'}));
    group.append(svg('path', {d:`M${end-11} ${bottom-4.5} l10 4.5 -10 4.5z`,fill:'currentColor'}));
    if (hot) plane.append(group);
    else plane.prepend(group);
  }
  return plane;
}

function pan(view:HTMLDivElement) {
  let drag: {x:number;y:number} | undefined;
  view.onpointerdown = e => {
    if (e.pointerType !== 'mouse' || e.button !== 0 || (e.target as Element).closest('button')) return;
    drag = {x:e.clientX+view.scrollLeft, y:e.clientY+view.scrollTop};
    view.setPointerCapture(e.pointerId);
  };
  view.onpointermove = e => {
    if (drag) view.scrollTo(drag.x-e.clientX, drag.y-e.clientY);
  };
  view.onlostpointercapture = () => { drag = undefined; };
}

export function graph(items:Entry[], links:Relation[], names:string[]) {
  const index = new Map(items.map(item => [item.index, item]));
  const history:number[] = [];
  let selected = items.find(item => item.kind === 'skill' && links.some(link => link.from === item.index))?.index
    ?? items.find(item => item.kind === 'agent')?.index ?? items[0].index;
  let overview = false;
  let zoom = 100;
  const root = el('section', '', 'hg');
  root.setAttribute('aria-label', '하네스 선언 그래프');
  const toolbar = el('div', '', 'hg-toolbar row between');
  const modes = el('div', '', 'row h-tabs');
  const local = button('주변 연결', () => changeMode(false));
  const full = button('전체 구조', () => changeMode(true));
  modes.append(local, full);
  const controls = el('div', '', 'row hg-zoom');
  const smaller = button('−', () => resize(zoom-15));
  smaller.setAttribute('aria-label', '그래프 축소');
  const larger = button('+', () => resize(zoom+15));
  larger.setAttribute('aria-label', '그래프 확대');
  const reset = button('', () => resize(100));
  reset.setAttribute('aria-label', '기본 배율로 선택 항목 보기');
  controls.append(smaller, reset, larger);
  const search = el('input');
  search.type = 'search';
  search.placeholder = '이름·경로·상태 검색';
  search.setAttribute('aria-label', '선언 항목 검색');
  const results = el('div', '', 'hg-results');
  results.hidden = true;
  results.setAttribute('role', 'group');
  results.setAttribute('aria-label', '선언 검색 결과');
  const back = button('← 이전', () => select(history.pop()!, false));
  const actions = el('div', '', 'row');
  actions.append(back, modes);
  toolbar.append(actions, search, controls);
  const view = el('div', '', 'hg-view');
  view.setAttribute('role','group');
  view.setAttribute('aria-label','선언 항목과 방향선');
  view.tabIndex = 0;
  pan(view);
  const board = el('div', '', 'hg-board');
  view.append(board);
  const details = el('div', '', 'hg-details');
  const evidence = el('div', '', 'hg-evidence');
  const count = el('small');
  const caption = el('div', '', 'row between hg-caption');
  caption.append(count, el('small','화살표는 선언 방향 · 빈 곳을 끌어 이동'));
  root.append(toolbar, results, details, view, caption, evidence);

  function center() {
    if (!view.clientWidth) return;
    const target = board.querySelector<HTMLElement>('[aria-pressed=true]')!;
    const card = target.getBoundingClientRect();
    const frame = view.getBoundingClientRect();
    view.scrollBy(card.left + card.width/2 - frame.left - frame.width/2,
      card.top + card.height/2 - frame.top - frame.height/2);
  }

  function resize(value:number) {
    zoom = value;
    smaller.disabled = zoom <= 55;
    larger.disabled = zoom >= 160;
    reset.textContent = zoom + '%';
    board.style.zoom = String(zoom/100);
    center();
  }

  function changeMode(all:boolean) {
    overview = all;
    render(false);
  }

  function select(id:number, remember = true) {
    if (remember && selected !== id) history.push(selected);
    selected = id;
    search.value = '';
    results.hidden = true;
    render(true);
  }

  function describe(item:Entry) {
    return [types[item.kind], nameOf(item), statusNames[item.status], item.alias, item.path, item.line+'행']
      .filter(Boolean).join(' · ');
  }

  function render(move:boolean) {
    local.setAttribute('aria-pressed', String(!overview));
    full.setAttribute('aria-pressed', String(overview));
    back.disabled = history.length === 0;
    const model = layout(items, links, selected, overview);
    const current = index.get(selected)!;
    const heading = el('h2', nameOf(current));
    heading.tabIndex = -1;
    const identity = el('div', '', 'row');
    identity.append(icon(current.kind), el('strong',types[current.kind]), heading,
      el('span',statusNames[current.status],'hg-status'));
    const detail = el('div');
    const path = current.alias && current.path ? current.alias + ':' + current.path : current.path;
    const file = [current.root === undefined ? null : names[current.root], path ?? current.alias]
      .filter(Boolean).join(' · ');
    detail.append(identity, el('small', 'harness.yaml · ' + current.line + '행' + (file ? ' · '+file : '')));
    details.dataset.state = current.status;
    details.dataset.kind = current.kind;
    details.replaceChildren(detail, el('small',current.kind === 'check' && current.status === 'present'
      ? '파일만 확인했으며 검사를 실행하지 않았습니다.' : notes[current.status]));
    count.textContent = '항목 ' + model.points.size + '개 · 연결 ' + model.edges.length + '개';
    board.style.height = model.height+'px';
    board.style.minWidth = (overview || (model.incoming.length && model.outgoing.length) ? 760 : 570)+'px';
    board.replaceChildren(wires(model, selected));
    for (const {item, left, top} of model.points.values()) {
      const card = button('', () => select(item.index), 'hg-node');
      card.style.left = left+'%';
      card.style.top = top+'px';
      card.style.width = model.width+'%';
      card.style.height = cardHeight+'px';
      card.dataset.kind = item.kind;
      card.dataset.state = item.status;
      card.dataset.index = String(item.index);
      card.setAttribute('aria-pressed',String(item.index === selected));
      card.setAttribute('aria-label',describe(item));
      card.title = describe(item);
      const row = el('span', '', 'hg-type');
      row.append(icon(item.kind),el('span',types[item.kind]),el('span',statusNames[item.status],'hg-status'));
      card.append(row, el('strong',nameOf(item)));
      board.append(card);
    }

    evidence.replaceChildren();
    function branch(group:Relation[], incoming:boolean) {
      if (!group.length) return;
      const side = el('section');
      const label = incoming ? '들어오는 연결' : '나가는 연결';
      side.setAttribute('aria-label', label);
      side.append(el('h3',label + ' · ' + group.length));
      for (const edge of group) {
        const other = index.get(incoming ? edge.from : edge.to)!;
        const item = button('', () => select(other.index));
        item.append(el('span', (incoming ? '← ' : '→ ') + nameOf(other)),
          el('small',fields[edge.field] + ' · ' + edge.line + '행'));
        item.title = describe(other);
        side.append(item);
      }
      evidence.append(side);
    }
    branch(model.incoming,true);
    branch(model.outgoing,false);
    if (!evidence.childElementCount) evidence.append(el('small','이 항목에 선언된 연결이 없습니다.'));
    if (move) heading.focus();
    resize(zoom);
  }

  search.oninput = () => {
    results.hidden = !search.value.trim();
    results.replaceChildren();
    if (results.hidden) return;
    for (const item of items.filter(item => matches(item,search.value))) {
      const row = button('', () => select(item.index));
      row.append(el('strong', nameOf(item)), el('small',describe(item)));
      results.append(row);
    }
    if (!results.childElementCount) results.append(el('p','일치하는 선언 항목이 없습니다.'));
  };
  search.onkeydown = event => {
    if (event.isComposing) return;
    if (event.key === 'Escape') { search.value = ''; results.hidden = true; }
    if (event.key === 'Enter' && !results.hidden) results.querySelector('button')?.click();
  };
  render(false);
  // Recenter inside the diagram when the rail collapses or the viewport rotates.
  const observer = new ResizeObserver(() => {
    if (!view.isConnected) observer.disconnect();
    else center();
  });
  observer.observe(view);
  return {root, center, select};
}
