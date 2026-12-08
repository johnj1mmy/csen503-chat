(async () => {
  let port = 5050;
  try { port = (await (await fetch("/api/config")).json()).port; } catch { /* keep default */ }
  const url = `https://${location.hostname}:${port}/`;
  document.getElementById("open-chat").href = url;
  document.getElementById("chat-address").textContent = url;
})();
