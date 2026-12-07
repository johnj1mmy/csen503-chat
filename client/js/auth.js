import { api } from "./api.js";

const SESSION_KEY = "chat.session";
const $ = id => document.getElementById(id);

export function loadSession() {
  try { return JSON.parse(localStorage.getItem(SESSION_KEY)); } catch { return null; }
}

function saveSession(session) {
  try { localStorage.setItem(SESSION_KEY, JSON.stringify(session)); } catch { /* private mode */ }
}

export function clearSession() {
  try { localStorage.removeItem(SESSION_KEY); } catch { /* private mode */ }
}

// Only a 401 means the saved login is bad. If the server is briefly down we keep it.
export async function sessionIsValid(session) {
  if (!session?.token) return false;
  const res = await api("/api/me", { token: session.token });
  return res.status !== 401;
}

export function showLogin(onLoggedIn) {
  $("app").classList.add("hidden");
  $("login").classList.remove("hidden");
  $("username").focus();

  const error = $("login-error");

  async function submit(kind) {
    const username = $("username").value.trim().toLowerCase();
    const password = $("password").value;
    error.textContent = "";
    if (!username || !password) {
      error.textContent = "Enter a username and a password.";
      return;
    }

    setBusy(true);
    const res = await api(kind === "register" ? "/api/register" : "/api/login", {
      method: "POST",
      body: { username, password },
    });
    setBusy(false);

    if (!res.ok) {
      error.textContent = res.data?.error || "That didn't work. Try again.";
      return;
    }

    const session = { username: res.data.username, token: res.data.token };
    saveSession(session);
    $("password").value = "";
    onLoggedIn(session);
  }

  $("login-form").onsubmit = e => {
    e.preventDefault();
    submit("login");
  };
  $("register-btn").onclick = () => submit("register");
}

function setBusy(busy) {
  for (const id of ["login-btn", "register-btn"]) $(id).disabled = busy;
}
