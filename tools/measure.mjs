// Performance measurements for the report. No packages needed.
// Start the server, then from this folder:
//   HTTP:  node measure.mjs http://localhost:5050 results-http.json
//   HTTPS: curl -o ca.crt http://localhost:5080/ca.crt
//          NODE_EXTRA_CA_CERTS=ca.crt node measure.mjs https://localhost:5050 results-https.json

import http from "node:http";
import https from "node:https";
import { randomUUID } from "node:crypto";
import { writeFileSync } from "node:fs";

const BASE = new URL(process.argv[2] || "http://localhost:5050");
const OUT = process.argv[3] || "results.json";
const lib = BASE.protocol === "https:" ? https : http;
const RUN = Date.now().toString(36);
const sleep = ms => new Promise(r => setTimeout(r, ms));

// Each simulated phone has its own connection pool, like a real phone.
function makeAgent() {
  return new lib.Agent({ keepAlive: true, maxSockets: 4 });
}

function call(agent, method, path, { token, session, body } = {}) {
  return new Promise((resolve, reject) => {
    const data = body === undefined ? null : Buffer.from(JSON.stringify(body));
    const req = lib.request(new URL(path, BASE), {
      method,
      agent,
      headers: {
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
        ...(session ? { "X-Session": session } : {}),
        ...(data ? { "Content-Type": "application/json", "Content-Length": data.length } : {}),
      },
    }, res => {
      const chunks = [];
      res.on("data", c => chunks.push(c));
      res.on("end", () => {
        const text = Buffer.concat(chunks).toString();
        resolve({ status: res.statusCode, data: text ? JSON.parse(text) : null });
      });
    });
    req.on("error", reject);
    if (data) req.write(data);
    req.end();
  });
}

async function account(name) {
  const agent = makeAgent();
  let res = await call(agent, "POST", "/api/register", { body: { username: name, password: "measure123" } });
  if (res.status !== 200) res = await call(agent, "POST", "/api/login", { body: { username: name, password: "measure123" } });
  agent.destroy();
  return res.data.token;
}

// A simulated phone: sends with POST, receives with the same long poll the app uses.
async function phone(token) {
  const agent = makeAgent();
  const session = randomUUID();
  const p = { onMessage: () => {}, running: true };
  let after = -1;

  const first = await call(agent, "GET", `/api/poll?session=${session}&after=-1&presence=-1&groups=-1`, { token });
  after = first.data.cursor;
  let presence = first.data.presenceVersion, groups = first.data.groupsVersion;

  (async () => {
    while (p.running) {
      try {
        const r = await call(agent, "GET", `/api/poll?session=${session}&after=${after}&presence=${presence}&groups=${groups}`, { token });
        if (!r.data) continue;
        for (const m of r.data.messages) p.onMessage(m, performance.now());
        after = Math.max(after, r.data.cursor);
        presence = r.data.presenceVersion;
        groups = r.data.groupsVersion;
      } catch { await sleep(200); }
    }
  })();

  p.send = (to, body) => call(agent, "POST", "/api/messages", {
    token, session, body: { clientMessageId: randomUUID(), to, body, sentAtMs: Date.now() },
  });
  p.close = async () => {
    p.running = false;
    await call(agent, "POST", `/api/bye?session=${session}`).catch(() => {});
    agent.destroy();
  };
  return p;
}

function stats(samples) {
  const s = [...samples].sort((a, b) => a - b);
  const pick = q => s[Math.min(s.length - 1, Math.floor(q * s.length))];
  const mean = s.reduce((a, b) => a + b, 0) / s.length;
  const r = x => +x.toFixed(2);
  return { n: s.length, mean: r(mean), median: r(pick(0.5)), p95: r(pick(0.95)), min: r(s[0]), max: r(s[s.length - 1]) };
}

