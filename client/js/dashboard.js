// Live dashboard. Asks the server for fresh numbers every second (GET /api/metrics).

const $ = id => document.getElementById(id);
const SVG = "http://www.w3.org/2000/svg";
const CENTER = { x: 320, y: 220 };
const reducedMotion = matchMedia("(prefers-reduced-motion: reduce)").matches;

const positions = new Map();
const sentCount = new Map();
let transport = "";


function hueOf(name) {
  let h = 0;
  for (const ch of name) h = (h * 31 + ch.codePointAt(0)) % 360;
  return h;
}
function el(tag, attrs = {}, text) {
  const e = document.createElementNS(SVG, tag);
  for (const [k, v] of Object.entries(attrs)) e.setAttribute(k, v);
  if (text != null) e.textContent = text;
  return e;
}
function formatBytes(n) {
  if (n < 1024) return `${n} B`;
  if (n < 1024 * 1024) return `${(n / 1024).toFixed(1)} KB`;
  return `${(n / 1024 / 1024).toFixed(1)} MB`;
}
function formatUptime(s) {
  const h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60);
  return `Up ${h ? h + "h " : ""}${m}m ${s % 60}s`;
}


function drawNetwork(users) {
  positions.clear();
  const n = users.length;
  users.forEach((u, i) => {
    const a = -Math.PI / 2 + (2 * Math.PI * i) / Math.max(n, 1);
    positions.set(u, { x: CENTER.x + 235 * Math.cos(a), y: CENTER.y + 142 * Math.sin(a) });
  });

  const edges = $("edges"), nodes = $("nodes");
  edges.replaceChildren();
  nodes.replaceChildren();

  for (const [user, p] of positions) {
    edges.append(el("line", { x1: CENTER.x, y1: CENTER.y, x2: p.x, y2: p.y, class: "edge", "data-user": user }));

    const hue = hueOf(user);
    const g = el("g", { transform: `translate(${p.x} ${p.y})` });
    g.append(
      el("circle", { r: 26, class: "node-dot", fill: `hsl(${hue} 45% 88%)` }),
      el("text", { class: "node-initial", fill: `hsl(${hue} 55% 26%)` }, [...user][0]),
      el("text", { y: 46, class: "node-name" }, user),
      el("text", { y: 62, class: "node-count" }, `${sentCount.get(user) ?? 0} sent`)
    );
    nodes.append(g);
  }

  $("network-empty").style.display = n > 0 ? "none" : "";
}

function flashEdge(user) {
  const line = document.querySelector(`.edge[data-user="${CSS.escape(user)}"]`);
  if (!line) return;
  line.classList.add("hot");
  setTimeout(() => line.classList.remove("hot"), 500);
}

function travel(dot, from, to, ms) {
  return new Promise(resolve => {
    const t0 = performance.now();
    function step(now) {
      const t = Math.min(1, (now - t0) / ms);
      const e = t < 0.5 ? 2 * t * t : 1 - Math.pow(-2 * t + 2, 2) / 2;
      dot.setAttribute("cx", from.x + (to.x - from.x) * e);
      dot.setAttribute("cy", from.y + (to.y - from.y) * e);
      t < 1 ? requestAnimationFrame(step) : resolve();
    }
    requestAnimationFrame(step);
  });
}

async function pulse(flow) {
  flashEdge(flow.from);
  flashEdge(flow.to);
  if (reducedMotion) return;
  const from = positions.get(flow.from), to = positions.get(flow.to);
  if (!from) return;
  const dot = el("circle", { r: 7, class: "pulse", cx: from.x, cy: from.y });
  $("pulses").append(dot);
  await travel(dot, from, CENTER, 320);
  if (to) await travel(dot, CENTER, to, 320);   // offline recipient: the dot stops at the server
  dot.remove();
}


function drawHistory(perSecond) {
  const g = $("spark-bars");
  const max = Math.max(1, ...perSecond);
  const width = 120 / perSecond.length;
  const bars = perSecond.map((count, i) => {
    const bar = document.createElementNS(SVG, "rect");
    const h = count === 0 ? 0.6 : Math.max(2, (count / max) * 26);
    bar.setAttribute("x", (i * width + 0.2).toFixed(2));
    bar.setAttribute("width", Math.max(0.4, width - 0.4).toFixed(2));
    bar.setAttribute("y", (28 - h).toFixed(2));
    bar.setAttribute("height", h.toFixed(2));
    if (count === 0) bar.classList.add("idle");
    return bar;
  });
  g.replaceChildren(...bars);
}

function drawTopSenders(senders) {
  const list = $("top-senders");
  $("top-empty").classList.toggle("hidden", senders.length > 0);
  const top = senders[0]?.messages ?? 1;
  list.replaceChildren(...senders.map(s => {
    const li = document.createElement("li");
    const name = document.createElement("span");
    name.textContent = s.user;
    const bar = document.createElement("span");
    bar.className = "sender-bar";
    bar.style.width = `${Math.max(6, (s.messages / top) * 100)}%`;
    const count = document.createElement("span");
    count.className = "sender-count";
    count.textContent = s.messages;
    li.append(name, bar, count);
    return li;
  }));
}

