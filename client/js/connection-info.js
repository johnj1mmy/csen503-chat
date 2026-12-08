// Connection details panel: protocol, TLS info and live round trip
import { api } from "./api.js";
import { loadSession } from "./auth.js";

const $ = id => document.getElementById(id);
const PINGS = 5;

function row(label, value, note) {
  const dt = document.createElement("dt");
  dt.textContent = label;
  const dd = document.createElement("dd");
  dd.textContent = value ?? "–";
  if (note) {
    const small = document.createElement("small");
    small.textContent = note;
    dd.append(small);
  }
  return [dt, dd];
}

async function measureRoundTrip(token) {
  const times = [];
  for (let i = 0; i < PINGS; i++) {
    const started = performance.now();
    const res = await api("/api/connection", { token });
    if (!res.ok) break;
    times.push(performance.now() - started);
  }
  if (times.length === 0) return null;
  times.sort((a, b) => a - b);
  return times[Math.floor(times.length / 2)];
}

async function show() {
  const dialog = $("conn-info");
  const list = $("conn-info-list");
  const token = loadSession()?.token;
  list.replaceChildren(...row("Status", "Checking…"));
  dialog.showModal();

  const res = await api("/api/connection", { token });
  if (!res.ok) {
    list.replaceChildren(...row("Status", res.data?.error ?? "Can't reach the server"));
    return;
  }

  const c = res.data;
  const items = [
    ...row("Protocol", c.protocol, c.encrypted ? "encrypted" : "not encrypted: anyone on the Wi-Fi can read it"),
    ...row("HTTP version", c.httpVersion),
    ...row("Server port", String(c.serverPort)),
    ...row("Your address", c.client),
  ];
  if (c.tls) {
    items.push(
      ...row("TLS version", c.tls.version),
      ...row("Cipher suite", c.tls.cipherSuite),
      ...row("Key exchange", c.tls.keyExchange, "a fresh key for every connection"),
      ...row("Certificate", c.tls.certificate, c.tls.issuedBy ? `issued by ${c.tls.issuedBy}` : null),
      ...row("Valid until", c.tls.validUntil));
  }
  items.push(...row("Round trip", "measuring…"));
  list.replaceChildren(...items);

  const ms = await measureRoundTrip(token);
  list.lastElementChild.textContent = ms === null ? "–" : `${ms.toFixed(1)} ms (median of ${PINGS})`;
}

$("conn-info-btn").addEventListener("click", show);
$("conn-info-close").addEventListener("click", () => $("conn-info").close());
$("conn-info").addEventListener("click", e => { if (e.target === e.currentTarget) e.currentTarget.close(); });
