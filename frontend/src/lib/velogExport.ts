import { api, button, el, failure, link, request, RequestError } from './api';
import { match } from './blog';
import type { Output } from './draftReview';

interface Exported {
  export_id:string; publication_id:string; output?:Output; expires_at:string;
}

function download(blob:Blob, filename:string) {
  const href = URL.createObjectURL(blob);
  const anchor = link(filename,href);
  anchor.download = filename;
  anchor.click();
  setTimeout(()=>URL.revokeObjectURL(href),30000);
}

function showCopy(root:HTMLElement, path:string, done:Exported) {
  const post = done.output;
  root.replaceChildren(el('h3','내보내기 준비됨 · 직접 게시 필요'));
  if (!post) {
    root.append(el('p','이미 저장된 준비본입니다. 파일을 다시 받으려면 새로 내보내세요.'));
    return;
  }
  root.append(el('p','Velog에 직접 붙여 넣고 공개 범위와 최종 화면을 확인하세요. 복사한 내용과 파일은 앱에서 회수할 수 없습니다.'));
  const status = el('p','','muted');
  for (const [name,value] of [['제목',post.title],['태그',post.tags.join(', ')],['본문',post.body]]) {
    if (!value) continue;
    const field = el('textarea');
    field.setAttribute('aria-label','내보낼 ' + name);
    field.readOnly = true;
    field.rows = name === '본문' ? 8 : 1;
    field.value = value;
    const row = el('div','','row');
    row.append(button(name + ' 복사',async ()=>{
      try {
        await navigator.clipboard.writeText(value);
        status.textContent = name + ' 복사 완료';
      } catch {
        field.focus();
        field.select();
        status.textContent = '복사 권한이 없습니다. 선택한 내용을 Ctrl+C로 복사하세요.';
      }
    }));
    if (name === '본문') row.append(button('Markdown 저장',()=>
      download(new Blob([value],{type:'text/markdown;charset=utf-8',endings:'native'}),'post.md')));
    root.append(row,field);
  }
  root.append(status);
  if (post.images.length) root.append(el('p','표식 위치에 이미지를 올리고 설명을 반영한 뒤 표식을 지우세요. 이미지 저장은 ' +
    new Date(done.expires_at).toLocaleTimeString('ko-KR') + '까지 가능합니다.'));
  for (const item of post.images) {
    const row = el('div','','asset-row');
    const name = 'image-' + String(item.number).padStart(2,'0') + '.png';
    const save = button('이미지 저장',async ()=>{
      save.disabled = true;
      try {
        const response = await request(path + '/exports/' + done.export_id + '/images/' + item.number);
        const blob = await response.blob();
        if (root.contains(save)) download(blob,name);
      } catch (e) { failure(status,e); }
      finally { save.disabled = false; }
    });
    row.append(el('strong',name),el('span',item.alt + ' · ' + item.uses.length + '회'),save);
    root.append(row);
  }
  root.append(link('게시 결과 기록','/blog/?publication=' + done.publication_id,'btn'));
}

export async function approveExport(root:HTMLElement, path:string, revision:string, prepareId:string,
  valid:()=>boolean, restart:()=>void) {
  const body = JSON.stringify({prepare_id:prepareId,request_id:crypto.randomUUID(),
    rights_checked:true,sensitive_checked:true});
  async function send() {
    if (!valid()) return;
    root.textContent = '준비본을 저장하는 중…';
    try {
      const done = await api<Exported>(path + '/export',{method:'POST',headers:match(revision),body});
      if (valid()) showCopy(root,path,done);
    } catch (e) {
      if (valid()) failure(root,e,e instanceof RequestError ? restart : send);
    }
  }
  await send();
}
