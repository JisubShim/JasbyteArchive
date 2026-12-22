export function byId<T extends HTMLElement = HTMLElement>(id: string) {
  return document.getElementById(id) as T;
}

export function el<K extends keyof HTMLElementTagNameMap>(tag: K, text = '', className = '') {
  const node = document.createElement(tag);
  node.textContent = text;
  node.className = className;
  return node;
}

export function link(text: string, href: string, className = '') {
  const a = el('a', text, className);
  a.href = href;
  return a;
}

export function button(text: string, click: () => void, className = '') {
  const b = el('button', text, className);
  b.type = 'button';
  b.onclick = click;
  return b;
}

export class RequestError extends Error {
  constructor(public status: number, public code: string, message: string) { super(message); }
}

async function fetchLocal(path:string, options:RequestInit) {
  try {
    return await fetch(path,options);
  } catch (error) {
    if (options.signal?.reason?.name !== 'AbortError')
      window.dispatchEvent(new Event('archive-connection-lost'));
    throw error;
  }
}

let session: Promise<string> | undefined;
let instance = '';
let switched = false;
function instanceChanged():never {
  switched=true;
  window.dispatchEvent(new Event('archive-instance-changed'));
  throw new RequestError(409,'INSTANCE_CHANGED','서버가 바뀌었어요. 입력을 따로 보관한 뒤 새로고침하세요.');
}

export async function checkInstance() {
  await instanceKey();
  if (switched) return instanceChanged();
  session=startSession().catch(error=>{session=undefined;throw error;});
  await session;
  return instance;
}
window.addEventListener('pageshow', event => {
  if (event.persisted) session = undefined;
});
export async function instanceKey() {
  await (session ??= startSession().catch(error=>{session = undefined; throw error;}));
  return instance;
}
async function startSession() {
  const response = await fetchLocal('/api/v1/session', { cache: 'no-store', signal: AbortSignal.timeout(8000) });
  if (!response.ok) throw new Error('세션 연결 실패');
  const { csrf_token, instance_id } = await response.json();
  if (switched || (instance && instance!==instance_id)) return instanceChanged();
  instance = typeof instance_id === 'string' ? instance_id : '';
  if (!csrf_token) throw new Error('세션 확인 실패');
  return String(csrf_token);
}

export async function request(path: string, options: RequestInit = {}) {
  const token = await (session ??= startSession().catch(error => {
    session = undefined;
    throw error;
  }));
  if (switched) return instanceChanged();
  const headers = new Headers(options.headers);
  if (options.method && options.method !== 'GET') headers.set('X-CSRF-Token', token);
  if (options.body && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json');
  const response = await fetchLocal('/api/v1' + path, {
    signal: AbortSignal.timeout(30000), ...options, headers, cache: 'no-store', redirect: 'error',
  });
  if (switched) return instanceChanged();
  if (response.ok) return response;
  if (response.status === 403) session = undefined;
  const { error } = await response.json();
  if (error.code==='INSTANCE_CHANGED') return instanceChanged();
  throw new RequestError(response.status, error.code, error.message);
}

export async function api<T>(path: string, options?: RequestInit): Promise<T> {
  return (await request(path, options)).json();
}

export function failure(root: HTMLElement, error: unknown, retry?: () => void) {
  const message = error instanceof RequestError
    ? error.status === 403 ? '세션이 만료됐습니다. 다시 시도하면 세션을 새로 확인합니다.'
      : error.code === 'STORAGE_UNAVAILABLE' ? '데이터 폴더 설정과 접근 권한을 확인하세요. (ARCHIVE_DATA_DIR)'
      : error.message
    : '서버 응답을 확인할 수 없습니다. 변경 중이었다면 다른 탭에서 저장 여부를 먼저 확인하세요.';
  root.replaceChildren(el('p', message, 'error'));
  if (error instanceof RequestError && error.code === 'INDEX_DIRTY') root.append(reindexLink());
  if (retry) root.append(button('다시 시도', retry));
}

export async function load(root: HTMLElement, render: (root: HTMLElement) => Promise<void>) {
  root.textContent = '불러오는 중…';
  try { await render(root); }
  catch (error) { failure(root, error, () => load(root, render)); }
}

export function reindexLink() {
  const a = link('설정에서 재색인 ↗', '/settings/#index', 'btn');
  a.target = '_blank';
  a.rel = 'noopener';
  return a;
}
