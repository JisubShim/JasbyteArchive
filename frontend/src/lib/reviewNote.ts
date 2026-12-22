import { api, button, el, failure, link, RequestError } from './api';
import { detail, type Note, type Fields } from './notes';

function fields(note:Note):Fields {
  const { title, category, tags, type, status, ai_policy, related_ids, body }=note;
  return {title,category,tags,type,status,ai_policy,related_ids,body};
}

// Re-open the current history entry to refresh all consumers of the document ETag.
function refresh(note:Note, confirmed:boolean) {
  history.replaceState({...history.state, review:{id:note.id,revision:note.revision,confirmed}},'');
  location.reload();
}

export function bindReview(current:Awaited<ReturnType<typeof detail>>, actions:HTMLElement,
    notice:HTMLElement, fromInbox:boolean) {
  const {note,etag}=current;
  const marker=history.state?.review;
  if (marker) {
    const state={...history.state};
    delete state.review;
    history.replaceState(state,'');
    if (marker.id===note.id && marker.revision===note.revision && note.status==='reviewed') {
      notice.textContent=marker.confirmed ? '현재 검토 완료 상태를 확인했어요.' : '정리를 마쳤어요.';
      if (!fromInbox) notice.append(' ',link('미정리 보기','/notes/?status=inbox','textlink'));
      notice.tabIndex=-1;
      notice.focus({preventScroll:true});
    } else notice.textContent='기록이 바뀌었습니다. 최신 상태를 확인하세요.';
  }
  if (note.status!=='inbox') return;

  const intended={...fields(note),status:'reviewed'};
  const complete=button('정리 완료',async()=>{
    if (actions.inert || complete.disabled ||
        !confirm('검토 완료로 바꾸고 미정리에서 뺍니다. 해결 여부와 공개 상태는 바뀌지 않습니다.')) return;
    actions.inert=true;
    complete.disabled=true;
    notice.textContent='정리하는 중…';
    try {
      const updated=await api<Note>('/documents/'+note.id,{
        method:'PUT',headers:{'If-Match':etag},body:JSON.stringify(intended),
      });
      refresh(updated,false);
    } catch (error) {
      if (!(error instanceof RequestError)) {
        await verify();
        return;
      }
      actions.inert=false;
      failure(notice,error);
      if (error.status===404 || error.status===409) latest();
      else complete.disabled=false;
    }
  });
  actions.append(complete);

  function latest() {
    notice.append(link('최신 원본 확인','/notes/view/?id='+note.id,'textlink'));
  }

  async function verify() {
    actions.inert=true;
    notice.textContent='정리 결과를 확인하는 중…';
    try {
      const fresh=await detail(note.id);
      if (JSON.stringify(fields(fresh.note))===JSON.stringify(intended)) {
        refresh(fresh.note,true);
        return;
      }
      if (fresh.etag===etag) {
        notice.textContent='이전 버전이 유지되고 있어요. 정리 완료를 다시 선택할 수 있습니다.';
        complete.disabled=false;
      } else {
        notice.replaceChildren(el('p','원본이 바뀌어 정리 결과를 확인할 수 없습니다.','error'));
        latest();
      }
    } catch (error) {
      failure(notice,error,()=>void verify());
      notice.prepend(el('p','정리 결과를 확인하지 못했습니다. 다시 시도하면 원본만 조회합니다.'));
    } finally { actions.inert=false; }
  }
}