// New connection (TCP, plus the TLS handshake over HTTPS) and the first request on it.
async function connectTime(samples = 30) {
  const token = await account(`ct${RUN}`);
  const times = [];
  for (let i = 0; i < samples + 3; i++) {
    const agent = makeAgent();
    const t0 = performance.now();
    await call(agent, "GET", "/api/config", { token });
    const ms = performance.now() - t0;
    agent.destroy();
    if (i >= 3) times.push(ms);
    await sleep(50);
  }
  return stats(times);
}

// Send -> ack round trip on an open connection.
async function roundTrip(samples = 100, bodySize = 64, connected = 4) {
  const names = Array.from({ length: connected }, (_, i) => `rt${i}${RUN}`);
  const tokens = await Promise.all(names.map(account));
  const phones = await Promise.all(tokens.map(phone));
  const body = "x".repeat(bodySize);
  const times = [];
  for (let i = 0; i < samples + 5; i++) {
    const t0 = performance.now();
    await phones[0].send(names[1], body);
    if (i >= 5) times.push(performance.now() - t0);
    await sleep(50);
  }
  await Promise.all(phones.map(p => p.close()));
  return stats(times);
}

// Time until the last recipient has it: one-to-one vs a group of 3.
async function delivery(mode, samples = 60) {
  const names = [0, 1, 2].map(i => `dl${mode[0]}${i}${RUN}`);
  const tokens = await Promise.all(names.map(account));
  const groupName = `g${mode[0]}${RUN}`.slice(0, 32);
  if (mode === "group") {
    const agent = makeAgent();
    await call(agent, "POST", "/api/groups", { token: tokens[0], body: { name: groupName, members: names.slice(1) } });
    agent.destroy();
  }
  const phones = await Promise.all(tokens.map(phone));
  const receivers = mode === "group" ? phones.slice(1) : [phones[1]];
  const to = mode === "group" ? `group:${groupName}` : names[1];
  await sleep(500);

  const times = [];
  for (let i = 0; i < samples + 3; i++) {
    const body = `probe-${i}`;
    const arrived = receivers.map(p => new Promise(resolve => {
      p.onMessage = (m, at) => { if (m.body === body) resolve(at); };
    }));
    const t0 = performance.now();
    phones[0].send(to, body);
    const last = Math.max(...(await Promise.all(arrived)));
    if (i >= 3) times.push(last - t0);
    await sleep(50);
  }
  await Promise.all(phones.map(p => p.close()));
  return stats(times);
}

// Round trip while N phones are all chatting (each sends one message per second).
async function underLoad(n, samples = 40) {
  const names = Array.from({ length: n }, (_, i) => `ld${n}x${i}${RUN}`);
  const tokens = await Promise.all(names.map(account));
  const phones = await Promise.all(tokens.map(phone));
  let running = true;
  const background = phones.slice(1).map(async (p, i) => {
    await sleep(Math.random() * 1000);
    while (running) {
      await p.send(names[(i + 2) % n], "background chatter");
      await sleep(1000);
    }
  });
  const times = [];
  for (let i = 0; i < samples + 3; i++) {
    const t0 = performance.now();
    await phones[0].send(names[1], "x".repeat(64));
    if (i >= 3) times.push(performance.now() - t0);
    await sleep(200);
  }
  running = false;
  await Promise.all(background);
  await Promise.all(phones.map(p => p.close()));
  return stats(times);
}

const results = { server: BASE.href, date: new Date().toISOString(), connect: null, roundTrip: null, delivery: {}, load: {} };

await roundTrip(30);   // warm-up, not saved
results.connect = await connectTime();
console.log("connect", results.connect);
results.roundTrip = await roundTrip();
console.log("round trip", results.roundTrip);
for (const mode of ["one-to-one", "group"]) {
  results.delivery[mode] = await delivery(mode);
  console.log("delivery", mode, results.delivery[mode]);
}
for (const n of [2, 4, 8, 16]) {
  results.load[n] = await underLoad(n);
  console.log("load, clients =", n, results.load[n]);
}
writeFileSync(OUT, JSON.stringify(results, null, 2));
console.log("saved", OUT);
process.exit(0);
