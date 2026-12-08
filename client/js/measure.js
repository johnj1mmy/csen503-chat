import { HttpTransport } from "./transport-http.js";
import { loadSession } from "./auth.js";
import { api } from "./api.js";

const $ = id => document.getElementById(id);
const session = loadSession();
let transport = null;

function newId() {
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  const h = [...b].map(x => x.toString(16).padStart(2, "0")).join("");
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}

// One connection for the whole page, reused between runs.
function connect() {
  if (transport) return transport;
  const t = new HttpTransport();
  transport = new Promise(resolve => {
    t.on("state", s => { if (s === "connected") resolve(t); });
    t.connect(session.token);
  });
  return transport;
}

function stats(samples) {
  const s = [...samples].sort((a, b) => a - b);
  const pick = q => s[Math.min(s.length - 1, Math.floor(q * s.length))];
  return {
    n: s.length,
    median: pick(0.5),
    mean: s.reduce((a, b) => a + b, 0) / s.length,
    p95: pick(0.95),
    min: s[0],
    max: s[s.length - 1],
  };
}

async function run(e) {
  e.preventDefault();
  const label = $("label").value.trim();
  const size = Number($("size").value);
  const count = Math.max(10, Math.min(200, Number($("count").value) || 30));

  $("run").disabled = true;
  $("result").classList.add("hidden");
  $("progress").textContent = "Connecting…";

  const t = await connect();
  const prefix = "[speed test] ";
  const body = prefix + "x".repeat(Math.max(0, size - prefix.length));
  const samples = [];

  // 3 warm-up messages are sent but not counted
  for (let i = 0; i < count + 3; i++) {
    const request = { clientMessageId: newId(), to: session.username, body, sentAtMs: Date.now() };
    const started = performance.now();
    try {
      await t.send(request);
      if (i >= 3) samples.push(Math.round((performance.now() - started) * 10) / 10);
    } catch {
      i--;   // connection hiccup: try that one again
      await new Promise(r => setTimeout(r, 1000));
    }
    $("progress").textContent = `${Math.max(0, i - 2)} / ${count}`;
    await new Promise(r => setTimeout(r, 100));
  }

  const res = await api("/api/measurements", {
    method: "POST",
    token: session.token,
    body: { label, messageBytes: size, samplesMs: samples },
  });

  const st = stats(samples);
  const rows = [
    ["Where", label],
    ["Connection", res.data?.transport ?? location.protocol.replace(":", "").toUpperCase()],
    ["Message size", `${size} B`],
    ["Messages", st.n],
    ["Median", `${st.median.toFixed(1)} ms`],
    ["Average", `${st.mean.toFixed(1)} ms`],
    ["95th percentile", `${st.p95.toFixed(1)} ms`],
    ["Fastest / slowest", `${st.min.toFixed(1)} / ${st.max.toFixed(1)} ms`],
  ];
  $("result-body").replaceChildren(...rows.map(([k, v]) => {
    const tr = document.createElement("tr");
    const th = document.createElement("th");
    const td = document.createElement("td");
    th.textContent = k;
    td.textContent = v;
    tr.append(th, td);
    return tr;
  }));
  $("result").classList.remove("hidden");
  $("progress").textContent = res.ok ? "" : "Couldn't save the result. Check the connection.";
  $("run").disabled = false;
}

(async () => {
  if (!session?.token) {
    $("need-login").classList.remove("hidden");
    return;
  }
  $("measure-form").classList.remove("hidden");
  $("measure-form").addEventListener("submit", run);
  try {
    const c = await (await fetch("/api/config")).json();
    $("connection-info").textContent = c.tls ? `${c.transport} (${c.tls.version}, ${c.tls.cipher})` : c.transport;
  } catch {
    $("connection-info").textContent = location.protocol === "https:" ? "HTTPS" : "HTTP";
  }
})();
