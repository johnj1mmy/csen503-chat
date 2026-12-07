// Outgoing messages wait in the outbox until the server acks them (resent after a
// reconnect, the server ignores ids it already has). After reconnecting we ask for
// everything after the last server number we had. Incoming messages are kept by
// server number, so none is shown twice.

import { HttpTransport } from "./transport-http.js";
import { loadSession, clearSession, sessionIsValid, showLogin } from "./auth.js";
import { fetchGroups, createGroup, isGroupKey, groupName, groupKey } from "./groups.js";

const NAME_RE = /^[\p{L}\p{N}_.\-]{1,32}$/u;
const $ = id => document.getElementById(id);

const state = {
  me: null,
  token: null,
  transport: null,
  via: "HTTP",
  connected: false,
  messages: new Map(),   // server id -> message
  lastId: 0,
  syncFrom: 0,
  outbox: new Map(),     // clientMessageId -> { request, error }
  flushing: false,
  contacts: new Map(),   // username or "group:<name>" -> { online, unread, members }
  active: null,
  fresh: new Set(),
  forceScroll: false,
};

// crypto.randomUUID() needs https, so we build the id ourselves
function newId() {
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  const h = [...b].map(x => x.toString(16).padStart(2, "0")).join("");
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}

const normalize = name => (name || "").trim().toLowerCase();
const displayName = key => (isGroupKey(key) ? groupName(key) : key);
const otherParty = m => (isGroupKey(m.to) ? m.to : m.from === state.me ? m.to : m.from);
const timeOf = ms => new Date(ms).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });

function dayOf(ms) {
  const d = new Date(ms);
  const today = new Date();
  const yesterday = new Date();
  yesterday.setDate(today.getDate() - 1);
  if (d.toDateString() === today.toDateString()) return "Today";
  if (d.toDateString() === yesterday.toDateString()) return "Yesterday";
  return d.toLocaleDateString([], { weekday: "long", day: "numeric", month: "short" });
}

function paintAvatar(el, key, online = false) {
  const name = displayName(key);
  let hue = 0;
  for (const ch of name) hue = (hue * 31 + ch.codePointAt(0)) % 360;
  el.style.setProperty("--hue", hue);
  el.textContent = [...name][0] || "?";
  el.classList.toggle("group", isGroupKey(key));
  el.classList.toggle("on", online && !isGroupKey(key));
}


async function start(session) {
  state.me = session.username;
  state.token = session.token;
  $("login").classList.add("hidden");
  $("app").classList.remove("hidden");
  $("me-label").textContent = state.me;
  paintAvatar($("me-avatar"), state.me);
  renderContacts();

  // ?protocol=custom in the address bar overrides the server's default
  let serverConfig = {};
  try { serverConfig = await (await fetch("/api/config")).json(); } catch { /* use defaults */ }
  state.via = serverConfig.tls
    ? `${serverConfig.transport} (${serverConfig.tls.version})`
    : serverConfig.transport ?? location.protocol.replace(":", "").toUpperCase();

  state.transport = new HttpTransport();
  state.transport.on("message", addMessage);
  state.transport.on("presence", updatePresence);
  state.transport.on("groups", refreshGroups);
  state.transport.on("state", onConnectionState);
  await state.transport.connect(state.token);
}

async function onConnectionState(s) {
  if (s === "auth-failed") {
    clearSession();
    location.reload();
    return;
  }

  const wasConnected = state.connected;
  state.connected = s === "connected";

  const label = $("status");
  label.textContent =
    s === "connected" ? `Online over ${state.via}` : s === "reconnecting" ? "Reconnecting…" : "Offline";
  label.className = "conn " + (s === "connected" ? "online" : s === "disconnected" ? "offline" : "");
  $("conn-banner").classList.toggle("hidden", state.connected);
  $("app").classList.toggle("offline", !state.connected);
  updateChatHeader();

  if (!state.connected && wasConnected) state.syncFrom = state.lastId;

  if (state.connected && !wasConnected) {
    refreshGroups();
    try {
      const missed = await state.transport.sync(state.syncFrom);
      missed.forEach(m => addMessage(m, { quiet: true }));
      renderContacts();
      renderMessages();
    } catch (e) {
      console.warn("sync failed", e);
    }
    flushOutbox();
  }
}

async function refreshGroups() {
  const groups = await fetchGroups(state.token);
  if (!groups) return;
  for (const g of groups) ensureContact(groupKey(g.name)).members = g.members;
  renderContacts();
}


function addMessage(m, { quiet = false } = {}) {
  if (state.messages.has(m.id)) return;
  state.messages.set(m.id, m);
  state.lastId = Math.max(state.lastId, m.id);
  const wasOurs = state.outbox.delete(m.clientMessageId);

  const key = otherParty(m);
  const contact = ensureContact(key);
  if (m.from !== state.me && key !== state.active) contact.unread++;
  if (!quiet && !wasOurs) state.fresh.add(m.id);

  if (quiet) return;
  renderContacts();
  if (key === state.active) renderMessages();
}

