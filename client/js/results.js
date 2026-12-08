const $ = id => document.getElementById(id);
let current = [];

async function refresh() {
  try {
    current = await (await fetch("/api/measurements")).json();
  } catch {
    return;
  }
  $("empty").style.display = current.length ? "none" : "";
  $("rows").replaceChildren(...current.map(m => {
    const tr = document.createElement("tr");
    const cells = [
      new Date(m.atMs).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }),
      m.user, m.label, m.transport, m.messageBytes, m.connectedClients,
      m.n, m.median, m.mean, m.p95, m.min, m.max,
    ];
    for (const c of cells) {
      const td = document.createElement("td");
      td.textContent = c;
      tr.append(td);
    }
    return tr;
  }));
}

// Tab-separated, so it pastes straight into a spreadsheet or table.
$("copy").addEventListener("click", async () => {
  const header = ["Where", "Protocol", "Size (B)", "Clients", "n", "Median ms", "Mean ms", "p95 ms", "Min ms", "Max ms"];
  const lines = [header, ...current.map(m =>
    [m.label, m.transport, m.messageBytes, m.connectedClients, m.n, m.median, m.mean, m.p95, m.min, m.max])];
  try {
    await navigator.clipboard.writeText(lines.map(l => l.join("\t")).join("\n"));
    $("copy").textContent = "Copied";
    setTimeout(() => ($("copy").textContent = "Copy table"), 1500);
  } catch {
    $("copy").textContent = "Copy failed";
  }
});

refresh();
setInterval(refresh, 5000);