let lastUsersKey = "";

function show(m) {
  for (const f of m.recentFlows) sentCount.set(f.from, (sentCount.get(f.from) ?? 0) + 1);

  const key = m.onlineUsers.join("|") + "#" + m.recentFlows.length;
  if (key !== lastUsersKey || m.recentFlows.length) drawNetwork(m.onlineUsers);
  lastUsersKey = key;
  m.recentFlows.forEach((f, i) => setTimeout(() => pulse(f), i * 90));

  $("server-sub").textContent = `${m.activeConnections} connection${m.activeConnections === 1 ? "" : "s"}${transport ? " over " + transport : ""}`;
  $("m-conn").textContent = m.activeConnections;
  const proto = Object.entries(m.connectionsByProtocol).map(([p, n]) => `${p} ${n}`).join(", ");
  $("m-proto").textContent = proto || "none";
  $("m-mps").textContent = m.messagesPerSecond.toFixed(1);
  $("m-bps").textContent = Math.round(m.bytesPerSecond);
  $("m-lat").textContent = m.avgRoundTripMs ? m.avgRoundTripMs.toFixed(0) : "–";
  $("m-total").textContent = m.totalMessages;
  $("m-bytes").textContent = formatBytes(m.totalBytes);
  $("m-conns").textContent = m.totalConnects;
  $("m-disc").textContent = m.totalDisconnects;
  $("uptime").textContent = formatUptime(m.uptimeSeconds);

  $("m-peak").textContent = (m.peakMessagesPerSecond ?? 0).toFixed(1);
  if (m.messagesPerSecondHistory) drawHistory(m.messagesPerSecondHistory);
  drawTopSenders(m.topSenders ?? []);
}


async function showJoinAddress() {
  try {
    const info = await (await fetch("/api/server-info")).json();
    const https = info.transport === "HTTPS";
    transport = info.transport;
    // Over HTTPS, phones first need the setup page to trust our certificate.
    const urls = https ? info.setupUrls : info.urls;
    if (!urls.length) { $("join-url").textContent = "No network found. Connect to Wi-Fi."; return; }

    const main = urls.find(u => /\/\/192\.168\./.test(u)) || urls.find(u => /\/\/(172\.|10\.)/.test(u)) || urls[0];
    $("join-hint").textContent = https
      ? "Chat runs over HTTPS. Scan, install the certificate once, then tap Open chat."
      : "Same Wi-Fi as this laptop. Scan the code or type the address.";
    $("join-url").textContent = main.replace(/^https?:\/\//, "").replace("/setup.html", "");
    $("transport").textContent = https ? "HTTPS" : "HTTP";
    showMode(https ? "Https" : "Http");
    const others = urls.filter(u => u !== main).map(u => u.replace(/^https?:\/\//, ""));
    $("other-urls").textContent = others.length ? `Also: ${others.join(", ")}` : "";

    const qr = qrcode(0, "M");
    qr.addData(main);
    qr.make();
    $("qr").innerHTML = qr.createImgTag(6, 0);
  } catch {
    $("join-url").textContent = "Couldn't read the server address";
  }
}

const setLive = on => {
  $("live").textContent = on ? "Live" : "Reconnecting…";
  $("live").classList.toggle("on", on);
};

async function refresh() {
  try {
    const res = await fetch("/api/metrics", { cache: "no-store" });
    show(await res.json());
    setLive(true);
  } catch {
    setLive(false);
  }
}

// HTTP/HTTPS switch. Only shown on the laptop itself (the server refuses phones anyway).
const onLaptop = ["localhost", "127.0.0.1", "[::1]"].includes(location.hostname);

function showMode(current) {
  $("mode").hidden = !onLaptop;
  for (const b of $("mode").querySelectorAll("button")) {
    b.setAttribute("aria-pressed", b.dataset.mode === current);
  }
}

async function switchTo(mode) {
  const buttons = $("mode").querySelectorAll("button");
  buttons.forEach(b => b.disabled = true);
  $("mode-msg").textContent = `Restarting over ${mode.toUpperCase()}…`;
  try {
    const res = await fetch("/api/transport", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ transport: mode })
    });
    const data = await res.json();
    if (!res.ok) throw new Error(data.error || "Couldn't switch");

    // Wait until the restarted server answers, then open its dashboard.
    for (let i = 0; i < 60; i++) {
      await new Promise(r => setTimeout(r, 500));
      try {
        await fetch(data.dashboard, { mode: "no-cors", cache: "no-store" });
        location.href = data.dashboard;
        return;
      } catch { }
    }
    throw new Error("Server didn't come back. Check the Terminal window.");
  } catch (e) {
    $("mode-msg").textContent = e.message;
    buttons.forEach(b => b.disabled = false);
  }
}

$("mode").addEventListener("click", e => {
  const b = e.target.closest("button");
  if (b && b.getAttribute("aria-pressed") !== "true") switchTo(b.dataset.mode);
});

refresh();
setInterval(refresh, 1000);

drawNetwork([]);
showJoinAddress();