function updatePresence(list) {
  for (const [key, c] of state.contacts) if (!isGroupKey(key)) c.online = false;
  for (const p of list) {
    if (p.name !== state.me) ensureContact(p.name).online = p.online;
  }
  renderContacts();
}

function ensureContact(key) {
  if (!state.contacts.has(key)) state.contacts.set(key, { online: false, unread: 0, members: null });
  return state.contacts.get(key);
}


function sendMessage(body) {
  if (!state.active || body === "") return;
  const request = { clientMessageId: newId(), to: state.active, body, sentAtMs: Date.now() };
  state.outbox.set(request.clientMessageId, { request, error: null });
  state.forceScroll = true;
  renderMessages();
  flushOutbox();
}

// One at a time and in order. If the connection drops, whatever is left goes
// out again after the next reconnect.
async function flushOutbox() {
  if (state.flushing) return;
  state.flushing = true;
  try {
    while (state.connected) {
      const next = [...state.outbox.values()].find(e => !e.error);
      if (!next) break;
      try {
        const started = performance.now();
        const result = await state.transport.send(next.request);
        if (result.ok) {
          state.transport.reportRoundTrip(Math.round((performance.now() - started) * 10) / 10);
          addMessage(result.message);
        } else {
          next.error = result.error || "rejected";
          renderMessages();
        }
      } catch {
        break;
      }
    }
  } finally {
    state.flushing = false;
  }
}


function lastMessageWith(key) {
  let last = null;
  for (const m of state.messages.values()) if (otherParty(m) === key && (!last || m.id > last.id)) last = m;
  return last;
}

function renderContacts() {
  const rows = [...state.contacts.entries()].map(([key, c]) => ({ key, ...c, last: lastMessageWith(key) }));
  rows.sort((a, b) =>
    (b.last?.id ?? 0) - (a.last?.id ?? 0) ||
    isGroupKey(b.key) - isGroupKey(a.key) ||
    b.online - a.online ||
    a.key.localeCompare(b.key));

  $("contacts").replaceChildren(...rows.map(contactRow));
  $("contacts-empty").classList.toggle("hidden", rows.length > 0);
  updateChatHeader();
}

function contactRow(c) {
  const li = document.createElement("li");
  const btn = document.createElement("button");
  btn.type = "button";
  btn.className = "contact" + (c.key === state.active ? " active" : "") + (c.unread ? " unread" : "");
  btn.onclick = () => openChat(c.key);

  const avatar = document.createElement("span");
  avatar.className = "avatar";
  paintAvatar(avatar, c.key, c.online);

  const top = document.createElement("span");
  top.className = "contact-row";
  const name = document.createElement("span");
  name.className = "contact-name";
  name.textContent = displayName(c.key);
  top.append(name);
  if (c.last) {
    const time = document.createElement("span");
    time.className = "contact-time";
    time.textContent = timeOf(c.last.serverAtMs);
    top.append(time);
  }

  const bottom = document.createElement("span");
  bottom.className = "contact-row";
  const preview = document.createElement("span");
  preview.className = "contact-preview";
  preview.dir = "auto";
  if (c.last) {
    const who = c.last.from === state.me ? "You: " : isGroupKey(c.key) ? `${c.last.from}: ` : "";
    preview.textContent = who + c.last.body.replace(/\s+/g, " ");
  } else if (isGroupKey(c.key)) {
    preview.textContent = c.members ? `${c.members.length} members` : "Group";
  } else {
    preview.textContent = c.online ? "Online now" : "Offline";
  }
  bottom.append(preview);
  if (c.unread > 0) {
    const badge = document.createElement("span");
    badge.className = "badge";
    badge.textContent = c.unread;
    bottom.append(badge);
  }

  const body = document.createElement("span");
  body.className = "contact-body";
  body.append(top, bottom);
  btn.append(avatar, body);
  li.append(btn);
  return li;
}

function updateChatHeader() {
  if (!state.active) return;
  const c = state.contacts.get(state.active);
  const online = state.connected && !!c?.online;
  paintAvatar($("chat-avatar"), state.active, online);
  $("chat-title").textContent = displayName(state.active);

  const sub = $("chat-presence");
  if (isGroupKey(state.active)) {
    sub.textContent = c?.members ? c.members.join(", ") : "Group";
    sub.classList.remove("on");
  } else {
    sub.textContent = !state.connected ? "Waiting for connection…" : online ? "Online" : "Offline";
    sub.classList.toggle("on", online);
  }
}

