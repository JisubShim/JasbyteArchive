import { button, el, link, request } from './api';

export const categories = ['Inbox','Computer Science','Programming','Game Development','Game Design','Projects','Reading Notes','Ideas'];
export const types = ['knowledge','troubleshooting','devlog','design','decision','idea','reading'];
export const states: Record<string, string> = { inbox:'미정리', draft:'초안', reviewed:'검토 완료', archived:'보관' };
export interface Fields {
  title: string; body: string; status: string; type: string; category: string;
  tags: string[]; ai_policy: string; related_ids: string[];
}
export interface Summary extends Omit<Fields,'body'> {
  id: string; updated_at: string; excerpt?: string;
}
export interface Note extends Summary {
  body: string;
  related_documents: {id: string; state: string; title?: string}[];
  index_state: string;
}

export function noteLink(id: string, title: string) {
  return link(title, '/notes/view/?id=' + encodeURIComponent(id), 'note-link');
}

export async function detail(id: string) {
  const response = await request('/documents/' + encodeURIComponent(id));
  const etag = response.headers.get('ETag');
  if (!etag) throw new Error('문서 버전을 확인할 수 없습니다.');
  const note: Note = await response.json();
  return {note, etag};
}

export function meta(note: Summary, selectTag?: (tag:string) => void) {
  const box = el('div', '', 'row muted');
  box.append(el('span', states[note.status], 'badge'), note.category,
    ...note.tags.map(tag => selectTag
      ? button('#' + tag, () => selectTag(tag), 'tag-filter')
      : el('span', '#' + tag)),
    el('time', new Date(note.updated_at).toLocaleDateString('ko-KR')));
  return box;
}
