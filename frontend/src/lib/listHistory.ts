import { categories, states, types } from './notes';

export interface Position {
  id: string;
  index: number;
  top: number;
}

interface Visit {
  key: string;
  instance:string;
  time: number;
  filters: { q:string; tag:string; category:string; type:string; status:string; sort:string; folder:string; favorite:string; include_descendants:string };
  page: number;
  position?: Position;
}

const storageKey = 'archive.listVisits';
const lifetime = 30 * 60 * 1000;

function valid(visit: Visit, now: number) {
  if (!visit?.filters || typeof visit.key !== 'string' ||
      !Number.isSafeInteger(visit.page) || visit.page < 1 || visit.page > 2147483647 ||
      !Number.isFinite(visit.time) || visit.time > now || now - visit.time >= lifetime) return false;
  const { q, tag, category, type, status, sort } = visit.filters;
  const {folder,favorite,include_descendants} = visit.filters;
  if (typeof folder !== 'string' || (folder && folder !== 'none' && !/^[0-9a-f-]{36}$/.test(folder)) ||
      !['','true'].includes(favorite) || !['','true'].includes(include_descendants) ||
      (include_descendants && (!folder || folder==='none'))) return false;
  const row = visit.position;
  return typeof q === 'string' && [...q].length <= 200 &&
    typeof tag === 'string' && [...tag].length <= 40 &&
    (category === '' || categories.includes(category)) &&
    (type === '' || types.includes(type)) &&
    (status === '' || Object.keys(states).includes(status)) &&
    (sort === 'title' || sort === 'updated_at') &&
    (row === undefined || (typeof row?.id === 'string' && Number.isInteger(row.index) &&
      row.index >= 0 && row.index < 100 && Number.isFinite(row.top)));
}

export function lastInboxVisit(id:string,instance:string) {
  if (!instance) return false;
  try {
    const visits=JSON.parse(sessionStorage.getItem(storageKey) ?? '[]');
    const visit:Visit|undefined=Array.isArray(visits) ? visits[0] : undefined;
    return !!visit && visit.instance===instance && valid(visit,Date.now()) &&
      visit.position?.id===id && visit.filters.status==='inbox';
  } catch { return false; }
}

// Keep only a random lookup key in browser history. Storage can be unavailable in private tabs.
export function listHistory(instance:string) {
  const key: string = history.state?.listKey ?? crypto.randomUUID();
  history.replaceState({ ...history.state, listKey:key }, '');
  history.scrollRestoration = 'manual';

  function update(change?: Omit<Visit, 'key' | 'time' | 'instance'> | null) {
    const now = Date.now();
    try {
      let stored: unknown;
      try {
        stored = JSON.parse(sessionStorage.getItem(storageKey) ?? '[]');
      } catch (error) {
        if (!(error instanceof SyntaxError)) throw error;
        stored = [];
      }
      const visits: Visit[] = Array.isArray(stored) ? stored.filter(v => valid(v, now) && instance && v.instance === instance) : [];
      const recent = change === undefined ? visits : visits.filter(v => v.key !== key);
      if (change) recent.unshift({ key, instance, time:now, ...change });
      const kept = recent.slice(0, 10);
      if (kept.length) sessionStorage.setItem(storageKey, JSON.stringify(kept));
      else sessionStorage.removeItem(storageKey);
      return kept.find(v => v.key === key);
    } catch {
      // Never fall back to a page URL or persistent storage.
      return undefined;
    }
  }

  return {
    read: () => update(),
    save: (visit: Omit<Visit, 'key' | 'time' | 'instance'>) => update(visit),
    clear: () => update(null),
  };
}

export function restoreRow(root: HTMLElement, position: Position) {
  const links = root.querySelectorAll<HTMLAnchorElement>('.note-link');
  const target = Array.from(links).find(link => link.dataset.id === position.id)
    ?? links[Math.min(position.index, links.length - 1)] ?? root;
  if (target===root) root.tabIndex=-1;
  target.focus({ preventScroll:true });
  const top = Math.max(0, Math.min(position.top, window.innerHeight - target.offsetHeight));
  window.scrollBy(0, target.getBoundingClientRect().top - top);
}
