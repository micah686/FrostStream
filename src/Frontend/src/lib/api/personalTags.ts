import { getJson, sendEmpty, sendJson } from './http.js';

export interface PersonalTag {
  id: string;
  name: string;
  color: string;
}

export interface TagRule {
  id: string;
  tagId: string;
  field: string;
  pattern: string;
}

export interface AppliedTag extends PersonalTag {
  manual: boolean;
  inherited: boolean;
  automatic: boolean;
}

export type TagTarget = 'videos' | 'channels';

const root = '/api/profile/tags';
export const listTags = () => getJson<{ tags: PersonalTag[]; rules: TagRule[] }>(root);
export const appliedTags = (target: TagTarget, id: string | number) =>
  getJson<{ applied: AppliedTag[] }>(`${root}/${target}/${id}`);
export const saveTag = (tag: Omit<PersonalTag, 'id'> & { id?: string }, target?: TagTarget, ids: (string | number)[] = []) =>
  sendJson<{ tag: PersonalTag }>(root, 'POST', { ...tag, ...(target && { [target]: ids }) });
export const deleteTag = (id: string) => sendEmpty(`${root}/${id}`, 'DELETE');
export const saveRule = (rule: Omit<TagRule, 'id'> & { id?: string }) =>
  sendJson(`${root}/rules`, 'POST', rule);
export const deleteRule = (id: string) => sendEmpty(`${root}/rules/${id}`, 'DELETE');
export const assignTag = (tagId: string, target: TagTarget, ids: (string | number)[], add: boolean) =>
  sendJson(`${root}/assignments`, 'POST', { tagId, [target]: ids, add });

export const ruleFields = [
  { value: 'title', label: 'Title' },
  { value: 'description', label: 'Description' },
  { value: 'creator', label: 'Creator name' },
  { value: 'handle', label: 'Creator handle' },
  { value: 'platform', label: 'Platform' }
];