function renderMessages() {
  const ol = $("messages");
  if (!state.active) {
    ol.replaceChildren();
    return;
  }

  const inGroup = isGroupKey(state.active);
  const nearBottom = ol.scrollHeight - ol.scrollTop - ol.clientHeight < 80;
  const items = [];
  let lastDay = null;
  let lastSender = null;

  const delivered = [...state.messages.values()]
    .filter(m => otherParty(m) === state.active)
    .sort((a, b) => a.id - b.id);

  for (const m of delivered) {
    const day = dayOf(m.serverAtMs);
    if (day !== lastDay) {
      const sep = document.createElement("li");
      sep.className = "day-sep";
      sep.textContent = day;
      items.push(sep);
      lastDay = day;
      lastSender = null;
    }
    const mine = m.from === state.me;
    const showSender = inGroup && !mine && m.from !== lastSender;
    // #id is the server's number, which makes gaps or repeats easy to spot
    const li = bubble(m.body, mine, [timeOf(m.serverAtMs), `#${m.id}`], showSender ? m.from : null);
    if (state.fresh.has(m.id)) li.classList.add("fresh");
    items.push(li);
    lastSender = m.from;
  }
  state.fresh.clear();

  for (const e of state.outbox.values()) {
    if (e.request.to !== state.active) continue;
    const li = bubble(e.request.body, true, [e.error ? `Not sent: ${e.error}` : "Sending…"]);
    li.classList.add(e.error ? "failed" : "pending");
    items.push(li);
  }

  ol.replaceChildren(...items);
  if (nearBottom || items.length < 2 || state.forceScroll) ol.scrollTop = ol.scrollHeight;
  state.forceScroll = false;
}

function bubble(text, mine, metaParts, sender = null) {
  const li = document.createElement("li");
  li.className = "msg" + (mine ? " mine" : "");

  if (sender) {
    const who = document.createElement("div");
    who.className = "msg-sender";
    who.textContent = sender;
    li.append(who);
  }

  const body = document.createElement("div");
  body.className = "msg-text";
  body.dir = "auto";
  body.textContent = text;   // never parsed as HTML

  const meta = document.createElement("div");
  meta.className = "msg-meta";
  for (const part of metaParts) {
    const span = document.createElement("span");
    span.textContent = part;
    meta.append(span);
  }

  li.append(body, meta);
  return li;
}

function openChat(key) {
  state.active = key;
  ensureContact(key).unread = 0;
  state.forceScroll = true;
  $("chat-pane").classList.remove("empty");
  $("app").classList.add("in-chat");
  renderContacts();
  renderMessages();
  if (!matchMedia("(pointer: coarse)").matches) $("message-input").focus();
}


$("new-chat-form").addEventListener("submit", e => {
  e.preventDefault();
  const name = normalize($("new-chat-name").value);
  if (!NAME_RE.test(name) || name === state.me) return;
  $("new-chat-name").value = "";
  ensureContact(name);
  openChat(name);
});

$("new-group-btn").addEventListener("click", () => {
  $("group-form").classList.toggle("hidden");
  $("group-error").textContent = "";
  if (!$("group-form").classList.contains("hidden")) $("group-name").focus();
});

$("group-cancel").addEventListener("click", () => $("group-form").classList.add("hidden"));

$("group-form").addEventListener("submit", async e => {
  e.preventDefault();
  const name = normalize($("group-name").value);
  const members = $("group-members").value.split(/[\s,]+/).map(normalize).filter(Boolean);
  if (!NAME_RE.test(name)) {
    $("group-error").textContent = "Use 1–32 letters or numbers for the group name.";
    return;
  }

  const res = await createGroup(state.token, name, members);
  if (!res.ok) {
    $("group-error").textContent = res.data?.error || "Couldn't create the group.";
    return;
  }

  $("group-form").reset();
  $("group-form").classList.add("hidden");
  ensureContact(groupKey(res.data.name)).members = res.data.members;
  openChat(groupKey(res.data.name));
});

$("send-form").addEventListener("submit", e => {
  e.preventDefault();
  const input = $("message-input");
  if (input.value === "") return;
  sendMessage(input.value);
  input.value = "";
  growInput();
  input.focus();
});

function growInput() {
  const t = $("message-input");
  t.style.height = "auto";
  t.style.height = t.scrollHeight + 3 + "px";
}
$("message-input").addEventListener("input", growInput);

// Enter sends on a computer. On a phone Enter adds a new line, and you tap Send.
const isTouch = matchMedia("(pointer: coarse)").matches;
$("message-input").addEventListener("keydown", e => {
  if (!isTouch && e.key === "Enter" && !e.shiftKey) {
    e.preventDefault();
    $("send-form").requestSubmit();
  }
});

$("me-button").addEventListener("click", () => {
  if (confirm("Log out?")) {
    clearSession();
    location.reload();
  }
});

$("back-btn").addEventListener("click", () => {
  $("app").classList.remove("in-chat");
  $("chat-pane").classList.add("empty");
  state.active = null;
  renderContacts();
});

(async () => {
  const session = loadSession();
  if (session && (await sessionIsValid(session))) start(session);
  else {
    clearSession();
    showLogin(start);
  }
})();
