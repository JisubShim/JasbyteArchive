import { api, button, byId, el, failure } from './api';
import { match, type Draft } from './blog';
import { markdown } from './markdown';

import { approveExport } from './velogExport';
import type { Placement } from './velogMapping';

export interface Output {
  title:string; body:string; tags:string[];
  links:{host:string;url:string}[];
  images:{number:number;alt:string;uses:string[]}[];
  placements:Placement[];
}
interface Preview {
  public?:Output; issues:{location:string;reason:string}[];
  prepare_id?:string; review_id?:string; expires_at?:string; image_ids:string[];
}

export function bindReview(path:string, current:()=>Draft, blocked:()=>boolean) {
  const panel = byId('review');
  const result = byId('review-result');
  const start = byId<HTMLButtonElement>('open-review');
  const dialog = byId<HTMLDialogElement>('zoom');
  dialog.querySelector('button')!.onclick = () => dialog.close();
  function zoom(node:HTMLElement) {
    dialog.querySelector('div')!.replaceChildren(node.cloneNode(true));
    dialog.showModal();
  }
  let generation = 0;
  function invalidate() {
    ++generation;
    panel.hidden = true;
    result.replaceChildren();
    dialog.close();
    dialog.querySelector('div')!.replaceChildren();
  }

  function render(preview:Preview, output:Output) {
    const image = (number:number) => {
      const id = preview.image_ids[number - 1];
      return id ? '/api/v1' + path + '/images/' + id : undefined;
    };
    const article = el('article','','stack');
    article.append(el('h2',output.title,'review-title'));
    const meta = el('div','','row');
    for (const tag of output.tags) meta.append(el('span','#' + tag,'badge'));
    if (meta.childElementCount) article.append(meta);
    const body = el('div','','markdown');
    markdown(body,output.body,{
      inertLinks:true,
      imageUrl:href => /^image-\d+$/.test(href) ? image(Number(href.slice(6))) : undefined,
      codeBlock:pre => {
        const box = el('div','','stack');
        box.append(pre,button('코드 확대',()=>zoom(pre)));
        return box;
      },
    });
    article.append(body);
    result.append(article);
    const thumbnails:HTMLImageElement[] = [];
    if (output.images.length) result.append(el('h3','선택한 이미지'));
    for (const item of output.images) {
      const row = el('div','','asset-row');
      const img = el('img');
      img.src = image(item.number)!;
      img.alt = item.alt;
      thumbnails.push(img);
      row.append(img,el('strong','이미지 ' + item.number),el('span',item.alt),
        el('small',item.uses.join(' · ')),button('이미지 확대',()=>zoom(img)));
      result.append(row);
    }
    if (output.links.length) result.append(el('h3','외부 링크 · 직접 확인 필요'));
    for (const link of output.links) {
      const line = el('div');
      line.append(el('strong',link.host), el('p',link.url));
      result.append(line);
    }
    return thumbnails;
  }

  function consent(label:string) {
    const item = el('label','','row');
    const checkbox = el('input');
    checkbox.type = 'checkbox';
    item.append(checkbox,label);
    result.append(item);
    return checkbox;
  }

  async function preview(exporting = false) {
    invalidate();
    const ticket = generation;
    const draft = current();
    const headers = match(draft.revision);
    panel.hidden = false;
    result.textContent = '저장본 확인 중…';
    panel.focus({preventScroll:true});
    panel.scrollIntoView();
    if (blocked()) { result.textContent = '원고와 이미지를 저장한 다음 다시 검토하세요.'; return; }
    try {
      const response = await api<Preview>(path + (exporting ? '/prepare' : '/preview'),{
        method:'POST',headers,body:JSON.stringify(exporting ? {} : {channel:'velog'}),
      });
      if (ticket !== generation) return;
      result.replaceChildren();
      if (!response.public || !(exporting ? response.prepare_id : response.review_id) || !response.expires_at) {
        result.append(el('h3','수정 후 다시 검토하세요.'));
        for (const issue of response.issues) result.append(el('p',issue.location + ' · ' + issue.reason,'error'));
        return;
      }
      const thumbnails = render(response,response.public);
      if (exporting) {
        result.append(el('h3','옮길 Markdown'),el('pre',response.public.body,'post-text'));
      }
      result.append(el('small','검토 유효 시간 · ' + new Date(response.expires_at).toLocaleTimeString('ko-KR') + '까지'));
      const rights = consent('코드와 이미지의 공개 권한을 확인했습니다.');
      const sensitive = consent('민감 정보, 화면 속 내용과 링크 목적지를 직접 확인했습니다.');
      const finish = button(exporting ? '사본 만들기' : '검토 완료',async () => {
        if (blocked() || ticket !== generation) return;
        finish.disabled = rights.disabled = sensitive.disabled = true;
        if (exporting) {
          await approveExport(result,path,draft.revision,response.prepare_id!,thumbnails,
            ()=>ticket === generation && !blocked(),()=>preview(true));
          if (ticket === generation) panel.scrollIntoView();
          return;
        }
        try {
          const done = await api<{revision:string}>(path + '/review',{
            method:'POST',headers,body:JSON.stringify({channel:'velog',review_id:response.review_id,
              rights_checked:rights.checked,sensitive_checked:sensitive.checked}),
          });
          if (ticket === generation) {
            result.replaceChildren(el('h3','Velog 검토 완료 · 비공개'),
              el('p','확인한 원고 버전 ' + done.revision.slice(0,12) + ' · 외부로 전송한 내용이 없습니다.'));
            panel.scrollIntoView();
          }
        } catch (e) {
          if (ticket === generation) failure(result,e,()=>preview(exporting));
        }
      },'primary');
      finish.disabled = true;
      rights.onchange = sensitive.onchange = () => { finish.disabled = !rights.checked || !sensitive.checked; };
      result.append(finish);
    } catch (e) { if (ticket === generation) failure(result,e,()=>preview(exporting)); }
  }
  byId('edit-again').onclick = () => { invalidate(); start.focus(); };
  start.disabled = false;
  start.onclick = () => preview();
  const prepare = byId<HTMLButtonElement>('open-export');
  prepare.disabled = false;
  prepare.onclick = () => preview(true);
  window.addEventListener('pagehide',invalidate);
  return invalidate;
}
