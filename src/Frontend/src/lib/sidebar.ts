export const defaults = {
  Home: ['/'],
  'Personal library': ['/library', '/library/creators', '/library?tab=Playlists', '/library/organize',
    '/watch-later', '/bookmarks', '/queue', '/library?tab=History', '/insights', '/library?tab=Liked'],
  Discovery: ['/library/inbox', '/library/shorts', '/library/recommended'],
  Downloads: ['/download', '/jobs', '/creators'],
  Administration: ['/household', '/settings'],
  More: []
} satisfies Record<string, string[]>;

export type Group = keyof typeof defaults;
export const groups = Object.keys(defaults) as Group[];
export type Sidebar = { order: Record<Group, string[]>; collapsed: string[] };
export const sidebarKey = (subject: string) => 'froststream:sidebar:' + subject;

// Only match built-in routes. Append newly introduced destinations to their default group.
export function normalizeSidebar(saved?: Partial<Sidebar>): Sidebar {
  const remaining = new Set(Object.values(defaults).flat());
  const order = {} as Sidebar['order'];
  for (const group of groups) {
    const entries = saved?.order?.[group];
    order[group] = Array.isArray(entries) ? entries.filter(url => remaining.delete(url)) : [];
  }
  for (const group of groups) order[group].push(...defaults[group].filter(url => remaining.has(url)));
  const collapsed = Array.isArray(saved?.collapsed)
    ? [...groups, 'Favorites'].filter(name => name !== 'Home' && saved.collapsed!.includes(name))
    : ['More'];
  return { order, collapsed };
}

export function readSidebar(subject: string) {
  try { return normalizeSidebar(JSON.parse(localStorage.getItem(sidebarKey(subject)) ?? '{}')); }
  catch { return normalizeSidebar(); }
}

export function moveEntry(sidebar: Sidebar, url: string, group: Group, index: number) {
  const source = groups.find(name => sidebar.order[name].includes(url));
  if (!source) return;
  const list = sidebar.order[source];
  list.splice(list.indexOf(url), 1);
  sidebar.order[group].splice(index, 0, url);
}

export function originalGroup(url: string) {
  return groups.find(group => (defaults[group] as string[]).includes(url)) ?? 'Personal library';
}

export const sidebarLabels: Record<string, string> = {
  '/': 'Home',
  '/library': 'Library',
  '/library/creators': 'Channels',
  '/library?tab=Playlists': 'Playlists',
  '/library/organize': 'Personal library',
  '/library/inbox': 'Inbox',
  '/library/shorts': 'Shorts',
  '/library/recommended': 'Recommended',
  '/watch-later': 'Watch Later',
  '/bookmarks': 'Bookmarks',
  '/queue': 'Queue',
  '/library?tab=History': 'History',
  '/insights': 'Viewing insights',
  '/library?tab=Liked': 'Liked',
  '/download': 'Download',
  '/jobs': 'Jobs',
  '/creators': 'Creators',
  '/household': 'Sharing & household',
  '/settings': 'Settings',
};
