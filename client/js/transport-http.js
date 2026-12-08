// Phone side of the HTTP chat protocol: POST to send, long poll to receive

const REQUEST_TIMEOUT_MS = 10000;

function newId() {
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  const h = [...b].map(x => x.toString(16).padStart(2, "0")).join("");
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}

export class HttpTransport {
  constructor() {
    this.handlers = { message: [], presence: [], groups: [], state: [] };
    this.session = newId();
    this.connected = false;
    this.lastId = -1;
    this.presenceVersion = -1;
    this.groupsVersion = -1;
    this.wakeUp = null;
  }

  get name() { return location.protocol === "https:" ? "HTTPS" : "HTTP"; }

  on(event, fn) { this.handlers[event].push(fn); }
  emit(event, data) { for (const fn of this.handlers[event]) fn(data); }

  async connect(token) {
    this.token = token;
    window.addEventListener("online", () => this.wakeUp?.());
    document.addEventListener("visibilitychange", () => { if (!document.hidden) this.wakeUp?.(); });
    window.addEventListener("pagehide", () => navigator.sendBeacon(`/api/bye?session=${this.session}`));
    this.pollForever();
  }

  async request(path, options = {}) {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), REQUEST_TIMEOUT_MS);
    try {
      return await fetch(path, {
        ...options,
        signal: controller.signal,
        headers: {
          Authorization: `Bearer ${this.token}`,
          "X-Session": this.session,
          ...(options.body ? { "Content-Type": "application/json" } : {}),
        },
      });
    } finally {
      clearTimeout(timer);
    }
  }

  async pollForever() {
    while (true) {
      try {
        const res = await this.request(
          `/api/poll?session=${this.session}&after=${this.lastId}&presence=${this.presenceVersion}&groups=${this.groupsVersion}`);
        if (res.status === 401) {
          this.emit("state", "auth-failed");
          return;
        }
        if (!res.ok) throw new Error(`poll failed: ${res.status}`);
        const data = await res.json();

        if (!this.connected) {
          this.connected = true;
          this.emit("state", "connected");
        }

        for (const m of data.messages) this.emit("message", m);
        this.lastId = Math.max(this.lastId, data.cursor);
        if (data.presence) this.emit("presence", data.presence);
        this.presenceVersion = data.presenceVersion;
        if (this.groupsVersion !== -1 && data.groupsVersion !== this.groupsVersion) this.emit("groups");
        this.groupsVersion = data.groupsVersion;
      } catch {
        const wasConnected = this.connected;
        this.connected = false;
        this.emit("state", wasConnected ? "reconnecting" : "disconnected");
        await new Promise(resolve => {
          this.wakeUp = resolve;
          setTimeout(resolve, 2000);
        });
        this.wakeUp = null;
      }
    }
  }

  get isConnected() { return this.connected; }

  async send(request) {
    const res = await this.request("/api/messages", { method: "POST", body: JSON.stringify(request) });
    if (!res.ok) throw new Error(`send failed: ${res.status}`);
    return res.json();
  }

  async sync(afterId) {
    const res = await this.request(`/api/messages?after=${afterId}`);
    if (!res.ok) throw new Error(`sync failed: ${res.status}`);
    return res.json();
  }

  reportRoundTrip(ms) {
    this.request("/api/rtt", { method: "POST", body: JSON.stringify({ ms }) }).catch(() => {});
  }
}
