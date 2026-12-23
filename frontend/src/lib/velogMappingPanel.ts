import { button, el } from './api';
import type { Output } from './draftReview';
import { mappedBody, readUploads } from './velogMapping';

export function mappingPanel(post:Output, thumbnails:HTMLImageElement[], update:(body?:string)=>void) {
  const panel = el('section','','stack velog-mapping');
  const input = el('textarea');
  input.rows = 4;
  input.autocomplete = 'off';
  input.spellcheck = false;
  input.setAttribute('aria-label','Velog 이미지 주소 목록');
  input.placeholder = '![](https://velog.velcdn.com/images/…/image.png)';
  const status = el('p','','muted');
  status.role = 'status';
  const list = el('div','','stack');
  let urls:string[] = [];
  const assigned = post.images.map(()=>el('code'));
  const groups = post.images.map(()=>el('div','','stack'));
  const settings = post.placements.map(place=>{
    const i = place.number - 1;
    const group = groups[i];
    const label = '이미지 '+place.number+' · '+post.images[i].uses[group.childElementCount];
    const line = el('div','','row');
    const center = el('input');
    center.type = 'checkbox';
    center.checked = place.center;
    center.setAttribute('aria-label',label+' 가운데 정렬');
    const align = el('label','','row');
    align.append(center,'가운데 정렬');
    const width = el('input');
    width.type = 'text';
    width.placeholder = '자동';
    width.value = place.width === 'auto' ? '' : place.width;
    width.setAttribute('aria-label',label+' 너비');
    const size = el('label','너비','row');
    size.append(width);
    line.append(el('small',post.images[i].uses[group.childElementCount]),align,size);
    group.append(line);
    return {center,width};
  });

  function pending() {
    update();
    apply.disabled = false;
    status.className = 'muted';
    status.textContent = urls.length+'개 연결 대기 · 파일과 주소 순서를 대조한 뒤 적용하세요.';
  }
  function swap(i:number,j:number) {
    [urls[i],urls[j]] = [urls[j],urls[i]];
    assigned[i].textContent = urls[i];
    assigned[j].textContent = urls[j];
    pending();
  }
  for (const [i,image] of post.images.entries()) {
    const row = el('div','','asset-row');
    const summary = el('div','','mapping-info');
    summary.append(el('strong','이미지 '+String(image.number).padStart(2,'0')+' · '+image.alt),assigned[i]);
    row.append(thumbnails[i].cloneNode(),summary);
    if (post.images.length > 1) {
      const controls = el('div','','row');
      for (const [direction,step] of [['위로',-1],['아래로',1]] as const) {
        const move = button('주소 '+direction,()=>swap(i,i+step));
        move.setAttribute('aria-label','이미지 '+image.number+' 주소 '+direction);
        move.disabled = i+step < 0 || i+step >= post.images.length;
        controls.append(move);
      }
      row.append(controls);
    }
    row.append(groups[i]);
    list.append(row);
  }
  list.oninput = pending;
  const apply = button('확인한 주소와 배치 적용',()=>{
    try {
      update(mappedBody(post,urls,settings.map(({center,width})=>({
        center:center.checked,width:width.value.trim() || 'auto',
      }))));
      apply.disabled = true;
      status.className = '';
      status.textContent = '이미지 '+urls.length+'장 · '+settings.length+'곳 적용 완료. 아래 본문을 복사해 Velog에서 미리보세요.';
    } catch (error) { report(error); }
  },'primary');
  function report(error:unknown) {
    status.className = 'error';
    status.textContent = error instanceof Error ? error.message : '이미지 주소와 배치를 확인하세요.';
  }
  function parse() {
    urls = [];
    list.hidden = apply.hidden = true;
    update(input.value.trim() ? undefined : post.body);
    status.textContent = '';
    if (!input.value.trim()) return;
    try {
      urls = readUploads(input.value,post.images.length);
      assigned.forEach((line,i)=>{ line.textContent = urls[i]; });
      list.hidden = apply.hidden = false;
      pending();
    } catch (error) { report(error); }
  }
  input.oninput = parse;
  const reset = button('표식 본문으로 되돌리기',()=>{
    input.value = '';
    settings.forEach(({center,width},i)=>{
      const place = post.placements[i];
      center.checked = place.center;
      width.value = place.width === 'auto' ? '' : place.width;
    });
    parse();
    input.focus();
  });
  const actions = el('div','','row');
  actions.append(apply,reset);
  panel.append(el('h3','2. Velog 이미지 주소 일괄 연결'),
    el('p','이미지 Markdown 또는 주소만 한 줄에 하나씩 붙여 넣으세요. 입력 순서대로 연결하며 원격 파일은 열지 않습니다.'),
    input,el('small','너비 예시 · 500, 500px, 60% 또는 빈칸(자동). 주소와 배치 조정은 이 화면에서만 유지됩니다.'),
    list,status,actions);
  parse();
  return panel;
}
