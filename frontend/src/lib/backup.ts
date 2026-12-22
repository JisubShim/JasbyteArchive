import { getTree } from './organization';
import { api, button, byId, el, failure, RequestError } from './api';

interface State {
  index_state: string;
  count?: number;
  issues: { code: string; id?: string; filename: string }[];
  missing_revision?: string;
  missing_images?: { image_id: string; sources: { note_id: string; in_trash: boolean }[] }[];
}

interface Snapshot {
  id: string;
  created_at: string;
  documents: number;
  trash: number;
  needs_review: boolean;
  organization_present?:boolean;
  review_counts?: { missing_notes: number; missing_images: number; document_issues: number };
}

const reasons: Record<string, string> = {
  DUPLICATE_ID: '중복 ID', INVALID_DOCUMENT: '문서 형식 오류', TRASH_ID_MISMATCH: '휴지통 ID 불일치',
};

export function initBackup() {
  const state = byId('state');
  const report = byId('report');
  async function describe() {
    const target = byId('organization-status');
    try {
      const tree = await getTree();
      target.textContent = tree.present?'정리 정보 정상 · 전체 백업에 폴더·즐겨찾기·문서 관계를 포함합니다.'
        :'정리 기능 사용 전 · 아직 백업할 폴더·즐겨찾기·문서 관계가 없습니다.';
    } catch { target.textContent = '정리 정보 확인 불가 · 손상 파일을 지우지 말고 아래 복원 안내를 확인하세요.'; }
  }
  void describe();
  window.addEventListener('organization-updated',describe);
  const rebuild = byId<HTMLButtonElement>('rebuild');
  const backup = byId<HTMLButtonElement>('backup');

  function busy(value: boolean) {
    backup.disabled = rebuild.disabled = value;
    state.querySelectorAll('button').forEach(b => b.disabled = value);
  }

  function render(data: State, label: string) {
    if (data.index_state === 'dirty') {
      state.textContent = '색인이 최신 상태가 아닙니다. 재색인을 실행하세요.';
      return;
    }
    state.textContent = label + ' · 문서 ' + data.count + '개';
    if (!data.missing_revision || !data.missing_images) {
      state.append(el('p', '이 서버는 누락 검사를 지원하지 않습니다. 실행기 업데이트 후 다시 확인하세요.', 'error'));
    }
    const missing = data.issues.filter(i => i.code === 'MISSING');
    const invalid = data.issues.filter(i => i.code !== 'MISSING');
    if (invalid.length) {
      state.append(el('p', '문서 오류를 해결하고 재색인한 뒤 누락을 확인하세요.', 'error'));
      for (const issue of invalid)
        state.append(el('p', issue.filename + ' · ' + (reasons[issue.code] ?? issue.code)));
    }
    if (missing.length) {
      state.append(el('strong', '누락된 노트 ' + missing.length + '개', 'error'),
        el('p', '파일을 되돌린 뒤 재색인하세요. 직접 삭제한 기록만 한 건씩 확인하세요.'));
      const list = el('ul');
      for (const issue of missing) {
        const id = issue.id;
        const revision = data.missing_revision;
        const item = el('li', id || issue.filename);
        if (!invalid.length && id && revision) {
          item.append(button('삭제 확인', () => {
            if (window.confirm(id + '\n직접 삭제한 노트인가요? 확인하면 이 누락을 더 이상 알리지 않습니다. 파일은 변경하지 않습니다.'))
              void inspect({ id, revision });
          }));
        }
        list.append(item);
      }
      state.append(list);
    }
    if (data.missing_images?.length) {
      state.append(el('strong', '누락된 PNG ' + data.missing_images.length + '개', 'error'),
        el('p', '이미지를 되돌리거나 본문을 수정한 뒤 재색인하세요. 휴지통의 문서는 먼저 복구하세요.'));
      for (const image of data.missing_images) {
        const list = el('ul');
        for (const source of image.sources)
          list.append(el('li', (source.in_trash ? '휴지통' : '문서') + ' · ' + source.note_id));
        state.append(el('code', image.image_id + '.png'), list);
      }
    }
  }

  async function inspect(action?: 'rebuild' | { id: string; revision: string }) {
    busy(true);
    state.textContent = action ? '원본 확인 중…' : '상태 확인 중…';
    try {
      if (action && action !== 'rebuild') {
        const data = await api<State>('/index/missing/' + encodeURIComponent(action.id) + '/acknowledge',
          { method: 'POST', headers: { 'If-Match': '"' + action.revision + '"' } });
        render(data, '누락 확인 반영');
      } else {
        const data = await api<State>(action ? '/index/rebuild' : '/index/status', action ? { method: 'POST' } : {});
        render(data, action ? '재색인 완료' : '마지막 검사 결과');
      }
    } catch (error) {
      failure(state, error, () => inspect('rebuild'));
    } finally { busy(false); }
  }

  backup.onclick = async () => {
    busy(true);
    report.textContent = '원본을 검사하고 백업을 만드는 중…';
    try {
      const data = await api<Snapshot>('/backups', { method: 'POST' });
      if (!data.review_counts || typeof data.organization_present !== 'boolean') {
        const reason = !data.review_counts ? '누락 검사 결과 없음' : '정리 정보 포함 여부 확인 불가';
        report.replaceChildren(el('strong', reason+' · 최신 실행기에서 다시 백업하세요.', 'error'),
          el('p', '백업 ID ' + data.id));
        return;
      }
      report.replaceChildren(
        el('strong', data.needs_review ? '검토 필요 · 복원 불가' : '백업 생성됨 · 새 폴더에 복원해 확인하세요.'),
        el('p', '백업 ID ' + data.id),
        el('p',data.organization_present?'폴더·즐겨찾기·문서 관계 포함':'정리 정보 미사용'),
        el('p', new Date(data.created_at).toLocaleString('ko-KR') +
          ' · 문서 ' + data.documents + '개 · 휴지통 ' + data.trash + '개'),
      );
      if (data.needs_review) {
        const counts = data.review_counts;
        report.append(el('p', '노트 누락 ' + counts.missing_notes + '개 · PNG 누락 ' + counts.missing_images +
          '개 · 문서 오류 ' + counts.document_issues + '건', 'error'),
        el('p', '위 검사 결과를 확인하고 원인을 해결한 뒤 새 백업을 만드세요.'));
      }
      await inspect();
    } catch (error) {
      failure(report, error);
      if (error instanceof RequestError && ['PUBLICATION_CORRUPT','ORGANIZATION_UNAVAILABLE'].includes(error.code)) {
        report.prepend(el('strong', '전체 백업 실패'));
        byId<HTMLDetailsElement>('rescue').open = true;
      }
    } finally { busy(false); }
  };
  rebuild.onclick = () => inspect('rebuild');
  void inspect();
}
