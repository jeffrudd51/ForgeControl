namespace ForgeControl.Services;

/// <summary>
/// The wall display: a full-screen page for a spare tablet or TV. It only shows; there is nothing on it to press by
/// mistake but Full screen. The page itself holds no data: it asks with the key this device got on the phone page.
/// </summary>
public static class WallPage
{
    public const string Path = "/wall";

    public const string Html = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<meta name="theme-color" media="(prefers-color-scheme: dark)" content="#111416">
<meta name="theme-color" media="(prefers-color-scheme: light)" content="#dde1e0">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="mobile-web-app-capable" content="yes">
<link rel="icon" href="/phone/icon.png">
<title>ForgeControl wall display</title>
<style>
:root { --bg: #dde1e0; --card: #f7f8f7; --line: #c6ccca; --ink: #1d2224; --ink2: #525b5d; --amber: #8a5a00; --red: #b3261e; --green: #1f7040;
  --heat: linear-gradient(90deg, #ff4f2b, #ff8a2e, #ffc04a); --big: Bahnschrift, "DIN Condensed", "Roboto Condensed", "sans-serif-condensed", system-ui, sans-serif; }
@media (prefers-color-scheme: dark) { :root { --bg: #111416; --card: #1e2326; --line: #3a4144; --ink: #eeeae0; --ink2: #b4b6b0; --amber: #e9b949; --red: #ff7b72; --green: #7cc594; } }
* { box-sizing: border-box; }
[hidden] { display: none !important; }
html, body { margin: 0; height: 100%; background: var(--bg); color: var(--ink); overflow: hidden; font: 1.9vmin/1.35 Bahnschrift, "Segoe UI", system-ui, -apple-system, Roboto, sans-serif; }
body { display: flex; flex-direction: column; padding: 1.6vmin; gap: 1.4vmin; }
header { display: flex; align-items: baseline; gap: 2vmin; padding: 0 .6vmin; }
#clock { font: 600 6vmin/1 var(--big); font-stretch: condensed; font-variant-numeric: tabular-nums; line-height: 1; }
#date { color: var(--ink2); font-size: 2.4vmin; flex: 1; }
#state { color: var(--red); font-size: 2.2vmin; }
#back { color: var(--ink); text-decoration: none; font-size: 40px; line-height: 48px; width: 48px; text-align: center; align-self: center; margin: -8px 0 -8px -8px; }
#full { font: inherit; color: var(--ink); background: none; border: 1px solid var(--line); border-radius: .4vmin; padding: 1vmin 2vmin; cursor: pointer; }
#grid { flex: 1; min-height: 0; display: grid; gap: 1.4vmin; }
.p { background: var(--card); border-radius: .5vmin; overflow: hidden; display: flex; flex-direction: column; min-width: 0; min-height: 0; border: .2vmin solid var(--line); }
.p.bad { border-color: var(--red); } .p.wait { border-color: var(--amber); } .p.done { border-color: var(--green); }
.cam { flex: 0 1 auto; aspect-ratio: 16 / 9; min-height: 0; background: #000; position: relative; }
.cam img, .cam video { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: contain; }
.cam img:not([src]) { visibility: hidden; }
.cam .none { position: absolute; inset: 0; display: grid; place-items: center; color: #777c86; }
#grid.tall .p { flex-direction: row; align-items: center; } #grid.tall .cam { flex: 0 0 60%; } #grid.tall .txt { flex: 1; min-width: 0; } #grid.tall .top { flex-wrap: wrap; gap: 0 .75em; } #grid.tall .name { flex-basis: 100%; }
.txt { padding: .75em .95em .85em; font-size: calc(1.9vmin * var(--k, 1)); }
.top { display: flex; align-items: baseline; gap: .75em; }
.name { font: 600 1.9em/1.1 var(--big); font-stretch: condensed; flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.st { color: var(--ink2); white-space: nowrap; }
.bad .st { color: var(--red); } .wait .st { color: var(--amber); } .done .st { color: var(--green); }
.job { color: var(--ink); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; margin-top: .3vmin; min-height: 1.35em; }
.big { display: flex; align-items: baseline; gap: 0 .9em; margin-top: .2em; min-height: 3.6em; font-size: 1.2em; flex-wrap: wrap; color: var(--ink2); }
.big b { font: 600 1.9em/1.1 var(--big); font-stretch: condensed; white-space: nowrap; flex-basis: 100%; color: var(--ink); line-height: 1.15; font-variant-numeric: tabular-nums; }
.bar { height: .5em; background: var(--line); overflow: hidden; margin-top: .5em; }
.bar div { height: 100%; background: var(--heat); width: 0; }
.err { color: var(--red); }
.next { color: var(--ink2); margin-top: .4em; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; min-height: 1.35em; }
footer { color: var(--ink2); font-size: 2.2vmin; padding: 0 .6vmin; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
footer b { color: var(--ink); font-weight: 600; }
#msg { flex: 1; display: grid; place-items: center; text-align: center; font-size: 3vmin; color: var(--ink); }
#msg a { color: var(--ink); }
</style>
</head>
<body>
<header><a id="back" href="/phone" aria-label="Back to the phone page" hidden>‹</a><div id="clock"></div><div id="date"></div><div id="state"></div><button id="full" hidden>Full screen</button></header>
<div id="msg">Loading…</div>
<div id="grid" hidden></div>
<footer id="queue"></footer>
<script>
"use strict";
const $ = (s, el = document) => el.querySelector(s);
const esc = s => String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
const key = () => { try { return localStorage.getItem("forgecontrol.phone.key"); } catch { return null; } };
const cards = new Map(), video = new Map();
let failed = 0;
// Opened from the phone page: a way back to it.
$("#back").hidden = location.hash !== "#phone";

async function api(path, body) {
  const r = await fetch(path, { method: body === undefined ? "GET" : "POST", body: body === undefined ? undefined : JSON.stringify(body),
    headers: { "Authorization": "Bearer " + key(), ...(body === undefined ? {} : { "Content-Type": "application/json" }) } });
  if (r.status === 401) throw Object.assign(new Error("not paired"), { pair: true });
  if (!r.ok) throw new Error("The server answered " + r.status);
  return r.json();
}
function say(html) { $("#msg").innerHTML = `<div>${html}</div>`; $("#msg").hidden = false; $("#grid").hidden = true; $("#queue").textContent = ""; }
const PAIR = `This screen isn't paired with ForgeControl yet.<br><br><a href="/phone">Pair it on the phone page</a>, then come back to this address.`;

function tick() {
  const d = new Date();
  $("#clock").textContent = d.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
  $("#date").textContent = d.toLocaleDateString([], { weekday: "long", month: "long", day: "numeric" });
}

// As many across as keeps the pictures biggest on this screen.
function fit(n) {
  const g = $("#grid"), W = g.clientWidth, H = g.clientHeight, vm = Math.min(innerWidth, innerHeight) / 100;
  // Upright: one under the other, the words beside the picture.
  g.classList.toggle("tall", H > W);
  if (H > W) {
    g.style.setProperty("--k", "1.35"); g.style.gridTemplateColumns = "minmax(0, 1fr)";
    g.style.gridTemplateRows = `repeat(${n}, auto)`; g.style.alignContent = "space-evenly";
    return;
  }
  let best = 1, area = 0, spare = 0;
  for (let c = 1; c <= n; c++) {
    const rows = Math.ceil(n / c), w = (W - (c - 1) * 1.4 * vm) / c, h = (H - (rows - 1) * 1.4 * vm) / rows - 21 * vm;
    if (h <= 0) continue;
    const a = Math.min(w, h * 16 / 9);
    if (a > area) { area = a; best = c; spare = h + 21 * vm - a * 9 / 16; }
  }
  g.style.gridTemplateColumns = `repeat(${best}, minmax(0, 1fr))`;
  // Room left under wide pictures goes to bigger words, not to black bars.
  const k = Math.max(1, Math.min(1.9, spare / (21 * vm)));
  g.style.setProperty("--k", k.toFixed(2));
  g.style.gridTemplateRows = k > 1.02 ? `repeat(${Math.ceil(n / best)}, auto)` : `repeat(${Math.ceil(n / best)}, minmax(0, 1fr))`;
  g.style.alignContent = k > 1.02 ? "center" : "stretch";
}

function draw(s, queue) {
  $("#msg").hidden = true; $("#grid").hidden = false;
  for (const [n, c] of cards) if (!s.printers.some(p => p.name === n)) { stop(n); c.remove(); cards.delete(n); }
  for (const p of s.printers) {
    let c = cards.get(p.name);
    if (!c) {
      c = document.createElement("div");
      c.innerHTML = `<div class="cam"><div class="none">No camera picture</div><img alt=""><video muted autoplay playsinline hidden></video></div>
        <div class="txt"><div class="top"><div class="name"></div><div class="st"></div></div><div class="job"></div><div class="big"></div><div class="bar"><div></div></div><div class="next"></div></div>`;
      $("#grid").appendChild(c); cards.set(p.name, c);
    }
    const finished = (s.pending || []).some(j => j.printer === p.name), err = p.error || "";
    c.className = "p " + (!p.online || /error/i.test(p.status) ? "bad" : p.canResume ? "wait" : p.canPause ? "run" : finished ? "done" : "");
    $(".name", c).textContent = p.name;
    $(".st", c).textContent = !p.online ? "Offline" : !p.job && finished ? "Finished" : p.status || "Ready";
    $(".job", c).textContent = p.job || (finished && !p.job ? s.pending.find(j => j.printer === p.name).name : "");
    const pct = Math.round(p.progress <= 1 ? p.progress * 100 : p.progress);
    $(".big", c).innerHTML = p.job ? `<b>${esc(p.eta || pct + "%")}</b>${p.eta ? `<span>${pct}%</span>` : ""}${p.timeLeft ? `<span>${esc(p.timeLeft)}</span>` : ""}` : "";
    $(".bar", c).style.visibility = p.job ? "" : "hidden";
    $(".bar div", c).style.width = (p.progress <= 1 ? p.progress * 100 : p.progress) + "%";
    const next = $(".next", c); next.className = "next" + (err ? " err" : ""); next.textContent = err || (p.nextUp ? "Next: " + p.nextUp.replace(/^Next( up)?:\s*/i, "") : "");
    c.dataset.snap = p.snapshot || "";
    if (p.online && p.snapshot && !video.has(p.name)) live(p, c);
  }
  fit(s.printers.length);
  const waiting = (queue || []).filter(q => q.status === "queued");
  $("#queue").innerHTML = waiting.length ? `<b>Up next (${waiting.length}):</b> ` + waiting.slice(0, 5).map(q => esc(q.project + (q.multiPlate ? " · " + q.plateLabel : "") + (q.for ? " on " + q.for : ""))).join(" &nbsp;•&nbsp; ") : "Nothing waiting in the queue";
}

// ---- live video, through the server; a picture every 2 seconds while there's none ------------------------------
function stop(name) {
  const v = video.get(name); if (!v) return;
  video.delete(name); clearTimeout(v.timer); try { v.pc?.close(); } catch {}
  const c = cards.get(name); if (c) { const e = $("video", c); e.srcObject = null; e.hidden = true; }
}
async function live(p, c) {
  const v = { pc: null, tries: (live.tries?.[p.name] || 0) }; video.set(p.name, v);
  live.tries = live.tries || {};
  const again = () => {
    if (video.get(p.name) !== v) return;
    stop(p.name);
    // Tried again after a while: soon after working video, slower each time it doesn't come.
    live.tries[p.name] = v.worked ? 0 : Math.min(5, v.tries + 1);
    const hold = { timer: setTimeout(() => { if (video.get(p.name) === hold) video.delete(p.name); }, v.worked ? 2000 : 15000 * 2 ** v.tries) };
    video.set(p.name, hold);
  };
  v.timer = setTimeout(again, 20000);
  try {
    if (!window.RTCPeerConnection) throw new Error();
    const post = b => api(`/api/phone/webrtc/${encodeURIComponent(p.name)}`, b), e = $("video", c);
    const offer = await post({ type: "request", iceServers: [], keepAlive: true });
    if (video.get(p.name) !== v) return;
    const pc = v.pc = new RTCPeerConnection({ iceServers: [] });
    pc.ondatachannel = x => { x.channel.onmessage = () => { try { x.channel.send("pong"); } catch {} }; };
    pc.ontrack = x => { e.srcObject = x.streams[0] || new MediaStream([x.track]); e.play().catch(() => {}); };
    pc.onicecandidate = x => { if (x.candidate?.candidate) post({ type: "remote_candidate", id: offer.id, candidates: [{ candidate: x.candidate.candidate, sdpMid: x.candidate.sdpMid, sdpMLineIndex: x.candidate.sdpMLineIndex }] }).catch(() => {}); };
    pc.onconnectionstatechange = () => { if (["failed", "closed", "disconnected"].includes(pc.connectionState)) again(); };
    e.onplaying = () => { if (video.get(p.name) === v) { v.worked = true; clearTimeout(v.timer); e.hidden = false; } };
    await pc.setRemoteDescription({ type: "offer", sdp: offer.sdp });
    const answer = await pc.createAnswer();
    await pc.setLocalDescription(answer);
    await post({ type: "answer", id: offer.id, sdp: answer.sdp });
  } catch { again(); }
}
function snaps() {
  if (document.hidden) return;
  for (const [n, c] of cards) {
    const u = c.dataset.snap, img = $("img", c);
    if (!u || !$("video", c).hidden || c.dataset.busy) continue;
    c.dataset.busy = "1";
    const next = new Image();
    next.onload = () => { img.src = next.src; delete c.dataset.busy; };
    next.onerror = () => { delete c.dataset.busy; };
    next.src = u + (u.includes("?") ? "&t=" : "?t=") + Date.now();
  }
}

async function refresh() {
  if (!key()) { say(PAIR); return; }
  try {
    const [s, q] = await Promise.all([api("/api/phone/status"), api("/api/queue/list")]);
    failed = 0; $("#state").textContent = ""; draw(s, q);
  } catch (e) {
    if (e.pair) { say(PAIR); return; }
    if (++failed >= 3) $("#state").textContent = "Can't reach the server. Trying again…";
  }
}
async function loop() { await refresh(); setTimeout(loop, 3000); }

// Keeps the screen on where the browser allows it (needs https on most); otherwise the device's own setting does.
async function awake() { try { await navigator.wakeLock?.request("screen"); } catch {} }
document.addEventListener("visibilitychange", () => { if (!document.hidden) awake(); });
addEventListener("resize", () => { if (cards.size) fit(cards.size); });
if (document.documentElement.requestFullscreen) {
  const b = $("#full"), show = () => { b.hidden = !!document.fullscreenElement; };
  b.onclick = () => { document.documentElement.requestFullscreen().catch(() => {}); awake(); };
  document.addEventListener("fullscreenchange", () => { show(); setTimeout(() => cards.size && fit(cards.size), 200); });
  show();
}
tick(); setInterval(tick, 1000); setInterval(snaps, 2000); awake(); loop();
</script>
</body>
</html>
""";
}
