import { api } from "./api.js";

export const GROUP_PREFIX = "group:";
export const isGroupKey = key => key.startsWith(GROUP_PREFIX);
export const groupName = key => key.slice(GROUP_PREFIX.length);
export const groupKey = name => GROUP_PREFIX + name;

export async function fetchGroups(token) {
  const res = await api("/api/groups", { token });
  return res.ok ? res.data : null;
}

export function createGroup(token, name, members) {
  return api("/api/groups", { method: "POST", token, body: { name, members } });
}
