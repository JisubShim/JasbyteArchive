import { button, el, link } from './api';

export function bindOutline(layout: HTMLElement, content: HTMLElement) {
  const headings = Array.from(content.querySelectorAll<HTMLElement>('[id^="section-"]'));
  if (!headings.length) return;

  const outline = el('div', '', 'outline');
  outline.setAttribute('role', 'navigation');
  outline.setAttribute('aria-label', '목차');
  const list = el('div');
  list.id = 'sections';
  const toggle = button('목차 ' + headings.length + '개', () => {
    toggle.setAttribute('aria-expanded', String(toggle.getAttribute('aria-expanded') !== 'true'));
  });
  toggle.setAttribute('aria-controls', list.id);
  toggle.setAttribute('aria-expanded', 'false');
  const level = (heading: HTMLElement) => Number(heading.tagName[1]);
  const firstLevel = headings.reduce((depth, h) => Math.min(depth, level(h)), 6);
  let clickedHash = '';
  const links = headings.map(heading => {
    heading.tabIndex = -1;
    const item = link(heading.textContent || '제목', '#' + heading.id);
    item.style.paddingInlineStart = (10 + 12 * (level(heading) - firstLevel)) + 'px';
    item.onclick = event => {
      if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
      toggle.setAttribute('aria-expanded', 'false');
      clickedHash = item.hash === location.hash ? '' : item.hash;
      heading.focus({ preventScroll:true });
    };
    list.append(item);
    return item;
  });
  outline.append(toggle, el('strong', '목차'), list);
  layout.prepend(outline);

  let current: HTMLAnchorElement | undefined;
  let width = layout.clientWidth;
  function update() {
    pending = false;
    const focus = document.activeElement;
    if (width !== layout.clientWidth) {
      width = layout.clientWidth;
      // Realign the selected heading only if the reader has not scrolled away.
      if (focus && current?.hash === location.hash && current.hash === '#' + focus.id) {
        focus.scrollIntoView();
      }
    }
    // Find the last heading above the reading line without measuring the entire article.
    let low = 0;
    let high = headings.length;
    while (low < high) {
      const mid = Math.floor((low + high) / 2);
      if (headings[mid].getBoundingClientRect().top <= 32) low = mid + 1;
      else high = mid;
    }
    const atEnd = scrollY + innerHeight >= document.documentElement.scrollHeight - 1;
    const selected = focus instanceof HTMLElement && focus.getBoundingClientRect().top >= 0
      ? headings.indexOf(focus) : -1;
    const next = atEnd && (scrollY > 0 || selected >= 0)
      ? links[selected] ?? links.at(-1) : links[low - 1];
    if (next === current) return;
    current?.removeAttribute('aria-current');
    current = next;
    if (!next) return;
    next.setAttribute('aria-current', 'location');
    if (list.scrollHeight > list.clientHeight && !list.contains(document.activeElement)) {
      const item = next.getBoundingClientRect();
      const box = list.getBoundingClientRect();
      if (item.top < box.top) list.scrollTop += item.top - box.top;
      if (item.bottom > box.bottom) list.scrollTop += item.bottom - box.bottom;
    }
  }

  let pending = false;
  function schedule() {
    if (!pending) requestAnimationFrame(update);
    pending = true;
  }
  function followHash() {
    const heading = headings.find(h => '#' + h.id === location.hash);
    // A link already scrolls natively. A late hashchange must not undo a newer scroll.
    const clicked = clickedHash === location.hash;
    clickedHash = '';
    if (heading) {
      if (!clicked) {
        heading.focus({ preventScroll:true });
        heading.scrollIntoView();
      }
      // Record this navigation before a resize or a queued scroll frame can overtake it.
      update();
    } else schedule();
  }
  window.addEventListener('hashchange', followHash);
  window.addEventListener('scroll', schedule, { passive:true });
  new ResizeObserver(schedule).observe(layout);
  followHash();
}
