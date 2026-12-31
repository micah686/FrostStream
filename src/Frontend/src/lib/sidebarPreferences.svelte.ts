import { moveEntry, normalizeSidebar, readSidebar, sidebarKey, type Group } from '#lib/sidebar.js';

export const sidebarState = $state({ layout: normalizeSidebar() });
let activeSubject: string | undefined;

export function loadSidebar(subject: string) {
  if (activeSubject === subject) return;
  activeSubject = subject;
  sidebarState.layout = readSidebar(subject);
}

function saveSidebar() {
  try { localStorage.setItem(sidebarKey(activeSubject ?? ''), JSON.stringify(sidebarState.layout)); }
  catch { /* The changes still apply for the current page session. */ }
}

export function toggleSidebarGroup(group: string) {
  const layout = sidebarState.layout;
  layout.collapsed = layout.collapsed.includes(group)
    ? layout.collapsed.filter((name) => name !== group) : [...layout.collapsed, group];
  saveSidebar();
}

export function moveSidebarEntry(url: string, group: Group, index: number) {
  moveEntry(sidebarState.layout, url, group, index);
  saveSidebar();
}

export function resetSidebar() {
  sidebarState.layout = normalizeSidebar();
  saveSidebar();
}
