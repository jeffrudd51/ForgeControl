namespace ForgeControl.Services;

/// <summary>The phone page's HTML (one file: styles and script inline). See <see cref="PhoneServer"/>.</summary>
public static class PhonePage
{
    public const string Html = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<meta name="theme-color" media="(prefers-color-scheme: dark)" content="#171b1d">
<meta name="theme-color" media="(prefers-color-scheme: light)" content="#dde1e0">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-title" content="ForgeControl">
<link rel="icon" href="/phone/icon.png">
<link rel="apple-touch-icon" sizes="180x180" href="/phone/apple-touch-icon.png">
<title>ForgeControl</title>
<style>
:root {
  --bg: #dde1e0; --card: #f7f8f7; --line: #c6ccca; --edge: #838b89; --ink: #1d2224; --ink2: #525b5d; --ink3: #646d6f;
  --accent: #1d2224; --accent-ink: #f7f8f7; --soft: #e9eceb; --bar: #c6ccca; --nav: #edefee; --pic: #c9cfce;
  --green: #1f7040; --amber: #8a5a00; --red: #b3261e; --flange: #363f42; --flange2: #7a8488; --hub: #50595d;
  --heat: linear-gradient(90deg, #ff4f2b, #ff8a2e, #ffc04a);
  --big: Bahnschrift, "DIN Condensed", "Roboto Condensed", "sans-serif-condensed", system-ui, sans-serif;
}
@media (prefers-color-scheme: dark) {
  :root {
    --bg: #171b1d; --card: #23282b; --line: #3a4144; --edge: #6b716f; --ink: #eeeae0; --ink2: #b4b6b0; --ink3: #979b96;
    --accent: #eeeae0; --accent-ink: #191d1f; --soft: #2b3134; --bar: #3a4144; --nav: #191d1f; --pic: #42474a;
    --green: #7cc594; --amber: #e9b949; --red: #ff7b72; --flange: #363f42; --flange2: #7a8488; --hub: #50595d;
  }
}
* { box-sizing: border-box; -webkit-tap-highlight-color: transparent; }
[hidden] { display: none !important; }
html, body { margin: 0; background: var(--bg); color: var(--ink);
  font: 15px/1.4 Bahnschrift, "Segoe UI Variable Text", "Segoe UI", system-ui, -apple-system, Roboto, sans-serif; -webkit-text-size-adjust: 100%; }
main { max-width: 640px; margin: 0 auto; padding: max(12px, env(safe-area-inset-top)) 16px calc(84px + env(safe-area-inset-bottom)); }
header { display: flex; align-items: center; gap: 10px; padding: 6px 2px 12px; }
header img { width: 28px; height: 28px; border-radius: 3px; }
header h1 { font: 600 30px/1.1 var(--big); font-stretch: condensed; margin: 0; flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
header .sub { color: var(--ink3); font-size: 13px; }
.back { background: none; border: none; color: var(--accent); font-size: 32px; line-height: 1; width: 48px; height: 48px; min-height: 0; padding: 0 0 5px; margin: -6px -8px -6px -14px; flex: none; }
nav { position: fixed; left: 0; right: 0; bottom: 0; background: var(--nav); border-top: 1px solid var(--line); display: flex; justify-content: center; padding-bottom: env(safe-area-inset-bottom); z-index: 5; }
nav a { flex: 1; max-width: 160px; text-align: center; padding: 18px 0 16px; color: var(--ink2); text-decoration: none; font-size: 16px; position: relative; }
nav a.on { color: var(--ink); }
nav a.on::before, nav a.on::after { content: ""; position: absolute; left: 14%; right: 14%; height: 2px; top: 0; background: var(--heat); }
nav a.on::after { top: 3px; }
nav .badge { display: inline-block; min-width: 18px; padding: 0 5px; border-radius: 2px; background: var(--accent); color: var(--accent-ink); font-size: 11px; margin-left: 3px; }
.card { background: var(--card); border: 1px solid var(--line); border-radius: 4px; padding: 14px; margin-bottom: 14px; }
.row { display: flex; align-items: center; gap: 8px; }
.name { font: 600 25px/1.15 var(--big); font-stretch: condensed; flex: 1; min-width: 0; }
.pill { font-size: 15px; color: var(--ink2); white-space: nowrap; }
.pill.paused { color: var(--amber); font-weight: 600; } .pill.error, .pill.offline { color: var(--red); }
.camrow { display: flex; align-items: center; gap: 14px; margin: 4px 0 -4px; color: var(--ink2); font-size: 14px; }
.camrow button { min-height: 40px; padding: 0; border: 0; background: none; color: var(--ink2); font-weight: 400; text-decoration: underline; text-underline-offset: 4px; text-decoration-color: var(--edge); }
.camrow button.on { padding: 0 12px; min-height: 32px; background: var(--accent); color: var(--accent-ink); text-decoration: none; }
.cam { position: relative; margin: 8px -14px 12px; background: #000; aspect-ratio: 16 / 9; overflow: hidden; }
.cam img:not([src]), img[data-k]:not([src]) { visibility: hidden; }
.cam img, .cam video { width: 100%; height: 100%; object-fit: contain; display: block; position: absolute; inset: 0; }
.cam .none { position: absolute; inset: 0; display: grid; place-items: center; color: #aaa; font-size: 13px; }
.job { font-weight: 600; font-size: 17px; margin-top: 2px; overflow-wrap: anywhere; }
.done { font: 600 34px/1.15 var(--big); font-stretch: condensed; margin-top: 2px; }
.done:empty { display: none; }
.muted { color: var(--ink2); font-size: 13px; }
.faint { color: var(--ink3); font-size: 13px; }
.bar { height: 7px; background: var(--bar); overflow: hidden; margin: 10px 0 6px; }
.bar > div { height: 100%; background: var(--heat); }
.stats { display: flex; flex-wrap: wrap; gap: 4px 14px; font-size: 13px; color: var(--ink2); }
.stats b { color: var(--ink); font-weight: 600; }
.tools { display: grid; grid-template-columns: repeat(2, 1fr); margin: 12px -14px 0; border-top: 1px solid var(--line); }
.tool { display: flex; align-items: center; gap: 11px; padding: 10px 8px 10px 12px; min-width: 0; border-bottom: 1px solid var(--line); }
.tool:nth-child(odd) { border-right: 1px solid var(--line); }
.tool.active { background: var(--soft); }
.tool > div { min-width: 0; }
.spool { flex: none; display: block; overflow: visible; }
.spool .edge { fill: var(--flange2); } .spool .wall { fill: var(--flange); } .spool .hub { fill: var(--hub); }
.spool .wound { stroke: var(--flange2); stroke-width: 2.5; } .spool .rim { stroke: var(--flange2); stroke-width: 4; }
.spool .turns { fill: none; stroke: #808080; stroke-opacity: .4; stroke-width: 2.5; }
.spool .none { fill: none; stroke: var(--flange2); stroke-width: 4; stroke-dasharray: 11 9; }
.active .spool { filter: drop-shadow(0 0 5px rgba(255,138,46,.65)); } .active .spool .rim { stroke: #ff8a2e; stroke-width: 7; }
.tool .t { font-size: 12px; color: var(--ink3); }
.tool .temp { font: 600 23px/1.1 var(--big); font-stretch: condensed; }
.tool .fil { font-size: 13px; color: var(--ink2);
  white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.dot { width: 10px; height: 10px; border-radius: 50%; flex: none; display: inline-block; box-shadow: inset 0 0 0 1px rgba(127,127,127,.5); }
.dots { display: flex; gap: 3px; }
.buttons { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 12px; }
button, select, input[type=search] { font: inherit; border-radius: 3px; border: 1px solid var(--edge); background: var(--bg); color: var(--ink); }
button { background: none; font-weight: 600; padding: 10px 14px; min-height: 44px; cursor: pointer; }
button.primary { background: var(--accent); color: var(--accent-ink); border-color: transparent; }
button.danger { color: var(--red); }
button.armed { background: var(--red); color: #fff; border-color: transparent; }
button:disabled { opacity: .45; cursor: default; }
.grow { flex: 1; }
.buttons:not(:has(> :not([hidden]))) { display: none; }
.next, .ace { margin-top: 12px; padding: 10px 12px; border-radius: 3px; background: var(--soft); }
.err { color: var(--red); font-size: 13px; margin-top: 8px; }
.ok { color: var(--green); }
.warn { color: var(--amber); }
.q { display: flex; gap: 10px; align-items: center; padding: 8px 0; border-top: 1px solid var(--line); }
.q:first-child { border-top: none; }
.thumb { width: 48px; height: 48px; background: var(--pic); flex: none; object-fit: contain; }
.q .main { flex: 1; min-width: 0; }
.title { font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.filters { display: flex; gap: 8px; margin-bottom: 12px; }
.filters input { flex: 1; min-width: 0; padding: 10px 12px; }
.filters select { padding: 10px 8px; max-width: 45%; }
.grid { display: grid; grid-template-columns: repeat(2, 1fr); gap: 10px; }
.tile { background: var(--card); border: 1px solid var(--line); border-radius: 4px; overflow: hidden; text-decoration: none; color: inherit; display: block; }
.tile .pic { aspect-ratio: 1; background: var(--pic); display: block; width: 100%; object-fit: contain; }
.tile .txt { padding: 8px 10px 10px; }
.tile .title { font-size: 14px; }
.hero { width: 100%; aspect-ratio: 4 / 3; object-fit: contain; background: var(--pic); border-radius: 3px; display: block; margin-bottom: 12px; }
.chatwrap { max-width: 820px; margin: 0 auto; display: flex; flex-direction: column; min-height: calc(100vh - 150px - env(safe-area-inset-bottom)); }
#chat { flex: 1; display: flex; flex-direction: column; gap: 8px; padding-bottom: 8px; }
.msg { padding: 10px 12px; border-radius: 4px; max-width: 88%; white-space: pre-wrap; overflow-wrap: anywhere; }
.msg.you { align-self: flex-end; background: var(--accent); color: var(--accent-ink); border-bottom-right-radius: 4px; }
.msg.claude { align-self: flex-start; background: var(--card); border: 1px solid var(--line); border-bottom-left-radius: 4px; }
.msg code { font: 13px ui-monospace, Consolas, monospace; background: var(--soft); padding: 0 4px; border-radius: 4px; }
.msg.you code { background: rgba(255,255,255,.2); }
.msg .ph { font-size: 12px; opacity: .85; margin-top: 4px; }
.step { font-size: 13px; color: var(--ink3); padding: 0 4px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.step.failed { color: var(--red); }
.note { font-size: 13px; color: var(--ink3); text-align: center; }
.note.error { color: var(--red); }
.ask { border-color: var(--amber); margin: 0; }
.ask pre { font: 12px ui-monospace, Consolas, monospace; background: var(--soft); padding: 8px; border-radius: 3px; white-space: pre-wrap;
  overflow-wrap: anywhere; max-height: 220px; overflow: auto; margin: 8px 0 0; }
.composer { position: sticky; bottom: calc(62px + env(safe-area-inset-bottom)); background: var(--bg); padding: 8px 0 4px; border-top: 1px solid var(--line); }
.composer .row { align-items: flex-end; }
.composer textarea { flex: 1; min-width: 0; font: inherit; padding: 10px 12px; border-radius: 3px; border: 1px solid var(--line);
  background: var(--card); color: var(--ink); resize: none; max-height: 160px; }
.pick { display: grid; place-items: center; width: 44px; height: 44px; border-radius: 3px; background: var(--soft); border: 1px solid var(--line);
  font-size: 20px; cursor: pointer; flex: none; }
.chatpics { display: flex; gap: 6px; flex-wrap: wrap; }
.chatpics:not(:empty) { margin-bottom: 8px; }
.chatpics div { position: relative; }
.chatpics img { width: 64px; height: 64px; object-fit: cover; border-radius: 3px; display: block; }
.chatpics button { position: absolute; top: -6px; right: -6px; min-height: 0; padding: 0; width: 22px; height: 22px; border-radius: 50%; font-size: 12px; }
.chatfoot { margin-top: 4px; }
.chatfoot button { min-height: 32px; padding: 4px 10px; font-weight: 400; font-size: 13px; }
.plate { display: flex; gap: 10px; align-items: center; padding: 10px 0; border-top: 1px solid var(--line); color: inherit; text-decoration: none; }
.plate:first-child { border-top: none; }
.plate .thumb { width: 64px; height: 64px; }
.chev { color: var(--ink3); font-size: 20px; }
.seg { display: flex; gap: 8px; flex-wrap: wrap; }
.seg button { flex: 1; font-weight: 600; text-align: left; padding: 10px 12px; }
.seg button.on { background: var(--accent); color: var(--accent-ink); border-color: var(--accent); }
.seg .s { display: block; font-size: 13px; font-weight: 400; opacity: .8; }
.check { display: flex; gap: 10px; align-items: flex-start; padding: 8px 0; border-top: 1px solid var(--line); font-size: 14px; }
.check:first-child { border-top: none; }
.check .h { font-weight: 600; width: 28px; flex: none; }
.check .v { margin-left: auto; text-align: right; font-size: 13px; max-width: 45%; }
label.bed { display: flex; align-items: center; gap: 10px; padding: 12px 0 4px; font-weight: 600; }
label.bed input { width: 22px; height: 22px; accent-color: var(--accent); }
h2 { font-size: 20px; font-weight: 600; margin: 6px 0 10px; }
.pair { max-width: 360px; margin: 10vh auto 0; text-align: center; }
.pair img { width: 64px; height: 64px; border-radius: 4px; }
.pair input { width: 100%; font: inherit; font-size: 28px; letter-spacing: 8px; text-align: center; padding: 10px;
  border-radius: 3px; border: 1px solid var(--line); background: var(--card); color: var(--ink); margin: 14px 0 8px; }
.pair input.name { font-size: 16px; letter-spacing: 0; }
.pair button { width: 100%; margin-top: 8px; }
.banner { text-align: center; color: var(--ink2); padding: 40px 10px; }
.toast { position: fixed; left: 16px; right: 16px; bottom: calc(76px + env(safe-area-inset-bottom)); max-width: 608px; margin: 0 auto;
  background: var(--ink); color: var(--bg); padding: 12px 14px; border-radius: 3px; font-weight: 600; z-index: 8; }
.tools .tool[data-h] { cursor: pointer; }
.tool .g { font-size: 13px; color: var(--ink3); }
select.wide { width: 100%; padding: 10px 8px; margin-top: 4px; }
input.wide { width: 100%; box-sizing: border-box; font: inherit; padding: 10px 12px; border-radius: 3px; border: 1px solid var(--line); background: var(--soft); color: var(--ink); }
.qbtns { display: flex; gap: 6px; margin-top: 6px; flex-wrap: wrap; }
.qbtns button { min-height: 36px; padding: 6px 10px; font-size: 13px; }
.qbtns select { min-height: 36px; padding: 4px 6px; font-size: 13px; max-width: 160px; }
.skipmap { width: 100%; aspect-ratio: 1; max-height: 46vh; background: var(--soft); border-radius: 3px; display: block; margin-top: 8px; }
.skipmap .bed { fill: none; stroke: var(--line); }
.skipmap polygon { fill: var(--card); stroke: var(--ink3); stroke-width: 1; vector-effect: non-scaling-stroke; }
.skipmap polygon.cur { fill: rgba(46,184,114,.38); stroke: var(--green); }
.skipmap polygon.gone { fill: var(--bar); stroke: var(--ink3); opacity: .55; }
.skipmap polygon.pick { stroke: var(--accent); stroke-width: 2.5; }
.skipmap line { stroke: var(--ink2); stroke-width: 1.2; vector-effect: non-scaling-stroke; }
.sklist { margin-top: 10px; max-height: 160px; overflow: auto; }
.skrow { display: flex; align-items: center; gap: 8px; width: 100%; text-align: left; background: var(--soft); border: 1px solid var(--line); border-radius: 3px; margin-top: 6px; padding: 8px 10px; min-height: 40px; font-weight: 500; }
.skrow.on { border-color: var(--accent); box-shadow: inset 0 0 0 1px var(--accent); }
.skrow.gone { opacity: .55; }
.skrow .st { margin-left: auto; font-size: 12px; color: var(--ink2); }
.pend { display: flex; gap: 10px; align-items: center; }
.pend input { flex: 1; min-width: 0; font: inherit; padding: 10px 12px; border-radius: 3px; border: 1px solid var(--line); background: var(--soft); color: var(--ink); }
/* The filament sheet: slides up over the page. */
.shade { position: fixed; inset: 0; background: rgba(0,0,0,.45); z-index: 6; display: flex; align-items: flex-end; justify-content: center; }
.sheet { background: var(--card); width: 100%; max-width: 560px; max-height: 92vh; overflow: auto; border-radius: 4px 4px 0 0;
  padding: 16px 16px calc(16px + env(safe-area-inset-bottom)); }
.sheet label { display: block; font-size: 13px; color: var(--ink2); margin-top: 10px; }
.sheet input[type=text], .sheet select { width: 100%; font: inherit; padding: 10px 12px; border-radius: 3px; border: 1px solid var(--line);
  background: var(--soft); color: var(--ink); margin-top: 4px; }
.swatches { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 6px; align-items: center; }
.sw { width: 34px; height: 34px; border-radius: 50%; border: 2px solid var(--line); padding: 0; min-height: 0; }
.sw.on { border-color: var(--accent); box-shadow: 0 0 0 2px var(--accent); }
.swatches input[type=color] { width: 44px; height: 36px; border: 1px solid var(--line); border-radius: 3px; background: var(--soft); padding: 2px; }
.mv { font-size: 13px; padding: 4px 0; }
.more { display: flex; flex-wrap: wrap; gap: 8px; }
.more a { flex: 1 1 40%; text-align: center; padding: 11px 8px; border-radius: 3px; border: 1px solid var(--edge); color: var(--ink); text-decoration: none; font-weight: 600; white-space: nowrap; }
.jrpic { width: calc(100% + 28px); margin: -14px -14px 10px; aspect-ratio: 16 / 9; object-fit: cover; border-radius: 4px 4px 0 0; background: var(--soft); display: block; }
.thumb-on { border-color: var(--accent); box-shadow: inset 0 0 0 1px var(--accent); }
#fxText { width: 100%; font: inherit; padding: 10px 12px; margin: 10px 0 6px; border-radius: 3px; border: 1px solid var(--line); background: var(--soft); color: var(--ink); resize: vertical; }
.mkpic { position: relative; background: var(--card); border: 1px solid var(--line); border-radius: 4px; aspect-ratio: 4 / 3; display: grid; place-items: center; overflow: hidden; margin-bottom: 8px; text-align: center; padding: 8px; }
.mkpic img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: contain; }
.mkrow { display: flex; align-items: center; gap: 10px; padding: 7px 0; }
.mkrow > span { width: 108px; flex: none; color: var(--ink2); font-size: 14px; }
.mkrow select, .mkrow input { flex: 1; min-width: 0; padding: 9px 10px; }
.mkrow input[type=text] { font: inherit; border-radius: 3px; border: 1px solid var(--line); background: var(--soft); color: var(--ink); }
.mkrow input[type=range] { padding: 0; accent-color: var(--accent); }
.makes { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 12px; }
.make { background: var(--card); border: 1px solid var(--line); border-radius: 4px; overflow: hidden; color: var(--ink); text-decoration: none; padding-bottom: 10px; }
.make img { width: 100%; aspect-ratio: 4 / 3; object-fit: cover; display: block; background: var(--pic); }
.make .mt { font-weight: 600; padding: 8px 10px 2px; } .make .faint { padding: 0 10px; }
.mkrow b { width: 58px; text-align: right; font-size: 13px; }
/* iPad and other wide screens: use the width. */
@media (min-width: 900px) {
  main { max-width: 1280px; padding-left: 24px; padding-right: 24px; }
  #printers:not(.seg), #pending { display: grid; grid-template-columns: repeat(auto-fill, minmax(420px, 1fr)); gap: 0 16px; align-items: start; }
  .grid { grid-template-columns: repeat(auto-fill, minmax(190px, 1fr)); }
  .split { display: grid; grid-template-columns: minmax(0, 5fr) minmax(0, 6fr); gap: 20px; align-items: start; }
  .split .hero { margin-bottom: 0; }
  #queue { max-width: 820px; }
  .toast { max-width: 560px; }
  .shade { align-items: center; }
  .sheet { border-radius: 4px; }
}
</style>
</head>
<body>
<svg width="0" height="0" style="position:absolute" aria-hidden="true"><linearGradient id="spoolLight" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-opacity=".22"/><stop offset=".12" stop-color="#fff" stop-opacity="0"/><stop offset=".27" stop-color="#fff" stop-opacity=".34"/>
  <stop offset=".46" stop-color="#fff" stop-opacity="0"/><stop offset=".55" stop-opacity="0"/><stop offset="1" stop-opacity=".47"/></linearGradient></svg>
<main id="app"><div class="banner">Loading…</div></main>
<nav id="nav" hidden>
  <a href="#printers" data-tab="printers">Printers</a>
  <a href="#library" data-tab="library">Library</a>
  <a href="#queue" data-tab="queue">Queue<span class="badge" id="qbadge" hidden></span></a>
  <a href="#slice" data-tab="slice">Slice</a>
  <a href="#claude" data-tab="claude">Claude</a>
</nav>
<div class="toast" id="toast" hidden></div>
<script>
"use strict";
const $ = (s, el = document) => el.querySelector(s);
const esc = s => String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
const KEY = "forgecontrol.phone.key";
function getKey() { try { return localStorage.getItem(KEY); } catch { return null; } }
function setKey(k) { try { k ? localStorage.setItem(KEY, k) : localStorage.removeItem(KEY); } catch {} }
const idOf = name => "p-" + name.replace(/[^\w-]/g, "_");
const dur = s => !s ? "" : s >= 3600 ? `${Math.floor(s / 3600)}h ${String(Math.round(s % 3600 / 60)).padStart(2, "0")}m` : `${Math.max(1, Math.round(s / 60))}m`;

let status = null, queue = [], projects = null, live = {}, armed = {}, busy = {}, notice = {}, pics = {}, rtc = {}, snapTick = Date.now();
let statusTimer = 0, queueTimer = 0, snapTimer = 0, view = "";

async function api(path, body) {
  const r = await fetch(path, {
    method: body === undefined ? "GET" : "POST",
    headers: { "Authorization": "Bearer " + getKey(), ...(body === undefined ? {} : { "Content-Type": "application/json" }) },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (r.status === 401) { setKey(null); stopTimers(); showPair("This phone isn't paired with the server any more. Pair it again."); throw new Error("not paired"); }
  const j = await r.json().catch(() => ({}));
  if (!r.ok) throw new Error(j.error || ("The server answered " + r.status));
  return j;
}

function toast(msg, ms = 3500) {
  const t = $("#toast"); t.textContent = msg; t.hidden = false;
  clearTimeout(toast.t); toast.t = setTimeout(() => { t.hidden = true; }, ms);
}

// Pictures from the Library need the phone's key: fetched once, kept as blob URLs.
const picQueue = []; let picBusy = 0;
function pic(folder, rel) {
  const k = folder + "|" + rel;
  if (pics[k] !== undefined) return pics[k];
  pics[k] = "";
  picQueue.push([k, folder, rel]); pumpPics();
  return "";
}
async function pumpPics() {
  while (picBusy < 4 && picQueue.length) {
    const [k, folder, rel] = picQueue.shift(); picBusy++;
    (async () => {
      try {
        const r = await fetch(`/api/projects/${encodeURIComponent(folder)}/file?path=${encodeURIComponent(rel.replace(/\\/g, "/"))}`,
                              { headers: { "Authorization": "Bearer " + getKey() } });
        if (r.ok) {
          pics[k] = URL.createObjectURL(await r.blob());
          document.querySelectorAll("img[data-k]").forEach(img => { if (img.dataset.k === k) img.src = pics[k]; });
        }
      } catch {}
      picBusy--; pumpPics();
    })();
  }
}
const picImg = (cls, folder, rel) => { const k = folder + "|" + rel; const u = pic(folder, rel); return `<img class="${cls}" data-k="${esc(k)}" ${u ? `src="${u}"` : ""} alt="">`; };

// ---- pairing ----------------------------------------------------------------------------------
function showPair(msg) {
  $("#nav").hidden = true; view = "pair";
  $("#app").innerHTML = `
    <div class="pair">
      <img src="/phone/icon.png" alt="">
      <h1 style="font-size:22px;margin:12px 0 4px">ForgeControl</h1>
      <div class="muted">On the server PC: ⚙ Settings → Server &amp; clients → Set up… → <b>Pair Device</b>, and type the 6-digit code here.</div>
      <input id="code" inputmode="numeric" autocomplete="one-time-code" maxlength="7" placeholder="000000" aria-label="Pairing code">
      <input id="pname" class="name" maxlength="40" placeholder="This phone's name" aria-label="This phone's name">
      <button class="primary" id="pairBtn">Pair this phone</button>
      <div class="err" id="pairErr">${esc(msg || "")}</div>
    </div>`;
  let n = "Phone"; try { n = localStorage.getItem("forgecontrol.phone.name") || n; } catch {}
  $("#pname").value = n;
  $("#pairBtn").onclick = pair;
  $("#code").onkeydown = e => { if (e.key === "Enter") pair(); };
}

async function pair() {
  const code = $("#code").value.replace(/\D/g, "");
  const name = $("#pname").value.trim() || "Phone";
  if (code.length !== 6) { $("#pairErr").textContent = "The code has 6 digits."; return; }
  $("#pairBtn").disabled = true; $("#pairErr").textContent = "";
  try {
    const r = await fetch("/api/pair", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ code, name }) });
    const j = await r.json().catch(() => ({}));
    if (!r.ok) throw new Error(j.error || "Pairing didn't work.");
    setKey(j.key);
    try { localStorage.setItem("forgecontrol.phone.name", name); } catch {}
    start();
  } catch (e) { $("#pairErr").textContent = e.message; $("#pairBtn").disabled = false; }
}

// ---- timers and routing ---------------------------------------------------------------------------
function stopTimers() { clearInterval(statusTimer); clearInterval(queueTimer); clearInterval(snapTimer); statusTimer = queueTimer = snapTimer = 0; }

function start() {
  if (!getKey()) { showPair(); return; }
  stopTimers();
  $("#nav").hidden = false;
  refresh(); refreshQueue();
  statusTimer = setInterval(refresh, 3000);
  queueTimer = setInterval(refreshQueue, 15000);
  snapTimer = setInterval(() => { snapTick = Date.now(); updateSnapshots(); }, 4000);
  route();
}

window.addEventListener("hashchange", route);
// Back goes to the screen this one belongs to, or to the one before it. The browser's own history isn't enough: a page
// opened again from the home screen has none.
const PARENT = { project: "library", print: "library", journal: "printers", shop: "printers", care: "printers", fix: "journal", make: "printers" };
let trail = [];
function goBack() {
  const [tab, a] = decodeURIComponent(location.hash.slice(1)).split("/");
  trail.pop();
  const before = trail.pop();
  location.replace("#" + (before ?? (tab === "make" && a ? "make" : PARENT[tab] || "printers")));
}
function route() {
  if (!getKey()) return;
  const h = decodeURIComponent(location.hash.slice(1)) || "printers";
  const [tab, a, b] = h.split("/"), here = location.hash.slice(1) || "printers";
  // A tab at the bottom starts over; a screen already on the way here (the phone's own Back) drops what came after it.
  if (["printers", "library", "queue", "claude", "slice"].includes(tab)) trail = [here];
  else { const at = trail.indexOf(here); if (at >= 0) trail.length = at; trail.push(here); }
  document.querySelectorAll("nav a").forEach(x => x.classList.toggle("on", x.dataset.tab === (tab === "project" || tab === "print" ? "library" : tab === "make" ? "slice" : tab === "fix" ? "claude" : ["journal", "care", "shop"].includes(tab) ? "printers" : tab)));
  if (tab !== "printers") stopAllRtc();
  closeSlot(); closeSkip();
  if (tab === "library") showLibrary();
  else if (tab === "project") showProject(a);
  else if (tab === "print") showPrint(a, +b);
  else if (tab === "queue") showQueue();
  else if (tab === "claude") showClaude();
  else if (tab === "slice") showSlice();
  else if (tab === "journal") showJournal();
  else if (tab === "fix") showFix();
  else if (tab === "care") showCare();
  else if (tab === "shop") showShop();
  else if (tab === "make") showMake(a);
  else showPrinters();
  window.scrollTo(0, 0);
}

async function refresh() {
  try {
    status = await api("/api/phone/status");
    const conn = $("#conn"); if (conn) conn.textContent = "";
    if (view === "printers") renderPrinters();
    if (view === "print") renderPrintChoices();
    const b = $("#qbadge"); b.hidden = !status.queued; b.textContent = status.queued || "";
  } catch (e) { const conn = $("#conn"); if (conn) conn.textContent = "Can't reach the server: " + e.message; }
}
async function refreshQueue() { try { queue = await api("/api/queue/list"); if (view === "queue") renderQueue(); } catch {} }

const head = (title, back) => `<header>${back ? `<button class="back" onclick="goBack()" aria-label="Back">‹</button>` : `<img src="/phone/icon.png" alt="">`}
  <h1${back ? ` onclick="goBack()"` : ""}>${esc(title)}</h1><span class="sub">${esc(status?.server || "")}</span></header><div id="conn" class="err" style="margin:-6px 2px 10px"></div>`;

// ---- printers ---------------------------------------------------------------------------------
const stateOf = p => !p.online ? "offline" : p.canResume ? "paused" : p.canPause ? "printing" : /error/i.test(p.status) ? "error" : "idle";
const current = name => status?.printers.find(x => x.name === name);

function showPrinters() {
  view = "printers";
  $("#app").innerHTML = head("ForgeControl") + `<div id="pending"></div><div id="printers">${status ? "" : `<div class="banner">Loading…</div>`}</div>
    ${more}<div id="alerts"></div>
    <div class="faint" style="text-align:center;margin-top:18px">
      <button onclick="forget()" style="min-height:36px;padding:6px 12px;font-weight:400">Unpair this phone</button></div>`;
  if (status) renderPrinters();
}

function renderPrinters() {
  const box = $("#printers"); if (!box) return;
  if (box.querySelector(".banner")) box.innerHTML = "";
  for (const p of status.printers) {
    let card = document.getElementById(idOf(p.name));
    if (!card) { card = document.createElement("div"); card.className = "card"; card.id = idOf(p.name); box.appendChild(card); buildCard(card, p); }
    fillCard(card, p);
  }
  renderAlerts();
  renderPending();
}

// ---- finished prints waiting for Save to Library / Don't save ------------------------------------------
let pendBusy = {}, pendArmed = {}, pendCovers = {};
function renderPending() {
  const box = $("#pending"); if (!box) return;
  const list = status?.pending || [];
  // Built when the list changes only, so a name being typed isn't wiped.
  const key = list.map(j => j.id).join("|");
  if (box.dataset.k !== key) {
    box.dataset.k = key;
    box.innerHTML = list.map(j => `<div class="card" data-id="${esc(j.id)}">
      <div class="pend"><img class="thumb" alt="" hidden>
        <div class="grow" style="min-width:0"><div class="title">✓ Finished on ${esc(j.printer)}</div>
          <div class="muted">${esc(j.name)}${j.printSeconds ? " · " + dur(j.printSeconds) : ""}</div></div></div>
      ${j.reprintOf ? `<div class="muted" style="margin-top:8px">Printed from ${esc(j.reprintOf)}.</div>`
                    : `<div class="pend" style="margin-top:10px"><input class="pname" maxlength="80" aria-label="Name in the Library"></div>`}
      <div class="buttons"><button class="primary grow psave">${j.reprintOf ? "Add to its history" : "Save to Library"}</button>
        <button class="grow pskip">Don't save</button></div>
      <div class="err pmsg"></div></div>`).join("");
    for (const j of list) {
      const card = box.querySelector(`[data-id="${CSS.escape(j.id)}"]`);
      const name = $(".pname", card); if (name) name.value = j.name;
      $(".psave", card).onclick = () => pendingAct(j, "save", card);
      $(".pskip", card).onclick = () => pendingAct(j, "skip", card);
      if (j.hasCover) pendingCover(j.id, $("img", card));
    }
  }
  for (const j of list) {
    const card = box.querySelector(`[data-id="${CSS.escape(j.id)}"]`); if (!card) continue;
    $(".psave", card).disabled = $(".pskip", card).disabled = !!pendBusy[j.id];
    $(".pskip", card).classList.toggle("armed", !!pendArmed[j.id]);
    $(".pskip", card).textContent = pendArmed[j.id] ? "Tap again: not saved" : "Don't save";
  }
}

async function pendingCover(id, img) {
  if (pendCovers[id]) { img.src = pendCovers[id]; img.hidden = false; return; }
  try {
    const r = await fetch(`/api/pending/${encodeURIComponent(id)}/cover`, { headers: { "Authorization": "Bearer " + getKey() } });
    if (r.ok) { pendCovers[id] = URL.createObjectURL(await r.blob()); img.src = pendCovers[id]; img.hidden = false; }
  } catch {}
}

async function pendingAct(j, action, card) {
  if (action === "skip" && !pendArmed[j.id]) {
    pendArmed[j.id] = setTimeout(() => { pendArmed[j.id] = 0; renderPending(); }, 5000); renderPending(); return;
  }
  clearTimeout(pendArmed[j.id]); pendArmed[j.id] = 0;
  const name = ($(".pname", card)?.value || j.name).trim();
  if (action === "save" && !j.reprintOf && !name) { $(".pmsg", card).textContent = "Give it a name."; return; }
  pendBusy[j.id] = true; $(".pmsg", card).textContent = action === "save" ? "Saving (the file comes from the printer first)…" : ""; renderPending();
  try {
    if (action === "save") {
      const r = await api(`/api/pending/${encodeURIComponent(j.id)}/save`,
        j.reprintOf ? { mode: "reprint", name: j.name, notes: "", project: j.reprintOf } : { mode: "new", name, notes: "", project: null });
      toast(r.message || "Saved."); projects = null;
    } else { await api(`/api/pending/${encodeURIComponent(j.id)}/discard`, {}); toast("Not saved."); }
  } catch (e) { $(".pmsg", card).textContent = e.message; }
  pendBusy[j.id] = false;
  await refresh();
}

// Phone alerts come through the ntfy app. Android subscribes from a link; on iPhone the topic is added by hand.
function renderAlerts() {
  const box = $("#alerts"); if (!box) return;
  const a = status?.alerts;
  const key = a ? a.server + "/" + a.topic : "";
  if (box.dataset.k === key) return;
  box.dataset.k = key;
  if (!a) { box.innerHTML = ""; return; }
  const ios = /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
  const dflt = a.server === "ntfy.sh";
  box.innerHTML = `<div class="card"><div class="name">🔔 Alerts on this phone</div>
    <div class="muted" style="margin-top:4px">Get a notification when a print finishes, fails or needs you, even with this page closed.
      Install the free <b>ntfy</b> app first.</div>
    ${ios
      ? `<ol class="muted" style="padding-left:20px;margin:10px 0 0">
           <li>In ntfy, tap <b>+</b>.</li>
           <li>Paste the topic${dflt ? "" : `, tick <b>Use another server</b> and type <b>${esc(a.server)}</b>`}, then <b>Subscribe</b>.</li></ol>
         <div class="buttons"><button class="primary grow" id="copyTopic">Copy topic</button></div>`
      : `<div class="buttons"><a class="grow" href="${esc(a.link)}"><button class="primary" style="width:100%">Get alerts in ntfy</button></a>
           <button id="copyTopic">Copy topic</button></div>`}
    <div class="faint" style="margin-top:8px;overflow-wrap:anywhere">Topic: ${esc(a.topic)}</div></div>`;
  $("#copyTopic").onclick = async () => {
    // The page is plain http over Tailscale, where browsers hide navigator.clipboard: fall back to a selected field.
    let ok = false;
    try { if (navigator.clipboard && window.isSecureContext) { await navigator.clipboard.writeText(a.topic); ok = true; } } catch {}
    if (!ok) {
      const t = document.createElement("input"); t.value = a.topic; t.readOnly = true;
      t.style.cssText = "position:fixed;top:0;left:0;opacity:0;font-size:16px";
      document.body.appendChild(t); t.focus(); t.setSelectionRange(0, t.value.length);
      try { ok = document.execCommand("copy"); } catch {}
      t.remove();
    }
    toast(ok ? "Topic copied" : "Couldn't copy: press and hold the topic below to copy it");
  };
}

// A spool at an angle, its filament wound as thick as there is left of it. The same shape as the app's own (Views/Spool.cs).
function spool(color, grams, size) {
  const n = parseFloat(String(grams || "").replace(/[^\d.]/g, "")), left = isNaN(n) ? 1 : Math.max(.03, Math.min(1, n / 1000));
  const c = esc(color || ""), w = 26 + 61 * left, k = .4, back = -56, front = 42, face = 50;
  const disc = (x, r, a) => `<ellipse cx="${x}" cy="0" rx="${r * k}" ry="${r}" ${a}/>`, bow = r => `A${r * k} ${r} 0 0 1`;
  const drum = r => `M${back} ${-r}H${front}${bow(r)} ${front} ${r}H${back}${bow(r)} ${back} ${-r}Z`;
  const svg = s => `<svg class="spool" width="${size}" height="${size}" viewBox="-100 -100 200 200" aria-hidden="true">${s}</svg>`;
  if (!c) return svg(`<g class="none">${disc(back, 94, "")}<path d="M${back + 13} -26H7M${back + 13} 26H7"/>${disc(face, 94, "")}${disc(face, 20, "")}</g>`);
  let turns = "", windows = "";
  for (let x = back + 11; x < front; x += 11) turns += `M${x} ${w}${bow(w)} ${x} ${-w}`;
  for (let i = 0; i < 3; i++) {
    const on = (r, a) => { a = (i * 120 + a) * Math.PI / 180; return `${(face + Math.cos(a) * r * k).toFixed(1)} ${(Math.sin(a) * r).toFixed(1)}`; };
    windows += `M${on(82, -73)}${bow(82)} ${on(82, 13)}L${on(40, 13)}A${40 * k} 40 0 0 0 ${on(40, -73)}Z`;
  }
  const f = 94 * k, plate = `M${face} -94A${f} 94 0 0 1 ${face} 94A${f} 94 0 0 1 ${face} -94Z`;
  return svg(`${disc(back - 8, 94, 'class="edge rim"')}${disc(back, 94, 'class="wall rim"')}<path class="hub" d="${drum(26)}"/>
    <path d="${drum(w)}" fill="${c}" class="wound"/><path d="${turns}" class="turns"/><path d="${drum(w)}" fill="url(#spoolLight)"/>
    ${disc(front, 94, 'class="edge"')}${disc(face, 86, 'class="wall"')}${disc(front + 3, w, `fill="${c}" class="wound"`)}${disc(front + 3, w, 'opacity=".19"')}
    <path class="hub" fill-rule="evenodd" d="${plate}${windows}"/>${disc(face, 94, 'class="rim" fill="none"')}${disc(face, 20, 'class="wall"')}`);
}

function buildCard(card, p) {
  card.innerHTML = `
    <div class="row"><div class="name"></div><span class="pill"></span></div>
    <div class="camrow"><button class="tag"></button><button class="camswitch" hidden></button><button class="light">Light</button></div>
    <div class="cam"><img alt="Camera"><video muted playsinline autoplay hidden></video><div class="none" hidden>No camera</div></div>
    <div class="job"></div><div class="muted jobsub"></div><div class="done"></div>
    <div class="bar"><div></div></div>
    <div class="warn ejecting" style="margin:8px 0" hidden></div>
    <div class="stats"></div>
    <div class="tools"></div>
    <div class="next" hidden><div class="muted nexttext"></div>
      <div class="buttons" style="margin-top:8px"><button class="primary grow startnext">Bed is clear, start next</button></div></div>
    <div class="ace" hidden><div class="muted acetext"></div>
      <div class="buttons" style="margin-top:8px"><button class="grow aceupd">Update firmware</button></div></div>
    <div class="buttons">
      <button class="pause grow">Pause</button><button class="resume grow">Resume</button>
      <button class="cancel danger grow">Cancel</button>
    </div>
    <div class="buttons"><button class="skip grow" hidden>Skip a part…</button></div>
    <div class="err msg"></div>`;
  $(".name", card).textContent = p.name;
  $(".cam img", card).onload = () => { $(".cam img", card).dataset.ok = "1"; $(".cam .none", card).hidden = true; };
  $(".cam", card).onclick = $(".tag", card).onclick = () => { live[p.name] = !live[p.name]; setCam(card, current(p.name)); };
  $(".camswitch", card).onclick = e => {
    e.stopPropagation();
    useUsb(p.name, !useUsb(p.name));
    stopRtc(p.name, card);
    delete $(".cam img", card).dataset.ok;
    $(".cam img", card).removeAttribute("src");
    setCam(card, current(p.name));
  };
  $(".pause", card).onclick = () => act(p.name, "pause");
  $(".resume", card).onclick = () => act(p.name, "resume");
  $(".light", card).onclick = () => act(p.name, "light");
  $(".skip", card).onclick = () => openSkip(p.name);
  $(".cancel", card).onclick = () => {
    if (!armed[p.name]) { armed[p.name] = setTimeout(() => { armed[p.name] = 0; fillCard(card, current(p.name)); }, 5000); fillCard(card, current(p.name)); return; }
    clearTimeout(armed[p.name]); armed[p.name] = 0; act(p.name, "cancel");
  };
  $(".startnext", card).onclick = () => startNext(p.name);
  $(".aceupd", card).onclick = () => aceUpdate(p.name);
  $(".tools", card).onclick = e => { const t = e.target.closest("[data-h]"); if (t) openSlot(p.name, +t.dataset.h); };
  setCam(card, p);
}

// ---- the filament sheet: what's in a toolhead's ACE slot, and loading / unloading it ----------------------
const MATERIALS = ["PLA", "PLA+", "PLA+ 2.0", "PETG", "ABS", "ASA", "TPU", "PLA-CF", "PETG-CF", "PA", "PA-CF", "PC", "PVA"];
const SWATCHES = ["#FFFFFF", "#000000", "#808080", "#C0C0C0", "#E02020", "#FF7A00", "#FFD400", "#22A03C",
                  "#1E88E5", "#3949AB", "#8E24AA", "#F06292", "#8D6E63", "#D4AF37"];
let slotCtx = null;   // { printer, head, color, busy, msg, err }

function openSlot(printer, head) {
  const t = current(printer)?.tools[head]; if (!t) return;
  slotCtx = { printer, head, color: (t.color || "#FFFFFF").toUpperCase(), busy: false, msg: "", err: false, unloadAll: 0 };
  const shade = document.createElement("div");
  shade.className = "shade"; shade.id = "slotShade";
  shade.onclick = e => { if (e.target === shade) closeSlot(); };
  const mats = [...new Set([...(t.type ? [t.type.toUpperCase()] : []), ...MATERIALS])];
  shade.innerHTML = `<div class="sheet" role="dialog" aria-label="Filament">
    <div class="row"><div class="name" id="slTitle"></div><button onclick="closeSlot()" style="min-height:36px;padding:6px 12px">Close</button></div>
    <div class="muted" id="slSub"></div>
    <div class="warn" id="slEject" style="margin-top:8px" hidden></div>
    <label>Material<select id="slMat">${mats.map(m => `<option>${esc(m)}</option>`).join("")}</select></label>
    <label>Brand<input type="text" id="slBrand" placeholder="Generic" autocomplete="off"></label>
    <label>Type<input type="text" id="slSub2" placeholder="Basic, Matte, Silk…" autocomplete="off"></label>
    <label>Color</label>
    <div class="swatches" id="slSw">${SWATCHES.map(c => `<button class="sw" data-c="${c}" style="background:${c}" aria-label="${c}"></button>`).join("")}
      <input type="color" id="slPick" aria-label="Another color"></div>
    <div class="buttons"><button class="primary grow" id="slSave">Save to the slot</button></div>
    <div class="faint" style="margin-top:4px">Tells the printer what's in this slot, as the Filament window on the PC does.</div>
    <h2 style="margin-top:16px">Load and unload</h2>
    <div class="buttons" style="margin-top:0"><button class="grow" id="slLoad"></button><button class="grow" id="slUnload"></button></div>
    <div class="buttons"><button class="grow" id="slAll">Unload all toolheads</button></div>
    <div id="slMoves" style="margin-top:8px"></div>
    <div class="err" id="slMsg"></div>
  </div>`;
  document.body.appendChild(shade);
  $("#slMat").value = (t.type || "PLA").toUpperCase();
  $("#slBrand").value = t.brand || "";
  $("#slSub2").value = t.subtype || "";
  $("#slPick").value = slotCtx.color.toLowerCase();
  $("#slSw").onclick = e => { const b = e.target.closest(".sw"); if (b) { slotCtx.color = b.dataset.c; $("#slPick").value = b.dataset.c.toLowerCase(); fillSlot(); } };
  $("#slPick").oninput = () => { slotCtx.color = $("#slPick").value.toUpperCase(); fillSlot(); };
  $("#slSave").onclick = () => slotAct("save");
  $("#slLoad").onclick = () => slotAct("load");
  $("#slUnload").onclick = () => slotAct("unload");
  $("#slAll").onclick = () => {
    // Every head at once: a second tap.
    if (!slotCtx.unloadAll) { slotCtx.unloadAll = setTimeout(() => { if (slotCtx) { slotCtx.unloadAll = 0; fillSlot(); } }, 5000); fillSlot(); return; }
    clearTimeout(slotCtx.unloadAll); slotCtx.unloadAll = 0; slotAct("unloadall");
  };
  fillSlot();
}

function closeSlot() { $("#slotShade")?.remove(); if (slotCtx) clearTimeout(slotCtx.unloadAll); slotCtx = null; }

// Updated in place every few seconds (the form keeps what's typed).
function fillSlot() {
  if (!slotCtx || !$("#slotShade")) return;
  const p = current(slotCtx.printer), t = p?.tools[slotCtx.head];
  if (!t) { closeSlot(); return; }
  const tn = "T" + slotCtx.head;
  $("#slTitle").textContent = `${p.name} · ${tn}`;
  $("#slSub").textContent = `${t.slotLabel || "ACE slot"} · ${t.slotEmpty ? "no spool detected" : (t.filament || "Unknown filament") + (t.grams ? " · " + t.grams : "")}`;
  document.querySelectorAll("#slSw .sw").forEach(b => b.classList.toggle("on", b.dataset.c === slotCtx.color));
  $("#slEject").hidden = !p.ejectNote; $("#slEject").textContent = p.ejectNote || "";
  const b = slotCtx.busy || !p.online;
  $("#slSave").disabled = b;
  $("#slSave").textContent = slotCtx.busy === "save" ? "Saving…" : "Save to the slot";
  $("#slLoad").textContent = "Load into " + tn; $("#slUnload").textContent = "Unload " + tn;
  $("#slLoad").disabled = b || !p.canMove || t.slotEmpty;
  $("#slUnload").disabled = $("#slAll").disabled = b || !p.canMove;
  $("#slAll").classList.toggle("armed", !!slotCtx.unloadAll);
  $("#slAll").textContent = slotCtx.unloadAll ? "Tap again to unload all" : "Unload all toolheads";
  const moves = p.moves || [];
  $("#slMoves").innerHTML = !p.canMove && p.online ? `<div class="faint">Load and unload work when the print is finished.</div>`
    : moves.map(m => `<div class="mv ${m.status === "failed" ? "err" : m.status === "done" ? "ok" : "muted"}">${
        m.status === "running" ? "▶" : m.status === "waiting" ? "⏱" : m.status === "done" ? "✓" : "⚠"} ${esc(m.label)}${
        m.status === "waiting" ? " · waiting" : m.status === "running" ? "…" : m.error ? ": " + esc(m.error) : ""}</div>`).join("");
  $("#slMsg").className = slotCtx.err ? "err" : "muted";
  $("#slMsg").textContent = slotCtx.msg;
}

async function slotAct(action) {
  const c = slotCtx; if (!c || c.busy) return;
  c.busy = action; c.msg = action === "save" ? "Saving… a filament move that's running finishes first." : ""; c.err = false; fillSlot();
  try {
    await api("/api/phone/slot", { printer: c.printer, head: c.head, action,
      material: $("#slMat").value, brand: $("#slBrand").value, subtype: $("#slSub2").value, color: c.color });
    c.msg = action === "save" ? "Saved. The printer knows what's in this slot now." : action === "unloadall" ? "Unloading every toolhead." : "Added to the printer's moves.";
  } catch (e) { c.msg = e.message; c.err = true; }
  c.busy = false;
  if (slotCtx === c) fillSlot();
  refresh();
}

// The camera: a snapshot every few seconds; tapped, live H.264 video over WebRTC straight from the printer (smooth at
// a fraction of the data), or its MJPEG stream if WebRTC can't connect.
// A USB camera plugged into the printer: picked per printer on this phone, and the printer's own camera whenever the
// USB one isn't there.
function useUsb(name, on) {
  const k = "usbcam:" + name;
  if (on === undefined) return localStorage.getItem(k) === "1";
  if (on) localStorage.setItem(k, "1"); else localStorage.removeItem(k);
}
function camOf(p) {
  const usb = !!p.usbSnapshot && useUsb(p.name);
  return { usb, snapshot: usb ? p.usbSnapshot : p.snapshot, stream: usb ? p.usbStream : p.stream };
}

function setCam(card, p) {
  const img = $(".cam img", card), video = $(".cam video", card), tag = $(".tag", card);
  const sw = $(".camswitch", card), c = camOf(p);
  sw.hidden = !p.usbSnapshot;
  sw.textContent = c.usb ? "Show the built-in camera" : "Show the USB camera";
  // The USB camera went away while it was showing: drop back to the printer's own.
  if (rtc[p.name] && rtc[p.name].usb !== c.usb) stopRtc(p.name, card);
  p = { ...p, snapshot: c.snapshot, stream: c.stream };
  if (!p.snapshot) { img.removeAttribute("src"); $(".cam .none", card).hidden = false; return; }
  if (live[p.name] && !document.hidden) {
    tag.textContent = rtc[p.name]?.playing ? "Stop live video" : rtc[p.name]?.mjpeg ? "Stop live video" : "Connecting…";
    if (!rtc[p.name]) startRtc(card, p);
    return;
  }
  stopRtc(p.name, card);
  tag.textContent = "Live video";
  const next = new Image();
  next.onload = () => { if (!live[p.name]) img.src = next.src; };
  next.onerror = () => { if (!img.dataset.ok) $(".cam .none", card).hidden = false; };
  next.src = p.snapshot + (p.snapshot.includes("?") ? "&t=" : "?t=") + snapTick;
}

async function startRtc(card, p) {
  const video = $(".cam video", card), img = $(".cam img", card), tag = $(".tag", card);
  const usb = camOf(p).usb;
  const s = rtc[p.name] = { pc: null, playing: false, mjpeg: false, usb };
  const fallback = why => {
    if (rtc[p.name] !== s || s.playing || s.mjpeg) return;
    try { s.pc?.close(); } catch {}
    s.mjpeg = true; video.hidden = true; img.src = p.stream; tag.textContent = "Stop live video";
  };
  const timer = setTimeout(() => fallback("timeout"), 12000);
  try {
    if (!window.RTCPeerConnection) throw new Error("no WebRTC");
    const post = b => api(`/api/phone/webrtc/${encodeURIComponent(p.name)}${usb ? "?cam=usb" : ""}`, b);
    const offer = await post({ type: "request", iceServers: [], keepAlive: true });
    if (rtc[p.name] !== s) return;
    const pc = s.pc = new RTCPeerConnection({ iceServers: [] });
    pc.ondatachannel = e => { e.channel.onmessage = () => { try { e.channel.send("pong"); } catch {} }; };
    pc.ontrack = e => { video.srcObject = e.streams[0] || new MediaStream([e.track]); video.play().catch(() => {}); };
    pc.onicecandidate = e => {
      if (e.candidate && e.candidate.candidate)
        post({ type: "remote_candidate", id: offer.id, candidates: [{ candidate: e.candidate.candidate, sdpMid: e.candidate.sdpMid, sdpMLineIndex: e.candidate.sdpMLineIndex }] }).catch(() => {});
    };
    pc.onconnectionstatechange = () => { if (pc.connectionState === "failed") fallback("failed"); };
    video.onplaying = () => { if (rtc[p.name] !== s) return; s.playing = true; clearTimeout(timer); video.hidden = false; tag.textContent = "Stop live video"; };
    await pc.setRemoteDescription({ type: "offer", sdp: offer.sdp });
    const answer = await pc.createAnswer();
    await pc.setLocalDescription(answer);
    await post({ type: "answer", id: offer.id, sdp: answer.sdp });
  } catch { clearTimeout(timer); fallback("error"); }
}

function stopRtc(name, card) {
  const s = rtc[name]; if (!s) return;
  delete rtc[name];
  try { s.pc?.close(); } catch {}
  if (card) { const v = $(".cam video", card); v.srcObject = null; v.hidden = true; }
}
function stopAllRtc() { for (const n of Object.keys(rtc)) { stopRtc(n, document.getElementById(idOf(n))); live[n] = false; } }

function updateSnapshots() {
  if (!status || document.hidden || view !== "printers") return;
  for (const p of status.printers) { const card = document.getElementById(idOf(p.name)); if (card && !live[p.name]) setCam(card, p); }
}

function fillCard(card, p) {
  const st = stateOf(p);
  const pill = $(".pill", card);
  pill.className = "pill " + st;
  pill.textContent = p.online ? (p.status || "Ready") : "Offline";
  $(".job", card).textContent = p.job || (p.online ? "Not printing" : "");
  $(".jobsub", card).textContent = p.jobSub || "";
  $(".bar", card).hidden = !p.job;
  $(".bar > div", card).style.width = Math.round((p.progress || 0) * 100) + "%";
  const stats = [];
  $(".done", card).textContent = p.job ? p.eta || Math.round((p.progress || 0) * 100) + "%" : "";
  if (p.job && p.eta) stats.push(`<span><b>${Math.round((p.progress || 0) * 100)}%</b></span>`);
  if (p.timeLeft) stats.push(`<span>${esc(p.timeLeft)}</span>`);
  if (p.bed) stats.push(`<span>${esc(p.bed)}</span>`);
  if (p.chamber) stats.push(`<span>${esc(p.chamber)}</span>`);
  $(".stats", card).innerHTML = stats.join("");
  const tools = p.online ? p.tools.map((t, h) => `
    <div class="tool${t.active ? " active" : ""}"${t.ace != null ? ` data-h="${h}" role="button" aria-label="${esc(t.label)} filament"` : ""}>
      ${spool(t.color, t.grams, 52)}
      <div><div class="t">${esc(t.label)}</div>
      <div class="temp">${esc(t.temp || "–")}</div>
      <div class="fil">${esc(t.filament || "Empty")}</div>
      ${t.grams ? `<div class="g">${esc(t.grams)}</div>` : ""}</div>
    </div>`).join("") : "";
  // Redrawn only when something changed: a tile replaced mid-tap loses the tap.
  if ($(".tools", card).dataset.drawn !== tools) { $(".tools", card).dataset.drawn = tools; $(".tools", card).innerHTML = tools; }
  $(".ejecting", card).hidden = !p.ejectNote; $(".ejecting", card).textContent = p.ejectNote || "";
  const moving = (p.moves || []).filter(m => m.status === "running" || m.status === "waiting");
  if (moving.length) $(".stats", card).innerHTML += `<span>⇅ ${esc(moving[0].label)}${moving[0].status === "running" ? "…" : " · waiting"}${moving.length > 1 ? ` (+${moving.length - 1})` : ""}</span>`;
  if (slotCtx && slotCtx.printer === p.name) fillSlot();
  const b = busy[p.name] || p.busy;
  $(".pause", card).hidden = !p.canPause; $(".pause", card).disabled = b;
  $(".resume", card).hidden = !p.canResume; $(".resume", card).disabled = b;
  const cancel = $(".cancel", card);
  cancel.hidden = !p.canCancel; cancel.disabled = b;
  cancel.classList.toggle("armed", !!armed[p.name]);
  cancel.textContent = armed[p.name] ? "Tap again to cancel" : "Cancel";
  const light = $(".light", card);
  light.hidden = !p.hasLight; light.disabled = b || !p.online;
  light.classList.toggle("on", !!p.lightOn); light.setAttribute("aria-pressed", !!p.lightOn);
  const skipBtn = $(".skip", card);
  skipBtn.hidden = !p.skip || p.skip.parts.length < 2 || !(p.canPause || p.canResume);
  skipBtn.disabled = b || !p.online;
  if (skipCtx && skipCtx.printer === p.name) fillSkip();
  $(".next", card).hidden = !p.nextUp;
  $(".nexttext", card).textContent = p.nextUp || "";
  $(".startnext", card).disabled = b;
  // MultiACE: "MultiACE 2.01 available" with a button, "Updating firmware…" or a note after it.
  $(".ace", card).hidden = !p.ace;
  $(".acetext", card).textContent = p.ace && p.aceFile && !p.aceBusy ? p.ace + " · " + p.aceFile : (p.ace || "");
  $(".aceupd", card).hidden = !p.aceFile || p.aceBusy;
  $(".aceupd", card).disabled = b || !p.online;
  $(".msg", card).textContent = notice[p.name] || p.error || "";
}

// ---- skip a part of the running print: the plate from above (SVG) and the list; a second tap confirms ------
let skipCtx = null;   // { printer, pick, armed, busy, msg, err, key }

function openSkip(printer) {
  const p = current(printer); if (!p?.skip) return;
  skipCtx = { printer, file: p.skip.file, start: p.skip.start, pick: null, armed: 0, busy: false, msg: "", err: false, key: "" };
  const shade = document.createElement("div");
  shade.className = "shade"; shade.id = "skipShade";
  shade.onclick = e => { if (e.target === shade) closeSkip(); };
  shade.innerHTML = `<div class="sheet" role="dialog" aria-label="Skip a part">
    <div class="row"><div class="name">Skip a part on ${esc(printer)}</div><button onclick="closeSkip()" style="min-height:36px;padding:6px 12px">Close</button></div>
    <div class="muted">Tap a part on the plate or in the list. The rest of the print carries on.</div>
    <div id="skMap"></div>
    <div class="sklist" id="skList"></div>
    <div class="buttons"><button class="primary grow" id="skGo">Skip this part</button></div>
    <div class="faint" style="margin-top:4px">It can't be brought back in this print.</div>
    <div class="err" id="skMsg"></div>
  </div>`;
  document.body.appendChild(shade);
  $("#skGo").onclick = skipGo;
  fillSkip(true);
}

function closeSkip() { if (skipCtx) clearTimeout(skipCtx.armed); $("#skipShade")?.remove(); skipCtx = null; }

function skipArea(pts) {
  let a = 0;
  for (let i = 0; i + 1 < pts.length; i += 2) {
    const j = (i + 2) % pts.length;
    a += pts[i] * pts[j + 1] - pts[j] * pts[i + 1];
  }
  return Math.abs(a) / 2;
}

function skipSvg(sk, pick) {
  const w = Math.max(1, sk.maxX - sk.minX), h = Math.max(1, sk.maxY - sk.minY);
  let out = `<svg class="skipmap" viewBox="0 0 ${w} ${h}" role="img" aria-label="Plate from above"><g transform="translate(0 ${h}) scale(1 -1)">`;
  out += `<rect class="bed" x="0" y="0" width="${w}" height="${h}"/>`;
  // Smallest on top, so a click under overlapping outlines takes the smallest, as on the PC.
  const parts = sk.parts.filter(x => x.points && x.points.length >= 6).slice().sort((a, b) => skipArea(b.points) - skipArea(a.points));
  for (const part of parts) {
    const pts = [];
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (let i = 0; i + 1 < part.points.length; i += 2) {
      const x = part.points[i] - sk.minX, y = part.points[i + 1] - sk.minY;
      pts.push(x.toFixed(2) + "," + y.toFixed(2));
      x0 = Math.min(x0, x); y0 = Math.min(y0, y); x1 = Math.max(x1, x); y1 = Math.max(y1, y);
    }
    const cls = (part.printing ? " cur" : "") + (part.skipped ? " gone" : "") + (part.name === pick ? " pick" : "");
    out += `<polygon data-n="${esc(part.name)}" class="${cls.trim()}" points="${pts.join(" ")}"/>`;
    if (part.skipped) out += `<line x1="${x0}" y1="${y0}" x2="${x1}" y2="${y1}"/><line x1="${x0}" y1="${y1}" x2="${x1}" y2="${y0}"/>`;
  }
  return out + `</g></svg>`;
}

function fillSkip(force) {
  if (!skipCtx || !$("#skipShade")) return;
  const p = current(skipCtx.printer), sk = p?.skip;
  if (!sk || sk.parts.length < 2 || !(p.canPause || p.canResume)
      || sk.file !== skipCtx.file || sk.start !== skipCtx.start) { closeSkip(); return; }   // over, or another print
  if (skipCtx.pick && !sk.parts.some(x => x.name === skipCtx.pick)) skipCtx.pick = null;
  const key = JSON.stringify(sk) + "|" + skipCtx.pick;
  if (force || key !== skipCtx.key) {
    skipCtx.key = key;
    const map = $("#skMap"), list = $("#skList");
    map.innerHTML = skipSvg(sk, skipCtx.pick);
    map.onclick = e => { const n = e.target.closest("polygon[data-n]")?.dataset.n; if (n) pickSkip(n); };
    list.innerHTML = sk.parts.map(x => `<button class="skrow${x.name === skipCtx.pick ? " on" : ""}${x.skipped ? " gone" : ""}" data-n="${esc(x.name)}">
      ${esc(x.label)}<span class="st">${x.skipped ? "skipped" : x.printing ? "printing" : ""}</span></button>`).join("");
    list.onclick = e => { const n = e.target.closest(".skrow")?.dataset.n; if (n) pickSkip(n); };
  }
  const part = sk.parts.find(x => x.name === skipCtx.pick);
  const go = $("#skGo");
  go.disabled = skipCtx.busy || !p.online || !part || part.skipped;
  go.classList.toggle("armed", !!skipCtx.armed);
  go.textContent = skipCtx.armed ? "Tap again to skip" : "Skip this part";
  $("#skMsg").className = skipCtx.err ? "err" : "muted";
  $("#skMsg").textContent = skipCtx.msg;
}

function pickSkip(name) {
  if (!skipCtx) return;
  skipCtx.pick = name; skipCtx.msg = ""; skipCtx.err = false;
  clearTimeout(skipCtx.armed); skipCtx.armed = 0;
  fillSkip(true);
}

async function skipGo() {
  const c = skipCtx; if (!c || c.busy) return;
  const p = current(c.printer), sk = p?.skip, part = sk?.parts.find(x => x.name === c.pick);
  if (!sk || !part || part.skipped) return;
  if (!c.armed) { c.armed = setTimeout(() => { if (skipCtx === c) { c.armed = 0; fillSkip(true); } }, 5000); fillSkip(); return; }
  clearTimeout(c.armed); c.armed = 0; c.busy = true; c.msg = ""; c.err = false; fillSkip();
  try {
    await api("/api/phone/skip", { printer: c.printer, part: part.name, file: c.file, start: c.start });
    c.msg = "Skipped " + part.label + ".";
    refresh();
  } catch (e) { c.msg = e.message; c.err = true; }
  c.busy = false; c.key = "";
  if (skipCtx === c) fillSkip(true);
}

async function act(name, action) {
  busy[name] = true; notice[name] = ""; const card = document.getElementById(idOf(name)); if (card) fillCard(card, current(name));
  try { await api("/api/phone/action", { printer: name, action }); }
  catch (e) { notice[name] = e.message; setTimeout(() => { notice[name] = ""; }, 8000); }
  busy[name] = false; refresh();
}

async function aceUpdate(name) {
  const p = current(name);
  if (!p || !p.aceFile) return;
  if (!confirm(`Update ${name}'s firmware to ${p.aceFile}?\n\n${name} downloads it, installs it and restarts by itself (a few minutes). Only while it's idle.`)) return;
  busy[name] = true; notice[name] = "Starting the firmware update…";
  const card = document.getElementById(idOf(name)); if (card) fillCard(card, current(name));
  try { await api("/api/phone/ace-update", { printer: name, action: "ace-update" }); notice[name] = ""; toast(name + " is updating its firmware."); }
  catch (e) { notice[name] = e.message; setTimeout(() => { notice[name] = ""; }, 8000); }
  busy[name] = false; refresh();
}

async function startNext(name) {
  busy[name] = true; notice[name] = "Starting the next plate (re-slicing first if needed)…";
  const card = document.getElementById(idOf(name)); if (card) fillCard(card, current(name));
  try { await api("/api/runs/next", { printer: name }); notice[name] = ""; toast("Started on " + name + "."); }
  catch (e) { notice[name] = e.message; setTimeout(() => { notice[name] = ""; }, 8000); }
  busy[name] = false; refresh(); refreshQueue();
}

// ---- library ----------------------------------------------------------------------------------
let libSearch = "", libCollection = "";
try { libCollection = localStorage.getItem("forgecontrol.phone.collection") || ""; } catch {}

async function loadProjects(force) {
  if (projects && !force) return projects;
  projects = await api("/api/projects");
  return projects;
}

const proj = folder => projects?.find(x => x.folder === folder);
const plateThumb = (pr, i) => pr.project.plates[i]?.thumbnail || "cover.png";
const colours = list => `<span class="dots">${(list || []).map(c => `<span class="dot" style="background:${esc(c)}"></span>`).join("")}</span>`;

function subtitle(pr) {
  const p = pr.project;
  if (p.plates.length > 1) {
    const printed = new Set((p.history || []).map(h => h.plate)).size;
    return `${p.plates.length} plates · ${printed} printed`;
  }
  const n = (p.history || []).length;
  return n === 0 ? "Not printed yet" : n === 1 ? "Printed once" : `Printed ${n}×`;
}

async function showLibrary() {
  view = "library";
  $("#app").innerHTML = head("Library") + `
    <div class="filters"><input type="search" id="lsearch" placeholder="Search" aria-label="Search the Library">
      <select id="lcoll" aria-label="Collection"></select></div>
    <div id="lib"><div class="banner">Loading…</div></div>`;
  $("#lsearch").value = libSearch;
  $("#lsearch").oninput = () => { libSearch = $("#lsearch").value; renderLibrary(); };
  $("#lcoll").onchange = () => { libCollection = $("#lcoll").value; try { localStorage.setItem("forgecontrol.phone.collection", libCollection); } catch {} renderLibrary(); };
  try { await loadProjects(true); if (view === "library") renderLibrary(); }
  catch (e) { $("#lib").innerHTML = `<div class="banner">${esc(e.message)}</div>`; }
}

function renderLibrary() {
  const all = projects || [];
  const cols = [...new Set(all.flatMap(x => x.project.collections || []))].sort((a, b) => a.localeCompare(b));
  if (libCollection && !cols.includes(libCollection)) libCollection = "";
  $("#lcoll").innerHTML = `<option value="">All projects</option>` + cols.map(c => `<option value="${esc(c)}">${esc(c)}</option>`).join("");
  $("#lcoll").value = libCollection;
  $("#lcoll").hidden = cols.length === 0;
  const q = libSearch.trim().toLowerCase();
  const shown = all.filter(x => (!libCollection || (x.project.collections || []).includes(libCollection))
    && (!q || x.project.name.toLowerCase().includes(q) || (x.project.collections || []).some(c => c.toLowerCase().includes(q))))
    .sort((a, b) => a.project.number - b.project.number);
  $("#lib").innerHTML = shown.length === 0 ? `<div class="banner">${all.length ? "Nothing matches." : "The Library is empty."}</div>`
    : `<div class="grid">${shown.map(x => `
      <a class="tile" href="#${x.project.plates.length > 1 ? "project/" + encodeURIComponent(x.folder) : "print/" + encodeURIComponent(x.folder) + "/0"}">
        ${picImg("pic", x.folder, "cover.png")}
        <div class="txt"><div class="title">#${x.project.number} ${esc(x.project.name)}</div><div class="faint">${esc(subtitle(x))}</div></div>
      </a>`).join("")}</div>`;
}

async function showProject(folder) {
  view = "project";
  $("#app").innerHTML = head("Project", true) + `<div id="pv"><div class="banner">Loading…</div></div>`;
  try { await loadProjects(); } catch (e) { $("#pv").innerHTML = `<div class="banner">${esc(e.message)}</div>`; return; }
  const pr = proj(folder);
  if (!pr) { $("#pv").innerHTML = `<div class="banner">That project isn't in the Library any more.</div>`; return; }
  const p = pr.project;
  $("h1").textContent = `#${p.number} ${p.name}`;
  const printedPlates = new Set((p.history || []).map(h => h.plate));
  $("#pv").innerHTML = `${picImg("hero", folder, "cover.png")}
    <div class="card">${p.plates.map((pl, i) => `
      <a class="plate" href="#print/${encodeURIComponent(folder)}/${i}">
        ${picImg("thumb", folder, plateThumb(pr, i))}
        <div class="grow" style="min-width:0"><div class="title">${esc(pl.name || "Plate " + (i + 1))}</div>
          <div class="faint">${dur(pl.estimatedSeconds)} · ${Math.round(pl.weightG)} g · ${printedPlates.has(i) ? "printed" : "not printed yet"}</div></div>
        ${colours(pl.filaments.map(f => f.color))}<span class="chev">›</span>
      </a>`).join("")}</div>`;
}

// ---- printing a plate ---------------------------------------------------------------------------
let printCtx = null;   // { folder, plate, printer, check, bed, armedAnyway }

async function showPrint(folder, plate) {
  view = "print";
  $("#app").innerHTML = head("Print", true) + `<div id="pr"><div class="banner">Loading…</div></div>`;
  try { await loadProjects(); } catch (e) { $("#pr").innerHTML = `<div class="banner">${esc(e.message)}</div>`; return; }
  const pr = proj(folder);
  if (!pr || !pr.project.plates[plate]) { $("#pr").innerHTML = `<div class="banner">That plate isn't in the Library any more.</div>`; return; }
  const p = pr.project, pl = p.plates[plate], multi = p.plates.length > 1;
  $("h1").textContent = multi ? (pl.name || "Plate " + (plate + 1)) : `#${p.number} ${p.name}`;
  const same = printCtx && printCtx.folder === folder && printCtx.plate === plate;
  printCtx = { folder, plate, printer: same ? printCtx.printer : null, process: same ? printCtx.process : null, check: null, bed: false, anyway: 0 };
  $("#pr").innerHTML = `<div class="split"><div>
    ${picImg("hero", folder, plateThumb(pr, plate))}
    <div class="card">
      ${multi ? `<div class="faint">#${p.number} ${esc(p.name)}</div>` : ""}
      <div class="row" style="margin-top:2px"><div class="grow muted">${dur(pl.estimatedSeconds)} · ${Math.round(pl.weightG)} g</div>${colours(pl.filaments.map(f => f.color))}</div>
    </div></div><div>
    <h2>Printer</h2><div class="seg" id="printers"></div>
    <div id="procBox" hidden><h2 style="margin-top:14px">Print profile</h2>
      <select class="wide" id="proc" aria-label="Print profile"></select>
      <div class="faint" style="margin:4px 2px 0">Another profile re-slices the plate for this print. The Library keeps it as it was.</div></div>
    <div class="card" id="checkCard" style="margin-top:14px" hidden></div>
    <div id="printActions" hidden>
      <label class="bed"><input type="checkbox" id="bed"> The bed is clear</label>
      <div class="buttons"><button class="primary grow" id="printBtn">Print</button><button class="grow" id="queueBtn">Add to queue</button></div>
      <div class="err" id="printErr"></div>
    </div></div></div>`;
  $("#proc").onchange = () => { printCtx.process = $("#proc").value || null; choosePrinter(printCtx.printer); };
  $("#bed").onchange = () => { printCtx.bed = $("#bed").checked; renderPrintButtons(); };
  $("#printBtn").onclick = doPrint;
  $("#queueBtn").onclick = doQueue;
  renderPrintChoices();
  if (!printCtx.printer && status) {
    const free = status.printers.find(x => x.canStart);
    if (free) choosePrinter(free.name);
  } else if (printCtx.printer) choosePrinter(printCtx.printer);
}

function renderPrintChoices() {
  const box = $("#printers"); if (!box || !status || !printCtx) return;
  // The buttons are made once and then updated in place (a button replaced mid-tap loses the tap).
  const names = status.printers.map(x => x.name).join("|");
  if (box.dataset.names !== names) {
    box.dataset.names = names;
    box.innerHTML = status.printers.map(x => `<button data-n="${esc(x.name)}">${esc(x.name)}<span class="s"></span></button>`).join("");
    box.querySelectorAll("button").forEach(b => b.onclick = () => choosePrinter(b.dataset.n));
  }
  box.querySelectorAll("button").forEach(b => {
    const x = current(b.dataset.n); if (!x) return;
    b.classList.toggle("on", x.name === printCtx.printer);
    $(".s", b).textContent = !x.online ? "Offline" : x.canStart ? "Ready" : x.canPause || x.canResume ? "Printing · can queue" : (x.status || "Busy");
  });
  renderPrintButtons();
}

async function choosePrinter(name) {
  printCtx.printer = name; printCtx.check = null; printCtx.anyway = 0;
  renderPrintChoices();
  const card = $("#checkCard"); card.hidden = false; card.innerHTML = `<div class="faint">Checking ${esc(name)}…</div>`;
  $("#printActions").hidden = false; $("#printErr").textContent = "";
  const process = printCtx.process;
  try {
    const c = await api("/api/phone/check", { folder: printCtx.folder, plate: printCtx.plate, printer: name, process });
    if (!printCtx || printCtx.printer !== name || printCtx.process !== process) return;
    printCtx.check = c;
    fillProcesses(c);
    card.innerHTML = `
      <div class="muted" style="margin-bottom:8px">${esc(c.summary)}</div>
      ${c.problem ? `<div class="err" style="margin:0 0 8px">${esc(c.problem)}</div>` : ""}
      ${c.rows.length === 0 ? `<div class="faint">No filament details were saved with this plate.</div>` : c.rows.map(r => `
        <div class="check"><span class="h">T${r.head}</span>
          <div><div><span class="dot" style="background:${esc(r.needColor || "transparent")}"></span> ${esc(r.needType)} <span class="faint">${esc(r.needName)}</span></div>
            <div class="faint">${r.head !== r.tool ? `sliced as T${r.tool} · ` : ""}loaded: ${r.loadedColor ? `<span class="dot" style="background:${esc(r.loadedColor)}"></span> ` : ""}${esc(r.loaded || "nothing")}</div></div>
          <div class="v ${r.ok && !r.verdict.includes("⚠") ? "ok" : "warn"}">${esc(r.verdict)}</div></div>`).join("")}`;
  } catch (e) { card.innerHTML = `<div class="err" style="margin:0">${esc(e.message)}</div>`; }
  renderPrintButtons();
}

// The print profile list: the one it was sliced with first, then your own print profiles (as the PC's Print window).
function fillProcesses(c) {
  const box = $("#procBox"), sel = $("#proc"); if (!box) return;
  const list = c.processes || [];
  const key = (c.sliced || "") + "|" + list.join("|");
  if (sel.dataset.k !== key) {
    sel.dataset.k = key;
    sel.innerHTML = `<option value="">${esc(c.sliced ? c.sliced + " (as sliced)" : "As sliced")}</option>` +
      list.map(n => `<option value="${esc(n)}">${esc(n)}</option>`).join("");
  }
  if (printCtx.process && !list.includes(printCtx.process)) printCtx.process = null;
  sel.value = printCtx.process || "";
  box.hidden = list.length === 0;
}

function renderPrintButtons() {
  const pb = $("#printBtn"), qb = $("#queueBtn"); if (!pb || !printCtx) return;
  const c = printCtx.check, p = current(printCtx.printer);
  const blocked = !c || !!c.problem;
  pb.disabled = blocked || !p?.canStart || !printCtx.bed;
  pb.textContent = printCtx.anyway ? "Tap again to print anyway" : c && c.mismatches > 0 ? `Print (${c.mismatches} don't match)` : "Print";
  pb.classList.toggle("armed", !!printCtx.anyway);
  qb.disabled = blocked;
  $("#bed").disabled = !p?.canStart;
  if (p && !p.canStart && !blocked) $("#printErr").textContent = `${p.name} is busy: Add to queue puts it next in line.`;
  else if ($("#printErr").textContent.endsWith("next in line.")) $("#printErr").textContent = "";
}

async function doPrint() {
  const c = printCtx.check;
  if (c.mismatches > 0 && !printCtx.anyway) {
    printCtx.anyway = setTimeout(() => { printCtx.anyway = 0; renderPrintButtons(); }, 5000);
    renderPrintButtons(); return;
  }
  clearTimeout(printCtx.anyway); printCtx.anyway = 0;
  const name = printCtx.printer;
  $("#printBtn").disabled = $("#queueBtn").disabled = true;
  $("#printErr").textContent = c.action === "Reslice" ? "Re-slicing for " + name + " and starting…" : "Sending to " + name + "…";
  try {
    await api("/api/print", { folder: printCtx.folder, plate: printCtx.plate, printer: name, moves: c.moves, process: printCtx.process });
    toast("Printing on " + name + ".");
    location.hash = "#printers";
  } catch (e) { $("#printErr").textContent = e.message; renderPrintButtons(); }
}

async function doQueue() {
  const c = printCtx.check, name = printCtx.printer;
  $("#printBtn").disabled = $("#queueBtn").disabled = true;
  try {
    const r = await api("/api/queue", { folder: printCtx.folder, plate: printCtx.plate, printer: name, moves: c.moves, process: printCtx.process });
    toast(`Added to ${name}'s queue (${r.waiting} waiting).`);
    refreshQueue();
    goBack();
  } catch (e) { $("#printErr").textContent = e.message; renderPrintButtons(); }
}

// ---- queue ------------------------------------------------------------------------------------
function showQueue() {
  view = "queue";
  $("#app").innerHTML = head("Queue") + `<div class="card" id="queue"><div class="faint">Loading…</div></div>`;
  renderQueue(); refreshQueue();
}

function renderQueue(force) {
  const el = $("#queue"); if (!el) return;
  const waiting = (queue || []).filter(q => q.status !== "done");
  if (!waiting.length) { el.innerHTML = `<div class="faint">Nothing waiting.</div>` + (qErr ? `<div class="err">${esc(qErr)}</div>` : ""); return; }
  // Not redrawn by the timer while a button is armed, a change is on its way or a printer list is open (a redraw mid-tap
  // loses the tap).
  if (!force && (qBusy || Object.keys(qArmed).length || el.contains(document.activeElement) && document.activeElement.tagName === "SELECT")) return;
  const names = (status?.printers || []).map(p => p.name);
  el.innerHTML = waiting.map(q => {
    const k = q.folder + "|" + q.plate;
    const who = q.status === "printing" ? `● Printing on ${esc(q.printer || "")}` : `Waiting for ${esc(q.for || "any free printer")}`;
    // Start now: the printer it waits for, or the first free one of its pool.
    const target = q.status === "queued" ? (q.for ? current(q.for) : (q.poolPrinters || []).map(current).find(p => p?.canStart)) : null;
    const opts = [...new Set([...(q.for ? [] : [""]), ...names])];
    const btns = q.status !== "queued" ? "" : `<div class="qbtns">
        <button data-q="up" data-k="${esc(k)}" aria-label="Move up">▲</button><button data-q="down" data-k="${esc(k)}" aria-label="Move down">▼</button>
        <select data-q="assign" data-k="${esc(k)}" aria-label="Printer">${opts.map(n => `<option value="${esc(n)}"${(q.for || "") === n ? " selected" : ""}>${esc(n || "Any free printer")}</option>`).join("")}</select>
        ${target?.canStart ? `<button data-q="start" data-k="${esc(k)}" data-p="${esc(target.name)}" class="${qArmed[k + "start"] ? "armed" : "primary"}">${qArmed[k + "start"] ? "Bed clear? Tap to start" : "Start on " + esc(target.name)}</button>` : ""}
        <button data-q="remove" data-k="${esc(k)}" class="${qArmed[k + "remove"] ? "armed" : "danger"}">${qArmed[k + "remove"] ? "Tap again to remove" : "Remove"}</button>
      </div>`;
    return `<div class="q" style="align-items:flex-start">${picImg("thumb", q.folder, q.thumb || "cover.png")}
      <div class="main"><div class="title">#${q.number} ${esc(q.project)}${q.multiPlate ? " · " + esc(q.plateLabel) : ""}</div>
      <div class="muted">${who}${q.seconds ? " · " + dur(q.seconds) : ""}</div>${btns}</div>${colours(q.colors)}</div>`;
  }).join("") + `<div class="err" id="qErr">${esc(qErr)}</div>`;
  el.querySelectorAll("button[data-q]").forEach(b => b.onclick = () => queueAct(b.dataset.q, b.dataset.k, b.dataset.p));
  el.querySelectorAll("select[data-q]").forEach(s => s.onchange = () => queueAct("assign", s.dataset.k, s.value || null));
}

let qBusy = false, qArmed = {}, qErr = "";
async function queueAct(action, k, printer) {
  const [folder, plate] = [k.slice(0, k.lastIndexOf("|")), +k.slice(k.lastIndexOf("|") + 1)];
  // Remove and start ask for a second tap (start: the bed has to be clear).
  if (action === "remove" || action === "start") {
    const a = k + action;
    if (!qArmed[a]) {
      Object.values(qArmed).forEach(clearTimeout);
      qArmed = { [a]: setTimeout(() => { qArmed = {}; renderQueue(true); }, 5000) };
      renderQueue(true); return;
    }
    Object.values(qArmed).forEach(clearTimeout); qArmed = {};
  }
  qBusy = true; qErr = "";
  try {
    if (action === "start") { await api("/api/queue/start", { folder, plate, printer }); toast("Started on " + printer + "."); }
    else await api("/api/queue/edit", { action, folder, plate, printer: action === "assign" ? printer : null });
  } catch (e) { qErr = e.message; }
  qBusy = false;
  await refreshQueue(); renderQueue(true); refresh();
}

// ---- Claude: a chat with Claude Code on the server, with photos ------------------------------------------
let chat = null, chatPolling = false, chatPhotos = [], chatNewArmed = 0;
const fine = matchMedia("(pointer: fine)");
const md = s => esc(s).replace(/\*\*(.+?)\*\*/g, "<b>$1</b>").replace(/`([^`\n]+)`/g, "<code>$1</code>")
  .replace(/\[([^\]\n]+)\]\((https?:[^)\s]+)\)/g, "$1");

function showClaude() {
  view = "claude";
  $("#app").innerHTML = head("Claude") + `<div class="chatwrap">
    <div class="faint" style="margin:-4px 2px 12px">Claude runs on ${esc(status?.server || "the server")}, apart from the PC's Claude panel.
      It asks here before it does anything to a printer.</div>
    <div id="chat">${chat ? "" : `<div class="banner">Loading…</div>`}</div>
    <div class="composer">
      <div id="chatPics" class="chatpics"></div>
      <div class="err" id="chatErr" style="margin:0 0 6px"></div>
      <div class="row">
        <label class="pick" aria-label="Add a photo"><b>+</b><input type="file" id="chatFile" accept="image/*" multiple hidden></label>
        <textarea id="chatText" rows="1" placeholder="Ask Claude…" aria-label="Message"></textarea>
        <button class="primary" id="chatSend">Send</button>
      </div>
      <div class="row chatfoot"><span id="chatStatus" class="faint grow"></span>
        <button id="chatStop" hidden>Stop</button><button id="chatNew">New chat</button></div>
    </div></div>`;
  const t = $("#chatText");
  t.oninput = autosize;
  t.onkeydown = e => { if (e.key === "Enter" && !e.shiftKey && !e.isComposing && fine.matches) { e.preventDefault(); sendChat(); } };
  $("#chatSend").onclick = sendChat;
  $("#chatFile").onchange = addPhotos;
  $("#chatStop").onclick = async () => { try { setChat(await api("/api/phone/chat/stop", {})); } catch (e) { $("#chatErr").textContent = e.message; } };
  $("#chatNew").onclick = newChat;
  $("#chat").onclick = answerAsk;
  drawChatPics();
  if (chat) renderChat(true);
  pollChat();
}

function autosize() { const t = $("#chatText"); if (!t) return; t.style.height = "auto"; t.style.height = Math.min(t.scrollHeight + 2, 160) + "px"; }

async function pollChat() {
  if (chatPolling) return;
  chatPolling = true;
  while (view === "claude" && getKey()) {
    try { const v = await api("/api/phone/chat?rev=" + (chat ? chat.rev : 0)); if (view === "claude") setChat(v); }
    catch (e) {
      const s = $("#chatStatus"); if (s) s.textContent = "Can't reach the server: " + e.message;
      await new Promise(r => setTimeout(r, 3000));
    }
  }
  chatPolling = false;
}

function setChat(v) {
  const same = chat && chat.rev === v.rev;
  chat = v;
  if (!same && view === "claude") renderChat();
}

function renderChat(first) {
  const box = $("#chat"); if (!box || !chat) return;
  const atEnd = first || innerHeight + scrollY >= document.documentElement.scrollHeight - 160;
  box.innerHTML = chat.items.length ? chat.items.map(chatItem).join("")
    : `<div class="note">Ask anything about your printers, prints or models. Add a photo of a print to ask what went wrong.</div>`;
  const s = $("#chatStatus");
  if (s) s.textContent = chat.items.some(i => i.kind === "ask" && i.state === "waiting") ? "Claude is waiting for your answer above."
    : chat.busy ? "Claude is working…" : chat.status === "Ready" ? "" : chat.status;
  const stop = $("#chatStop"); if (stop) stop.hidden = !chat.busy;
  if (atEnd) scrollTo(0, document.documentElement.scrollHeight);
}

function chatItem(i) {
  switch (i.kind) {
    case "you": return `<div class="msg you">${md(i.text)}${i.detail ? `<div class="ph">${esc(i.detail)}</div>` : ""}</div>`;
    case "claude": return `<div class="msg claude">${md(i.text)}${i.state === "live" ? " ▍" : ""}</div>`;
    case "tool": return `<div class="step ${i.state === "failed" ? "failed" : ""}">${i.state === "running" ? "⋯" : i.state === "failed" ? "✗" : "✓"} ${esc(i.text)}</div>`;
    case "ask": return `<div class="card ask"><b>${esc(i.text)}</b>${i.detail ? `<pre>${esc(i.detail)}</pre>` : ""}
      ${i.state === "waiting"
        ? `<div class="buttons"><button class="primary" data-ask="${i.id}" data-allow="1">Allow</button><button data-ask="${i.id}" data-allow="0">Deny</button></div>`
        : `<div class="faint" style="margin-top:8px">${i.state === "allowed" ? "✓ Allowed" : i.state === "denied" ? "✗ Denied" : "No longer waiting"}</div>`}</div>`;
    case "error": return `<div class="note error">${esc(i.text)}</div>`;
    default: return `<div class="note">${esc(i.text)}</div>`;
  }
}

async function answerAsk(e) {
  const b = e.target.closest("button[data-ask]"); if (!b) return;
  b.parentElement.querySelectorAll("button").forEach(x => x.disabled = true);
  try { setChat(await api("/api/phone/chat/answer", { id: +b.dataset.ask, allow: b.dataset.allow === "1" })); }
  catch (er) { toast(er.message); b.parentElement.querySelectorAll("button").forEach(x => x.disabled = false); }
}

async function sendChat() {
  const t = $("#chatText"), text = t.value.trim();
  if (!text && !chatPhotos.length) return;
  if (chat?.busy) { $("#chatErr").textContent = "Claude is still working: wait, or tap Stop first."; return; }
  $("#chatSend").disabled = true; $("#chatErr").textContent = "";
  try {
    setChat(await api("/api/phone/chat", { text, photos: chatPhotos }));
    t.value = ""; chatPhotos = []; drawChatPics(); autosize();
    scrollTo(0, document.documentElement.scrollHeight);
  } catch (e) { $("#chatErr").textContent = e.message; }
  $("#chatSend").disabled = false;
}

async function newChat() {
  const b = $("#chatNew");
  if (!chatNewArmed) {
    b.textContent = "Tap again: clear the chat"; b.classList.add("armed");
    chatNewArmed = setTimeout(() => { chatNewArmed = 0; if ($("#chatNew")) { b.textContent = "New chat"; b.classList.remove("armed"); } }, 4000);
    return;
  }
  clearTimeout(chatNewArmed); chatNewArmed = 0;
  b.textContent = "New chat"; b.classList.remove("armed");
  try { setChat(await api("/api/phone/chat/new", {})); } catch (e) { $("#chatErr").textContent = e.message; }
}

// ---- journal, care and shopping -------------------------------------------------------------------------
let jr = { filament: "", show: "", take: 20, page: null }, jrPics = {}, fixPhotos = [], fixEntry = null;
const more = `<div class="card more"><a href="#make">Make something</a><a href="#journal">Print journal</a><a href="#shop">To buy</a><a href="#care">Printer care</a><a href="/wall#phone">Wall display</a></div>`;

async function showJournal() {
  view = "journal";
  $("#app").innerHTML = head("Print journal", true) + `<div style="max-width:820px"><div class="filters">
    <select id="jrFil" aria-label="Filament" style="flex:1;min-width:0"></select>
    <select id="jrShow" aria-label="Which prints"><option value="">All prints</option><option value="good">Good ones</option><option value="bad">Bad ones</option><option value="unrated">No thumb yet</option></select></div>
    <div id="jrList"><div class="banner">Loading…</div></div><div class="err" id="jrErr"></div></div>`;
  $("#jrShow").value = jr.show;
  $("#jrFil").onchange = () => { jr.filament = $("#jrFil").value; jr.take = 20; loadJournal(); };
  $("#jrShow").onchange = () => { jr.show = $("#jrShow").value; jr.take = 20; loadJournal(); };
  await loadJournal();
}
async function loadJournal() {
  try {
    const q = `take=${jr.take}` + (jr.filament ? "&filament=" + encodeURIComponent(jr.filament) : "") + (jr.show ? "&show=" + jr.show : "");
    jr.page = await api("/api/journal?" + q);
    if (view === "journal") drawJournal();
  } catch (e) { const n = $("#jrErr"); if (n) n.textContent = e.message; }
}
function jrShort(e) {
  const s = e.settings, f = [...e.filaments].sort((a, b) => b.grams - a.grams)[0];
  if (!Object.keys(s).length) return "Its file is gone from the printer, so the settings aren't known.";
  return [e.process, s.layer_height && s.layer_height + " mm layers", s.wall_loops && s.wall_loops + (s.wall_loops === "1" ? " wall" : " walls"),
    s.sparse_infill_density && s.sparse_infill_density + " infill", s.outer_wall_speed && s.outer_wall_speed + " mm/s outer walls",
    f?.settings.nozzle_temperature && f.settings.nozzle_temperature + " °C", f?.settings.bed && "bed " + f.settings.bed + " °C"].filter(Boolean).join(" · ");
}
const jrWhen = e => [new Date(e.started).toLocaleString([], { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" }), e.printer, dur(e.seconds),
  e.outcome === "completed" ? "" : e.outcome, e.test ? "test print" : ""].filter(Boolean).join(" · ");
const jrFils = e => e.filaments.map(f => `<span class="dot" style="background:${esc(f.color)}"></span> ${esc(f.preset || f.type)}`).join(" &nbsp;");
function drawJournal() {
  const p = jr.page, sel = $("#jrFil");
  sel.innerHTML = `<option value="">Every filament</option>` + p.filaments.map(n => `<option${n === jr.filament ? " selected" : ""}>${esc(n)}</option>`).join("");
  const lesson = p.lesson ? `<div class="card"><div class="name" style="font-size:15px">What your good ${esc(p.lesson.filament)} prints used</div>
      <div class="faint">From ${p.lesson.good} with a thumb up. It shows what went together, not what caused it.</div>${p.lesson.lines.map(l => `<div style="margin-top:4px">${esc(l)}</div>`).join("")}</div>`
    : p.need > 0 ? `<div class="faint" style="margin:0 2px 12px">Give ${p.need} more good print${p.need === 1 ? "" : "s"} of it a thumb up to see the settings they share.</div>` : "";
  $("#jrList").innerHTML = lesson + (p.entries.map((e, i) => `<div class="card jr" data-i="${i}">
      ${e.picture || e.firstLayerPicture ? `<img class="jrpic" data-jp="${i}" alt="">` : ""}
      <div class="job">${esc(e.title)}</div><div class="faint">${esc(jrWhen(e))}</div>
      <div class="muted" style="margin-top:6px">${jrFils(e)}</div><div class="muted" style="margin-top:4px">${esc(jrShort(e))}</div>
      ${e.firstLayer ? `<div class="faint" style="margin-top:4px">First layer: ${esc(e.firstLayer)}</div>` : ""}
      ${e.note ? `<div style="margin-top:6px">${esc(e.note)}</div>` : ""}
      <div class="buttons"><button data-t="up" class="${e.good === true ? "thumb-on" : ""}" aria-label="Good print">👍</button>
        <button data-t="down" class="${e.good === false ? "thumb-on" : ""}" aria-label="Bad print">👎</button><button class="grow" data-t="fix">Fix my print</button></div></div>`).join("")
    || `<div class="faint">${jr.filament || jr.show ? "None here." : "No prints yet. Every print goes in here when it ends."}</div>`)
    + (p.total > p.entries.length && jr.take < 200 ? `<button id="jrMore" style="width:100%">Show more</button>` : "");
  if ($("#jrMore")) $("#jrMore").onclick = () => { jr.take += 20; loadJournal(); };
  document.querySelectorAll(".jr").forEach(c => {
    const e = p.entries[+c.dataset.i];
    c.querySelectorAll("button[data-t]").forEach(b => b.onclick = async () => {
      if (b.dataset.t === "fix") { fixEntry = e; fixPhotos = []; location.hash = "#fix"; return; }
      const on = b.dataset.t === "up" ? e.good === true : e.good === false;
      try { await api("/api/journal/edit", { id: e.id, good: on ? "none" : b.dataset.t }); await loadJournal(); } catch (x) { toast(x.message); }
    });
    const img = $("img", c); if (img) jrPic(e, img);
  });
}
async function jrPic(e, img) {
  const k = e.id;
  if (!jrPics[k]) try {
    const r = await fetch(`/api/journal/picture?id=${encodeURIComponent(e.id)}&first=${!e.picture}`, { headers: { "Authorization": "Bearer " + getKey() } });
    if (r.ok) jrPics[k] = URL.createObjectURL(await r.blob());
  } catch {}
  if (jrPics[k]) img.src = jrPics[k]; else img.remove();
}

function showFix() {
  if (!fixEntry) { trail.pop(); location.replace("#journal"); return; }
  view = "fix"; const e = fixEntry;
  $("#app").innerHTML = head("Fix my print", true) + `<div style="max-width:820px"><div class="card"><div class="job">${esc(e.title)}</div><div class="faint">${esc(jrWhen(e))}</div>
      <div class="muted" style="margin-top:6px">Claude looks at your photo next to the settings this print used, and suggests one change. Nothing changes until you say yes.</div>
      <div class="buttons"><button id="fxCam" class="grow">Take or pick a photo</button></div><input type="file" id="fxFile" accept="image/*" multiple hidden>
      <div class="chatpics" id="fxPics" style="margin-top:10px"></div>
      <textarea id="fxText" rows="3" maxlength="1000" placeholder="What's wrong with it? (optional)" aria-label="What's wrong with it"></textarea>
      <div class="faint">${e.picture ? "With no photo, Claude gets the camera's picture of it." : "A close, sharp photo in good light helps most."}</div>
      <div class="buttons"><button class="primary grow" id="fxGo">Ask Claude</button></div><div class="err" id="fxErr"></div></div></div>`;
  $("#fxCam").onclick = () => $("#fxFile").click();
  $("#fxFile").onchange = async ev => {
    const files = [...ev.target.files]; ev.target.value = "";
    for (const f of files) { if (fixPhotos.length >= 4) break; try { fixPhotos.push(await shrink(f)); } catch (x) { $("#fxErr").textContent = x.message; } }
    drawFix();
  };
  $("#fxGo").onclick = async () => {
    $("#fxGo").disabled = true; $("#fxErr").textContent = "";
    try { chat = await api("/api/phone/fix", { id: e.id, photos: fixPhotos, text: $("#fxText").value.trim() }); fixPhotos = []; location.hash = "#claude"; }
    catch (x) { $("#fxErr").textContent = x.message; $("#fxGo").disabled = false; }
  };
  drawFix();
}
function drawFix() {
  const box = $("#fxPics"); if (!box) return;
  box.innerHTML = fixPhotos.map((p, i) => `<div><img src="${p}" alt=""><button data-i="${i}" aria-label="Remove photo">✕</button></div>`).join("");
  box.querySelectorAll("button").forEach(b => b.onclick = () => { fixPhotos.splice(+b.dataset.i, 1); drawFix(); });
}

async function showCare() {
  view = "care";
  $("#app").innerHTML = head("Printer care", true) + `<div class="faint" style="margin:0 2px 12px">Turn the printer off and let it cool before you clean or grease anything.</div><div id="care" style="max-width:820px"><div class="banner">Loading…</div></div>`;
  try { drawCare(await api("/api/care")); } catch (e) { $("#care").innerHTML = `<div class="banner">${esc(e.message)}</div>`; }
}
function drawCare(list) {
  const el = $("#care"); if (!el) return;
  el.innerHTML = list.map(p => `<div class="card"><div class="name">${esc(p.name)}</div><div class="faint">${p.known ? `${Math.round(p.hours).toLocaleString()} hours and ${(p.grams / 1000).toFixed(1)} kg printed` : "Not counted yet: it starts once the printer is online."}</div>
    ${p.rows.map(r => `<div class="q"><div class="main"><div style="font-weight:600" class="${r.due ? "warn" : ""}">${esc(r.name)}${r.due ? " · due now" : ""}</div>
      <div class="muted">${esc(r.how)}</div>${r.off ? "" : `<div class="bar"><div style="width:${Math.round(r.fraction * 100)}%"></div></div>`}
      <div class="faint">${esc(r.every)} · ${esc(r.used)} · ${esc(r.last)}</div></div><button data-p="${esc(p.name)}" data-k="${esc(r.key)}">Done</button></div>`).join("")}</div>`).join("");
  el.querySelectorAll("button[data-k]").forEach(b => b.onclick = async () => {
    if (!b.classList.contains("armed")) { b.classList.add("armed"); b.textContent = "Sure?"; setTimeout(() => { b.classList.remove("armed"); b.textContent = "Done"; }, 4000); return; }
    try { toast((await api("/api/care/edit", { printer: b.dataset.p, key: b.dataset.k, do: "done" })).message); drawCare(await api("/api/care")); } catch (e) { toast(e.message); }
  });
}

async function showShop() {
  view = "shop";
  $("#app").innerHTML = head("To buy", true) + `<div id="shop" style="max-width:820px"><div class="banner">Loading…</div></div>`;
  try {
    const l = await api("/api/shopping"), kg = g => g >= 1000 ? (g / 1000).toFixed(1) + " kg" : Math.round(g) + " g";
    $("#shop").innerHTML = `<div class="faint" style="margin:0 2px 12px">${l.plates ? `${l.plates} plate${l.plates === 1 ? "" : "s"} in the queue will use about ${kg(l.needed)}.` : "Nothing is waiting in the queue."}${l.rows.length ? "" : " Every spool has enough."}</div>`
      + l.rows.map(r => `<div class="card"><div class="row"><span class="dot" style="width:22px;height:22px;background:${esc(r.color)}"></span><div class="name">${esc(r.name || r.material)}</div>
        <span class="pill ${r.state === "buy" ? "error" : "paused"}">${r.state === "buy" ? "Buy" : r.state === "soon" ? "Soon" : "Check"}</span></div>
        <div class="muted" style="margin-top:6px">${esc(r.why)}</div>${r.plates.length ? `<div class="faint">For ${esc(r.plates.join(" · "))}</div>` : ""}</div>`).join("");
  } catch (e) { $("#shop").innerHTML = `<div class="banner">${esc(e.message)}</div>`; }
}

// ---- make something ---------------------------------------------------------------------------------------
// The server runs the same makes as the PC: it sends a make's rows and picture, and the page sends back what changed.
let mkGroups = null, mkLast = "", mkIds = {}, mkV = null, mkWait = {}, mkSending = false, mkTimer = 0, mkUrl = null, mkShown = "";
async function showMakeList() {
  view = "makes"; mkV = null;
  $("#app").innerHTML = head("Make something", true) + `<div id="mks"><div class="banner">Loading…</div></div>`;
  try { mkGroups ??= await api("/api/phone/make"); } catch (e) { if ($("#mks")) $("#mks").innerHTML = `<div class="banner">${esc(e.message)}</div>`; return; }
  if (view !== "makes") return;
  $("#mks").innerHTML = mkGroups.map(g => `<h2>${esc(g.heading)}</h2><div class="makes">${g.makes.map(m =>
    `<a class="make" href="#make/${m.kind}"><img src="/phone/make/${esc(m.picture)}" alt="" loading="lazy"><div class="mt">${esc(m.title)}</div><div class="faint">${esc(m.about)}</div></a>`).join("")}</div>`).join("");
}
async function showMake(kind) {
  if (!kind) return showMakeList();
  view = "make"; mkV = null; mkWait = {}; mkShown = ""; clearTimeout(mkTimer);
  $("#app").innerHTML = head("Make something", true) + `<div id="mk"><div class="banner">Loading…</div></div>`;
  let v;
  try {
    if (mkIds[kind]) try { v = await api("/api/phone/make/view?id=" + mkIds[kind]); } catch { delete mkIds[kind]; }
    v ??= await api("/api/phone/make/open", { kind });
  } catch (e) { if (view === "make" && $("#mk")) $("#mk").innerHTML = `<div class="banner">${esc(e.message)}</div>`; return; }
  mkIds[kind] = v.id; mkLast = kind;
  if (view !== "make" || !location.hash.endsWith("/" + kind)) return;
  $("h1").textContent = v.title;
  $("#mk").innerHTML = `<div class="split"><div class="mkside"><div class="mkpic"><img id="mkImg" alt="What it will look like" hidden><span id="mkHint" class="faint"></span></div>
      <div class="muted" id="mkNote" style="margin:0 2px 4px"></div><div class="warn" id="mkWarn" style="margin:0 2px 10px"></div></div>
    <div><div class="faint" style="margin:0 2px 10px">${esc(v.about)}</div><div class="card" id="mkOwn"></div><h2>Print it on</h2><div class="card" id="mkSetup"></div>
    <div class="buttons"><button class="primary grow" id="mkGo">Slice it</button></div>
    <div class="faint" id="mkWhy" style="margin-top:6px"></div><div class="err" id="mkErr"></div></div></div>`;
  $("#mkGo").onclick = mkGo;
  mkDraw(v);
}
function mkDraw(v) {
  if (view !== "make" || !$("#mkOwn")) return;
  mkV = v;
  for (const r of v.rows) {
    const box = $(r.setup ? "#mkSetup" : "#mkOwn");
    let el = document.getElementById("mkr" + r.row);
    if (!el) { el = document.createElement("div"); el.id = "mkr" + r.row; box.appendChild(el); }
    el.hidden = !r.shown;
    // Drawn again only when more than its value changed, so typing and dragging aren't interrupted.
    const sig = JSON.stringify([r.type, r.label, r.enabled, r.choices, r.min, r.max, r.type === "range" ? 0 : r.tip, r.type === "info" || r.type === "file" ? r.value : 0]);
    if (el.dataset.sig !== sig) { el.dataset.sig = sig; el.innerHTML = mkRow(r); mkWire(el, r); }
    const i = $("[data-v]", el);
    if (!i || r.row in mkWait) continue;
    if (r.type === "check") i.checked = r.value === "true";
    else if (i !== document.activeElement || r.type === "pick") { if (i.value !== r.value) i.value = r.value; }
    if (r.type === "range") $("b", el).textContent = mkSay(r, i.value);
    if (r.type === "pick") { const d = $(".dot", el), c = r.choices[+r.value]?.color; if (d) d.style.background = c || "transparent"; }
  }
  $("#mkWarn").textContent = v.warning === v.note ? "" : v.warning;
  $("#mkNote").textContent = v.picture && !$("#mkImg").hidden ? v.note : "";
  $("#mkGo").disabled = !!v.missing || v.slicing;
  $("#mkWhy").textContent = v.slicing ? "It's being sliced: see the Slice tab." : v.missing || "Nothing prints yet: you save it to the Library first, then print it from there.";
  $("#mkImg").style.opacity = v.drawing ? .5 : 1;
  if (mkShown !== v.id + v.picture) mkPicture(v);
  else mkHint(v);
  clearTimeout(mkTimer);
  if (v.drawing) mkTimer = setTimeout(mkPoll, 600);
}
const mkHint = v => { $("#mkHint").textContent = !$("#mkImg").hidden ? "" : v.status || (v.drawing ? "Drawing…" : v.warning || v.note); };
async function mkPicture(v) {
  mkShown = v.id + v.picture;
  const mine = mkShown;
  try {
    const r = await fetch("/api/phone/make/picture?id=" + v.id, { headers: { "Authorization": "Bearer " + getKey() } });
    const b = r.status === 200 ? await r.blob() : null;
    if (mine !== mkShown || view !== "make" || !$("#mkImg")) return;
    if (mkUrl) URL.revokeObjectURL(mkUrl);
    mkUrl = b ? URL.createObjectURL(b) : null;
    $("#mkImg").hidden = !b; if (b) $("#mkImg").src = mkUrl;
    $("#mkNote").textContent = b ? mkV.note : "";
    mkHint(mkV);
  } catch { mkShown = ""; }
}
async function mkPoll() {
  if (view !== "make" || !mkV) return;
  if (mkSending) { mkTimer = setTimeout(mkPoll, 400); return; }
  const id = mkV.id;
  try { const v = await api("/api/phone/make/view?id=" + id); if (mkV?.id === id && !mkSending) mkDraw(v); }
  catch (e) { if (view === "make" && mkV?.id === id) mkFail(e); }
}
// A slider's value as the PC writes it: "35 mm", "0.12 mm", "4".
function mkSay(r, v) { const m = /^-?\d+(?:\.(\d+))?\s*(.*)$/.exec(r.tip || ""); return Number(v).toFixed(m?.[1]?.length || 0) + (m?.[2] ? " " + m[2] : ""); }
function mkRow(r) {
  const off = r.enabled ? "" : " disabled", label = `<span>${esc(r.label)}</span>`;
  if (r.type === "pick") return `<label class="mkrow">${label}${r.choices.some(c => c.color) ? `<i class="dot"></i>` : ""}<select data-v${off}>${r.choices.map((c, i) => `<option value="${i}">${esc(c.text)}</option>`).join("")}</select></label>`;
  if (r.type === "range") return `<label class="mkrow">${label}<input type="range" data-v min="${r.min}" max="${r.max}" step="${r.step || "any"}" value="${r.value}"${off}><b></b></label>`;
  if (r.type === "text") return `<label class="mkrow">${label}<input type="text" data-v maxlength="500" autocomplete="off"${off}></label>`;
  if (r.type === "check") return `<label class="bed" style="font-weight:400"><input type="checkbox" data-v${off}><span>${esc(r.label)}${r.tip ? `<span class="faint" style="display:block">${esc(r.tip)}</span>` : ""}</span></label>`;
  if (r.type === "file") return `<div class="mkrow">${label}<button class="grow" data-b${off}>Choose…</button><input type="file" accept="${esc(r.accept)}" hidden></div><div class="faint" style="margin:0 0 6px;overflow-wrap:anywhere">${esc(r.value)}</div>`;
  if (r.type === "button") return `<div class="buttons" style="margin:4px 0 8px"><button class="grow" data-b${off}>${esc(r.label)}</button></div>`;
  return `<div class="faint" style="margin:2px 0 8px">${esc(r.value)}</div>`;
}
function mkWire(el, r) {
  const i = $("[data-v]", el), b = $("[data-b]", el), f = $("input[type=file]", el);
  if (i) i.oninput = () => {
    if (r.type === "range") $("b", el).textContent = mkSay(r, i.value);
    mkSet(r.row, r.type === "check" ? String(i.checked) : i.value);
  };
  if (f) { b.onclick = () => f.click(); f.onchange = e => { const x = e.target.files[0]; e.target.value = ""; if (x) mkFile(r, b, x); }; }
  else if (b) b.onclick = () => mkSet(r.row, "press");
}
// One message at a time; what changes meanwhile goes in the next one, newest value only.
let mkSoon = 0;
function mkSet(row, value) { mkWait[row] = value; clearTimeout(mkSoon); mkSoon = setTimeout(mkSend, 120); }
async function mkSend() {
  if (mkSending || !mkV || !Object.keys(mkWait).length) return;
  const id = mkV.id, changes = Object.entries(mkWait).map(([row, value]) => ({ row: +row, value }));
  mkWait = {}; mkSending = true; $("#mkErr").textContent = "";
  let v = null, bad = null;
  try { v = await api("/api/phone/make/set", { id, changes }); } catch (e) { bad = e; }
  mkSending = false;
  if (view !== "make" || mkV?.id !== id) return;
  if (bad) mkFail(bad); else mkDraw(v);
  if (Object.keys(mkWait).length) mkSend();
}
const toMake = () => { location.hash = "#make" + (mkLast ? "/" + mkLast : ""); };
function mkFail(e) { if ($("#mkErr")) $("#mkErr").textContent = e.message; }
async function mkFile(r, b, f) {
  const id = mkV.id;
  $("#mkErr").textContent = ""; b.disabled = true; b.textContent = "Sending…";
  try {
    let body = f, name = f.name;
    if (r.accept !== ".stl") {
      // A see-through logo keeps its background see-through; a photo is made smaller first.
      const png = /png|webp|gif|svg/.test(f.type);
      body = await shrinkTo(f, 2600, png); name = (f.name.replace(/\.[^.]*$/, "").replace(/[<>:"\/\\|?*]/g, " ").slice(0, 80).trim() || "photo") + (png ? ".png" : ".jpg");
    }
    const x = await fetch(`/api/phone/make/file?id=${id}&row=${r.row}&name=${encodeURIComponent(name)}`, { method: "POST", headers: { "Authorization": "Bearer " + getKey(), "Content-Type": "application/octet-stream" }, body });
    const j = await x.json().catch(() => ({}));
    if (!x.ok) throw new Error(j.error || "The file didn't arrive.");
    if (view === "make" && mkV?.id === id) mkDraw(j);
  } catch (e) { if (view === "make") mkFail(e); }
  b.disabled = false; b.textContent = "Choose…";
}
async function mkGo() {
  const b = $("#mkGo"); $("#mkErr").textContent = ""; b.disabled = true;
  clearTimeout(mkSoon);
  while (mkSending) await new Promise(r => setTimeout(r, 100));
  await mkSend();
  try { slice = await api("/api/phone/make/start?id=" + mkV.id, {}); location.hash = "#slice"; }
  catch (e) { if ($("#mkErr")) { mkFail(e); b.disabled = false; } }
}

// Photos are made smaller on the phone (longest side 1568 px, JPEG) before they're sent: quicker, and plenty for Claude.
const shrink = async file => { const b = await shrinkTo(file, 1568); return await new Promise(ok => { const r = new FileReader(); r.onload = () => ok(r.result); r.readAsDataURL(b); }); };
function shrinkTo(file, longest, png) {
  return new Promise((ok, fail) => {
    const url = URL.createObjectURL(file), img = new Image();
    img.onload = () => {
      const k = Math.min(1, longest / Math.max(img.naturalWidth, img.naturalHeight)), c = document.createElement("canvas");
      c.width = Math.round(img.naturalWidth * k); c.height = Math.round(img.naturalHeight * k);
      c.getContext("2d").drawImage(img, 0, 0, c.width, c.height);
      URL.revokeObjectURL(url); c.toBlob(b => b ? ok(b) : fail(new Error("That photo couldn't be opened.")), png ? "image/png" : "image/jpeg", 0.85);
    };
    img.onerror = () => { URL.revokeObjectURL(url); fail(new Error("That photo couldn't be opened.")); };
    img.src = url;
  });
}
async function addPhotos(e) {
  const files = [...e.target.files]; e.target.value = "";
  $("#chatErr").textContent = "";
  for (const f of files) {
    if (chatPhotos.length >= 4) { $("#chatErr").textContent = "Up to 4 photos at a time."; break; }
    try { chatPhotos.push(await shrink(f)); } catch (er) { $("#chatErr").textContent = er.message; }
  }
  drawChatPics();
}
function drawChatPics() {
  const box = $("#chatPics"); if (!box) return;
  box.innerHTML = chatPhotos.map((p, n) => `<div><img src="${p}" alt=""><button data-n="${n}" aria-label="Remove the photo">✕</button></div>`).join("");
  box.querySelectorAll("button").forEach(b => b.onclick = () => { chatPhotos.splice(+b.dataset.n, 1); drawChatPics(); });
}

// ---- Slice: a model sliced on the server, then saved to the Library and printed from there --------------------------
let slice = null, sliceOpts = null, sliceModels = null, slicePick = null, sliceTimer = 0, sliceShown = "", slicePics = {}, sliceArmed = 0;
const SLICE = "forgecontrol.phone.slice";
const savedPick = () => { try { return JSON.parse(localStorage.getItem(SLICE) || "{}"); } catch { return {}; } };
const keepPick = () => { try { const p = slicePick; localStorage.setItem(SLICE, JSON.stringify({ printer: p.printer, process: p.process })); } catch {} };
const hexRgb = h => /^#?[0-9a-f]{6}/i.test(h || "") ? [1, 3, 5].map(i => parseInt(h.replace("#", "").padEnd(7).slice(i - 1, i + 1), 16)) : null;
const colourGap = (a, b) => { const x = hexRgb(a), y = hexRgb(b); return x && y ? x.reduce((s, v, i) => s + (v - y[i]) ** 2, 0) : 1e9; };
const material = t => { t = String(t || "").toUpperCase().trim(); if (t === "PET") return "PETG";
  return ["PETG", "PLA", "ABS", "ASA", "TPU", "PC", "PA", "PVA", "HIPS"].find(m => t.startsWith(m)) || t; };

async function showSlice() {
  view = "slice"; sliceShown = "";
  $("#app").innerHTML = head("Slice") + `<div id="sl" style="max-width:820px"><div class="banner">Loading…</div></div>`;
  try {
    const [v, o] = await Promise.all([api("/api/phone/slice"), api("/api/phone/slice/options")]);
    sliceOpts = o; setSlice(v, true);
  } catch (e) { $("#sl").innerHTML = `<div class="banner">${esc(e.message)}</div>`; }
}

function setSlice(v, force) {
  slice = v;
  if (view !== "slice") return;
  // Redrawn when the model or the stage changes; while slicing only the status line moves.
  const shown = v.state + "|" + v.file + "|" + (v.saved || "") + "|" + v.plates.length;
  if (force || shown !== sliceShown) { sliceShown = shown; renderSlice(); }
  else { const n = $("#slStatus"); if (n) n.textContent = v.status || ""; }
  clearTimeout(sliceTimer);
  if (v.state === "slicing") sliceTimer = setTimeout(async () => {
    if (view !== "slice") return;
    try { setSlice(await api("/api/phone/slice")); } catch { setSlice(slice); }
  }, 1500);
}

function renderSlice() {
  const v = slice, el = $("#sl"); if (!el) return;
  if (v.state === "empty") { renderChoose(el); return; }
  if (!slicePick || slicePick.file !== v.file) newPick(v);
  const p = slicePick, o = sliceOpts;
  const pr = o.printers.find(x => x.name === p.printer);
  const busy = v.state === "slicing", done = v.state === "sliced";
  el.innerHTML = `<div class="card"><div class="row"><div class="grow" style="min-width:0">
        <div class="title">${esc(v.name)}</div>
        <div class="faint">${esc(v.file)}${v.source ? " · from the Library" : ""}${v.kind === "project" ? ` · ${v.plateNames.length || 1} plate${v.plateNames.length === 1 ? "" : "s"}, ${v.colours.length} color${v.colours.length === 1 ? "" : "s"}` : ""}</div></div>
      <button id="slOther" ${busy ? "disabled" : ""}>Choose another</button></div></div>
    ${done ? sliceResult(v) : v.kind === "make" ? `<div class="card"><div class="muted">${esc([v.printer, v.process].filter(Boolean).join(" · "))}</div>
      <div id="slStatus" style="margin-top:6px">${esc(v.status || "")}</div>
      <div class="buttons">${busy ? `<button class="grow danger" id="slStop">Stop</button>` : `<button class="primary grow" id="slBack">Change the settings</button>`}</div></div>` : `
    <h2>Printer</h2><div class="seg" id="slPrinters">${o.printers.map(x => `<button data-n="${esc(x.name)}" class="${x.name === p.printer ? "on" : ""}" ${x.why || busy ? "disabled" : ""}>${esc(x.name)}<span class="s">${esc(x.why || "")}</span></button>`).join("")}</div>
    <h2 style="margin-top:14px">Print profile</h2>
    <select class="wide" id="slProc" ${busy ? "disabled" : ""}>${o.processes.map(n => `<option${n === p.process ? " selected" : ""}>${esc(n)}</option>`).join("")}</select>
    <h2 style="margin-top:14px">${v.colours.length > 1 ? "Colors" : "Filament"}</h2>
    <div class="card" id="slColours">${v.colours.map((c, i) => colourRow(v, c, i, pr, busy)).join("")}</div>
    <h2>Settings</h2>
    <div class="card"><div class="faint" style="margin-bottom:6px">For this slice only. "As the profile" leaves the print profile's own setting.</div>
      ${setting("Supports", "supports", [["", "As the profile"], ["off", "Off"], ["normal", "Normal"], ["tree", "Tree"], ["fins", "Fins"]], busy)}
      ${setting("Infill", "infill", [["", "As the profile"], ...[5, 10, 15, 20, 25, 30, 40, 50, 75, 100].map(n => [String(n), n + "%"])], busy)}
      ${setting("Walls", "walls", [["", "As the profile"], ...[1, 2, 3, 4, 5, 6].map(n => [String(n), String(n)])], busy)}
      ${setting("Brim", "brim", [["", "As the profile"], ["off", "Off"], ["on", "On"]], busy)}
    </div>
    <div class="buttons">${busy ? `<button class="grow danger" id="slStop">Stop</button>` : `<button class="primary grow" id="slGo">Slice${v.state === "failed" ? " again" : ""}</button>`}</div>
    <div class="muted" id="slStatus" style="margin-top:8px">${esc(v.status || "")}</div>`}
    <div class="err" id="slErr">${esc(v.error || "")}</div>`;
  $("#slOther").onclick = async () => { try { slicePick = null; setSlice(await api("/api/phone/slice/clear", {}), true); } catch (e) { $("#slErr").textContent = e.message; } };
  if (done) { wireResult(v); return; }
  $("#slStop") && ($("#slStop").onclick = async () => { try { setSlice(await api("/api/phone/slice/stop", {})); } catch (e) { $("#slErr").textContent = e.message; } });
  if (v.kind === "make") { $("#slBack") && ($("#slBack").onclick = toMake); return; }
  el.querySelectorAll("#slPrinters button").forEach(b => b.onclick = () => { p.printer = b.dataset.n; defaults(v); keepPick(); renderSlice(); });
  $("#slProc").onchange = () => { p.process = $("#slProc").value; keepPick(); };
  el.querySelectorAll("select[data-head]").forEach(s => s.onchange = () => {
    const i = +s.dataset.head, h = +s.value; p.uses[i].head = h;
    const preset = pr?.heads.find(x => x.head === h)?.preset; if (preset) p.uses[i].preset = preset;
    renderSlice();
  });
  el.querySelectorAll("select[data-fil]").forEach(s => s.onchange = () => { p.uses[+s.dataset.fil].preset = s.value; });
  el.querySelectorAll("select[data-set]").forEach(s => s.onchange = () => { p[s.dataset.set] = s.value; });
  $("#slGo") && ($("#slGo").onclick = startSlice);
}

function setting(label, key, choices, busy) {
  return `<div class="check" style="align-items:center"><span class="grow">${label}</span>
    <select data-set="${key}" ${busy ? "disabled" : ""} style="padding:8px;min-width:150px">${choices.map(([val, t]) =>
      `<option value="${val}"${String(slicePick[key] || "") === val ? " selected" : ""}>${t}</option>`).join("")}</select></div>`;
}

function colourRow(v, c, i, pr, busy) {
  const u = slicePick.uses[i];
  const heads = pr ? pr.heads : [];
  const headOpts = (v.kind === "project" ? [`<option value="-1"${u.head < 0 ? " selected" : ""}>Pick when printing</option>`] : [])
    .concat(heads.map(h => `<option value="${h.head}"${u.head === h.head ? " selected" : ""}>T${h.head}: ${esc(h.loaded || "empty")}</option>`)).join("");
  const fils = sliceOpts.filaments.includes(u.preset) || !u.preset ? sliceOpts.filaments : [u.preset, ...sliceOpts.filaments];
  const loaded = heads.find(h => h.head === u.head);
  return `<div class="check" style="flex-wrap:wrap;align-items:center">
    ${v.kind === "project" ? `<span class="dot" style="background:${esc(c.colour || "transparent")}"></span><span class="grow">${esc(c.type || "Color " + (i + 1))}
      <span class="faint">${esc(c.original)}</span></span>` : `<span class="grow">Print it from</span>`}
    ${loaded?.color ? `<span class="dot" style="background:${esc(loaded.color)}"></span>` : ""}
    <select data-head="${i}" ${busy ? "disabled" : ""} style="padding:8px;max-width:100%">${headOpts}</select>
    <select data-fil="${i}" class="wide" ${busy ? "disabled" : ""}>${fils.map(f => `<option${f === u.preset ? " selected" : ""}>${esc(f)}</option>`).join("")}</select>
  </div>`;
}

// What to slice with: the last printer and settings used, each colour on the loaded spool nearest it.
function newPick(v) {
  const was = savedPick(), o = sliceOpts;
  const ok = o.printers.filter(x => !x.why);
  const printer = (ok.find(x => x.name === was.printer) || ok[0] || o.printers[0])?.name || "";
  const process = v.process && o.processes.includes(v.process) ? v.process
    : o.processes.includes(was.process) ? was.process : (o.processes.find(n => /Standard/.test(n) && /@Snapmaker U1/.test(n)) || o.processes[0] || "");
  slicePick = { file: v.file, printer, process, supports: "", infill: "", walls: "", brim: "", uses: [] };
  defaults(v);
}

function defaults(v) {
  const p = slicePick, pr = sliceOpts.printers.find(x => x.name === p.printer), heads = pr ? pr.heads : [];
  const taken = new Set();
  p.uses = v.colours.map((c, i) => {
    let h;
    if (v.kind === "model") h = (heads.find(x => x.loaded) || heads[0])?.head ?? 0;
    else {
      // The free head with the same material and the nearest colour; else none (matched when printing).
      const same = heads.filter(x => !taken.has(x.head) && x.loaded && material(x.type) === material(c.type))
        .sort((a, b) => colourGap(a.color, c.colour) - colourGap(b.color, c.colour));
      h = same.length ? same[0].head : -1;
    }
    if (h >= 0) taken.add(h);
    const fromHead = heads.find(x => x.head === h)?.preset;
    const byType = sliceOpts.filaments.find(f => material(sliceOpts.types[f]) === material(c.type));
    return { head: h, preset: fromHead || byType || sliceOpts.filaments[0] || "" };
  });
}

async function startSlice() {
  const p = slicePick, num = x => x === "" || x == null ? null : +x;
  $("#slErr").textContent = "";
  $("#slGo").disabled = true;
  try {
    setSlice(await api("/api/phone/slice/start", { printer: p.printer, process: p.process, colours: p.uses,
      supports: p.supports || null, infill: num(p.infill), walls: num(p.walls), brim: p.brim || null }));
  } catch (e) { $("#slErr").textContent = e.message; $("#slGo").disabled = false; }
}

function sliceResult(v) {
  const total = v.plates.reduce((s, x) => s + x.seconds, 0), grams = v.plates.reduce((s, x) => s + x.grams, 0);
  return `<h2>Sliced for ${esc(v.printer || "")}</h2>
    <div class="card"><div class="faint" style="margin-bottom:4px">${esc(v.process)} · ${dur(total)} · ${Math.round(grams)} g in all</div>
      ${v.plates.map(x => `<div class="plate"><img class="thumb" data-sp="${x.index}" alt="">
        <div class="grow" style="min-width:0"><div class="title">${esc(x.name || "Plate " + (x.index + 1))}</div>
        <div class="faint">${dur(x.seconds)} · ${Math.round(x.grams)} g</div></div>${colours(x.colors)}</div>`).join("")}</div>
    ${v.saved ? `<div class="card"><div class="ok" style="font-weight:600">In the Library as ${esc(v.saved)}.</div>
        <div class="buttons"><button class="primary grow" id="slOpen">Open it to print</button><button class="grow" id="slNew">Slice something else</button></div></div>`
      : `<h2>Print it</h2><div class="card">
        <input id="slName" class="wide" maxlength="80" aria-label="Project name">
        <div class="buttons"><button class="primary grow" id="slPrint">Print</button><button class="grow" id="slSave">Save for later</button></div>
        ${v.source ? `<div class="buttons"><button class="grow" id="slAdd">Add the plate${v.plates.length === 1 ? "" : "s"} to ${esc(v.sourceName || v.source)} instead</button></div>` : ""}
        <div class="faint" style="margin-top:8px">Either way it goes into the Library. Print checks the filament and asks about the bed first.</div></div>
        <div class="buttons"><button class="grow" id="slAgain">Change the settings</button></div>`}`;
}

// On to the Print page with the printer it was sliced for picked; several plates are picked from first.
async function printSliced(v) {
  projects = null;
  try { await loadProjects(true); } catch {}
  if (v.plates.length > 1) { location.hash = "#project/" + encodeURIComponent(v.saved); return; }
  printCtx = { folder: v.saved, plate: 0, printer: v.printer || null, process: null, check: null, bed: false, anyway: 0 };
  location.hash = "#print/" + encodeURIComponent(v.saved) + "/0";
}

function wireResult(v) {
  document.querySelectorAll("img[data-sp]").forEach(async img => {
    const k = v.file + "|" + v.rev + "|" + img.dataset.sp;
    if (!slicePics[k]) try {
      const r = await fetch("/api/phone/slice/plate/" + img.dataset.sp, { headers: { "Authorization": "Bearer " + getKey() } });
      if (r.ok) slicePics[k] = URL.createObjectURL(await r.blob());
    } catch {}
    if (slicePics[k]) img.src = slicePics[k];
  });
  if (v.saved) {
    $("#slOpen").onclick = () => printSliced(v);
    $("#slNew").onclick = async () => { try { slicePick = null; setSlice(await api("/api/phone/slice/clear", {}), true); } catch (e) { $("#slErr").textContent = e.message; } };
    return;
  }
  $("#slName").value = v.name;
  const save = async (add, print) => {
    $("#slErr").textContent = "";
    document.querySelectorAll("#slPrint, #slSave, #slAdd").forEach(b => b.disabled = true);
    try {
      const r = await api("/api/phone/slice/save", { name: $("#slName").value, addToSource: add });
      projects = null;
      const now = await api("/api/phone/slice");
      if (print) { slice = now; sliceShown = ""; await printSliced(now); return; }
      toast(r.message);
      setSlice(now, true);
    } catch (e) { $("#slErr").textContent = e.message; document.querySelectorAll("#slPrint, #slSave, #slAdd").forEach(b => b.disabled = false); }
  };
  $("#slPrint").onclick = () => save(false, true);
  $("#slSave").onclick = () => save(false);
  $("#slName").onkeydown = e => { if (e.key === "Enter") save(false); };
  $("#slAdd") && ($("#slAdd").onclick = () => save(true));
  // Back to the settings: the same model, sliced again.
  $("#slAgain").onclick = () => { if (slice.kind === "make") { toMake(); return; } slice = { ...slice, state: "ready", plates: [] }; sliceShown = ""; setSlice(slice); };
}

function renderChoose(el) {
  el.innerHTML = `<div class="card"><div class="row"><div class="grow muted">Signs, boxes, holders, maps and photo panels, made right here.</div><a href="#make"><button>Make something</button></a></div></div>
    <div class="card">
      <div class="muted" style="margin-bottom:10px">Slice a model on ${esc(status?.server || "the server")}: STL, 3MF, OBJ or STEP.
        Then print it, or keep it in the Library.</div>
      <button class="primary" id="slUpBtn" style="width:100%">Choose a file</button>
      <input type="file" id="slFile" hidden>
      <div class="muted" id="slStatus" style="margin-top:8px"></div><div class="err" id="slErr"></div></div>
    <h2>Or one from the Library</h2>
    <div class="filters"><input type="search" id="slSearch" placeholder="Search" aria-label="Search the Library's models"></div>
    <div class="card" id="slModels"><div class="faint">Loading…</div></div>`;
  $("#slUpBtn").onclick = () => $("#slFile").click();
  $("#slFile").onchange = () => { const f = $("#slFile").files[0]; if (f) uploadModel(f); };
  $("#slSearch").oninput = drawModels;
  (async () => { try { sliceModels = await api("/api/phone/slice/models"); } catch (e) { sliceModels = []; $("#slErr").textContent = e.message; } drawModels(); })();
}

function drawModels() {
  const box = $("#slModels"); if (!box || !sliceModels) return;
  const q = ($("#slSearch")?.value || "").trim().toLowerCase();
  const shown = sliceModels.filter(m => !q || m.name.toLowerCase().includes(q) || String(m.number) === q.replace("#", "")).slice(0, 40);
  box.innerHTML = shown.length === 0 ? `<div class="faint">${sliceModels.length ? "Nothing matches." : "No Library project has a model saved with it."}</div>`
    : shown.map(m => `<a class="plate" href="javascript:void 0" data-f="${esc(m.folder)}">${picImg("thumb", m.folder, "cover.png")}
        <div class="grow" style="min-width:0"><div class="title">#${m.number} ${esc(m.name)}</div>
        <div class="faint">${esc(m.file)} · ${m.plates ? m.plates + " plate" + (m.plates === 1 ? "" : "s") + " sliced" : "not sliced yet"}</div></div><span class="chev">›</span></a>`).join("");
  box.querySelectorAll("a[data-f]").forEach(a => a.onclick = async () => {
    $("#slErr").textContent = ""; $("#slStatus").textContent = "Reading the model…";
    try { slicePick = null; setSlice(await api("/api/phone/slice/library", { folder: a.dataset.f }), true); }
    catch (e) { $("#slStatus").textContent = ""; $("#slErr").textContent = e.message; }
  });
}

function uploadModel(file) {
  const note = $("#slStatus"), err = $("#slErr"), btn = $("#slUpBtn");
  err.textContent = ""; btn.disabled = true;
  const x = new XMLHttpRequest();
  x.open("POST", "/api/phone/slice/upload?name=" + encodeURIComponent(file.name));
  x.setRequestHeader("Authorization", "Bearer " + getKey());
  x.upload.onprogress = e => { if (e.lengthComputable) note.textContent = `Sending ${file.name}: ${Math.round(e.loaded * 100 / e.total)}%`; };
  x.upload.onload = () => { note.textContent = "Reading the model…"; };
  x.onload = () => {
    let j = {}; try { j = JSON.parse(x.responseText); } catch {}
    if (x.status === 401) { setKey(null); stopTimers(); showPair("This device isn't paired with the server any more. Pair it again."); return; }
    if (x.status >= 300) { note.textContent = ""; err.textContent = j.error || "The server answered " + x.status; btn.disabled = false; return; }
    slicePick = null; setSlice(j, true);
  };
  x.onerror = () => { note.textContent = ""; err.textContent = "The upload stopped. Try again."; btn.disabled = false; };
  x.send(file);
}

function forget() { setKey(null); stopTimers(); stopAllRtc(); status = null; projects = null; showPair("Unpaired. To remove it from the server too: Server and clients → Remove."); }

// Pause the camera and updates while the page isn't on screen (saves the phone's data and battery).
document.addEventListener("visibilitychange", () => {
  if (document.hidden) {
    stopTimers(); stopAllRtc();
    document.querySelectorAll(".cam img").forEach(img => img.removeAttribute("src"));
  } else if (getKey()) start();
});

start();
</script>
</body>
</html>
""";
}
