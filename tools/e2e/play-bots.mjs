#!/usr/bin/env node
// Werewolf bot driver: simulates N guest players over the real HTTP + WebSocket API of a game
// server. Used by the CI smoke test (tools/e2e/smoke-test.sh) and for local play tests.
//
// Modes
//   1) Self-contained game (default): bot #1 creates a lobby (leader) and checks that its 4-letter
//      join code resolves at pronto, the others join, the leader configures roles and starts the game, every bot votes
//      randomly in every voting it may vote in, until the game ends or --timeout is reached.
//        node play-bots.mjs --players 6
//   2) Fill a lobby that a human created in the browser (human stays leader and starts the game):
//        node play-bots.mjs --join ABCD --players 5
//      (the join code is shown in the lobby UI). Bots then just vote randomly.
//
// Options
//   --players N        number of bots (default 6; mode 1 needs >= 3)
//   --api URL          game server base URL used when not resolved via pronto
//                      (default: $WW_API or http://localhost:8015)
//   --pronto URL       pronto base URL (default: $WW_PRONTO or http://localhost:5000)
//   --join CODE        join an existing lobby by pronto join code instead of creating one
//   --roles JSON       role config for mode 1, e.g. '{"Werewolf":2,"Villager":3,"Oracle":1}'
//   --timeout SEC      give up after SEC seconds (default 300)
//   --vote-delay MS    max random delay before a bot votes (default 800)
//   --keep             do not disconnect when the game ends (Ctrl+C to stop)
//   --quiet            only print summary lines
//   --dump FILE        append every raw frame received by bot #1 to FILE (JSON lines)
//   --leader-oauth JWT mode 1 only: bot #1 logs in with this OAuth token (guest=false) instead of as a
//                      guest, so its stats are written to MongoDB. Needs DB_CONNECTION + OAUTH_USERINFO on
//                      the server (a fake userinfo endpoint is fine; the server only reads "sub").
//
// The printed browser URLs use $WW_UI (default http://localhost:8000).
//
// Requires Node >= 22 (global fetch + WebSocket). No npm dependencies.
// Exit code: 0 if a GameEnd event was observed (or --join mode finished cleanly), 1 otherwise.

import { appendFileSync } from "node:fs";

const argv = process.argv.slice(2);
const opt = (name, def) => {
  const i = argv.indexOf(`--${name}`);
  if (i < 0) return def;
  const v = argv[i + 1];
  return v === undefined || v.startsWith("--") ? true : v;
};

const PLAYERS = Number(opt("players", 6));
const API = String(opt("api", process.env.WW_API || "http://localhost:8015")).replace(/\/+$/, "");
const PRONTO = String(opt("pronto", process.env.WW_PRONTO || "http://localhost:5000")).replace(/\/+$/, "");
const JOIN = opt("join", null);
const ROLES = opt("roles", null);
const TIMEOUT = Number(opt("timeout", 300)) * 1000;
const VOTE_DELAY = Number(opt("vote-delay", 800));
const KEEP = opt("keep", false) === true;
const LEADER_OAUTH = opt("leader-oauth", null);
const QUIET = opt("quiet", false) === true;
const DUMP = opt("dump", null); // file path: append every raw frame received by bot #1 (JSONL)

const t0 = Date.now();
const ts = () => `+${((Date.now() - t0) / 1000).toFixed(1).padStart(6)}s`;
const log = (...a) => console.log(ts(), ...a);
const vlog = (...a) => { if (!QUIET) log(...a); };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const pick = (arr) => arr[Math.floor(Math.random() * arr.length)];

const NAMES = ["Alice", "Bob", "Carol", "Dave", "Eve", "Frank", "Grace", "Heidi", "Ivan", "Judy",
  "Mallory", "Niaj", "Olivia", "Peggy", "Rupert", "Sybil", "Trent", "Victor", "Walter", "Zoe"];

const stats = { messages: 0, types: {}, errors: [], phases: [], votes: 0, gameEnd: null, notifications: [] };

if (typeof WebSocket === "undefined") {
  console.error("This script needs Node >= 22 (global WebSocket).");
  process.exit(2);
}

// ---------------------------------------------------------------- HTTP helpers

async function postForm(url, fields) {
  const body = new URLSearchParams(fields);
  const res = await fetch(url, { method: "POST", body });
  const text = await res.text();
  if (!res.ok) throw new Error(`POST ${url} -> HTTP ${res.status}: ${text.slice(0, 200)}`);
  try { return JSON.parse(text); } catch { throw new Error(`POST ${url}: invalid JSON: ${text.slice(0, 200)}`); }
}

async function getJson(url) {
  const res = await fetch(url);
  if (!res.ok) throw new Error(`GET ${url} -> HTTP ${res.status}`);
  return res.json();
}

function randomAvatar() {
  // same format as UserController.GenerateRandomAvatar: "@" + base64(15 random bytes)
  const b = new Uint8Array(15);
  crypto.getRandomValues(b);
  return "@" + Buffer.from(b).toString("base64");
}

// ---------------------------------------------------------------- Bot

class Bot {
  constructor(index, name) {
    this.index = index;
    this.name = name;
    this.guestToken = null; // from /api/guest/create
    this.userId = null; // from /api/user
    this.userToken = null; // websocket token (from lobby create/join)
    this.ws = null;
    this.isLeader = false;
    this.votings = new Map(); // id -> voting json
    this.voted = new Set();
    this.role = null;
    this.game = null; // last SendGameData.game
    this.closed = false;
    this.tag = 0;
  }

  get label() { return `[${this.name}${this.isLeader ? "*" : ""}]`; }

  async createGuest(api) {
    if (this.oauthToken) {
      this.guestToken = this.oauthToken; // used as "token" with guest=false below
      const user = await postForm(`${api}/api/user?guest=false`, { token: this.guestToken });
      if (!user?.id) throw new Error(`${this.label} OAuth login failed: ${JSON.stringify(user)}`);
      this.userId = user.id;
      return;
    }
    this.guestToken = await postForm(`${api}/api/guest/create`, {
      name: this.name, image: randomAvatar(), language: "en",
    });
    if (typeof this.guestToken !== "string") throw new Error(`${this.label} guest/create returned ${JSON.stringify(this.guestToken)}`);
    const user = await postForm(`${api}/api/user?guest=true`, { token: this.guestToken });
    this.userId = user?.id;
  }

  connect(api) {
    const wsUrl = api.replace(/^http/, "ws") + "/ws/" + this.userToken;
    return new Promise((resolve, reject) => {
      const ws = (this.ws = new WebSocket(wsUrl));
      const timer = setTimeout(() => reject(new Error(`${this.label} ws connect timeout`)), 10000);
      ws.addEventListener("open", () => { clearTimeout(timer); vlog(this.label, "ws open"); resolve(); });
      ws.addEventListener("error", (e) => { clearTimeout(timer); stats.errors.push(`${this.name}: ws error ${e.message ?? ""}`); reject(new Error(`${this.label} ws error`)); });
      ws.addEventListener("close", (e) => {
        this.closed = true;
        if (!shuttingDown) log(this.label, `ws closed code=${e.code} reason=${e.reason}`);
      });
      ws.addEventListener("message", (e) => this.onMessage(e.data));
    });
  }

  send(obj) {
    if (this.ws?.readyState !== WebSocket.OPEN) return;
    // request id; ErrorMessage frames repeat it
    const msg = { _tag: `${this.name}-${++this.tag}`, ...obj };
    vlog(this.label, ">>", JSON.stringify(msg));
    this.ws.send(JSON.stringify(msg));
  }

  onMessage(raw) {
    let msg;
    try { msg = JSON.parse(raw); } catch { stats.errors.push(`${this.name}: non-JSON frame`); return; }
    stats.messages++;
    if (DUMP && this.index === 0) appendFileSync(DUMP, raw + "\n");
    const type = msg.$type ?? "(none)";
    stats.types[type] = (stats.types[type] ?? 0) + 1;
    this.handlers[type]?.call(this, msg);
    const listener = listeners.get(type);
    if (listener) listener(this, msg);
  }

  handlers = {
    SendGameData(msg) {
      this.game = msg.game;
      this.isLeader = msg.game?.leader === this.userId;
      for (const v of msg.game?.phase?.voting ?? []) this.addVoting(v);
      const me = msg.game?.users?.[this.userId];
      if (me?.role) this.role = me.role;
    },
    ErrorMessage(msg) {
      stats.errors.push(`${this.name}: server error for ${msg._tag}: ${msg.error}`);
      log(this.label, "SERVER ERROR", msg._tag, msg.error);
    },
    AddVoting(msg) { this.addVoting(msg.voting); },
    RemoveVoting(msg) { this.votings.delete(msg.id); },
    SetVotingTimeout() {},
    NextPhase(msg) {
      if (this.index === 0) {
        const id = msg.phase?.["lang-id"] ?? null;
        stats.phases.push(id);
        log("PHASE ->", id);
      }
    },
    SendStage(msg) { if (this.index === 0) log("STAGE ->", msg["lang-id"], `(bg=${msg["background-id"]}, theme=${msg.theme})`); },
    OnRoleInfoChanged(msg) {
      if (msg.id === this.userId && msg.role) {
        if (this.role !== msg.role) vlog(this.label, "my role:", msg.role);
        this.role = msg.role;
      }
    },
    PlayerNotification(msg) { if (this.index === 0) { stats.notifications.push(msg["text-id"] ?? msg); log("NOTIFY", JSON.stringify(msg)); } },
    MultiPlayerNotification(msg) { if (this.index === 0) { stats.notifications.push(msg["text-id"] ?? msg); log("NOTIFY", JSON.stringify(msg)); } },
    GameEnd(msg) {
      if (this.index === 0) { stats.gameEnd = msg.winner ?? null; log("GAME END, winner:", JSON.stringify(msg.winner)); }
    },
  };

  addVoting(v) {
    if (!v) return;
    this.votings.set(v.id, v);
    this.maybeVote(v);
  }

  async maybeVote(v) {
    // leader starts votings that are not auto-started
    if (!v.started && this.isLeader) {
      await sleep(200);
      if (this.votings.has(v.id)) this.send({ $type: "VotingStart", vid: v.id });
    }
    if (!v["can-vote"] || this.voted.has(v.id)) return;
    const options = Object.keys(v.options ?? {});
    if (options.length === 0) return;
    this.voted.add(v.id);
    await sleep(100 + Math.random() * VOTE_DELAY);
    if (!this.votings.has(v.id)) return;
    const option = pick(options);
    stats.votes++;
    vlog(this.label, `vote ${v["lang-id"]} -> ${v.options[option]?.["lang-id"]} ${JSON.stringify(v.options[option]?.vars ?? {})}`);
    this.send({ $type: "Vote", vid: v.id, id: option });
  }

  close() {
    try { this.ws?.close(1000, "bot done"); } catch { /* ignore */ }
  }
}

// one-shot message listeners: type -> fn(bot, msg)
const listeners = new Map();
function waitFor(type, predicate = () => true, ms = 10000) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { listeners.delete(type); reject(new Error(`timeout waiting for ${type}`)); }, ms);
    listeners.set(type, (bot, msg) => {
      if (!predicate(bot, msg)) return;
      clearTimeout(timer);
      listeners.delete(type);
      resolve({ bot, msg });
    });
  });
}

function defaultRoles(available, players) {
  const has = (n) => available.includes(n);
  const cfg = {};
  let left = players;
  const add = (n, c) => { if (has(n) && c > 0 && left > 0) { c = Math.min(c, left); cfg[n] = (cfg[n] ?? 0) + c; left -= c; } };
  add("Werewolf", Math.max(1, Math.floor(players / 4)));
  if (players >= 4) add("Oracle", 1);
  if (players >= 6) add("Witch", 1);
  if (players >= 7) add("Hunter", 1);
  add("Villager", left);
  return cfg;
}

let shuttingDown = false;
const bots = [];
function shutdown(code) {
  shuttingDown = true;
  for (const b of bots) b.close();
  const secs = ((Date.now() - t0) / 1000).toFixed(1);
  console.log("\n===== summary =====");
  console.log(`duration: ${secs}s, frames received: ${stats.messages}, votes cast: ${stats.votes}`);
  console.log(`message types: ${JSON.stringify(stats.types)}`);
  console.log(`phases: ${stats.phases.join(" -> ") || "(none)"}`);
  console.log(`game end: ${stats.gameEnd === null ? "not observed" : JSON.stringify(stats.gameEnd)}`);
  const roles = bots.map((b) => `${b.name}=${b.role ?? "?"}`).join(", ");
  console.log(`roles: ${roles}`);
  if (stats.errors.length) console.log(`errors (${stats.errors.length}):\n  - ${stats.errors.slice(0, 20).join("\n  - ")}`);
  setTimeout(() => process.exit(code), 300);
}
process.on("SIGINT", () => shutdown(1));

// ---------------------------------------------------------------- main

async function main() {
  log(`players=${PLAYERS} api=${API} pronto=${PRONTO} join=${JOIN ?? "-"}`);
  let api = API;
  let lobbyJoinId = null;

  if (JOIN) {
    const info = await getJson(`${PRONTO}/v1/token/${encodeURIComponent(JOIN)}`);
    api = String(info["game-uri"] ?? info["api-uri"]).replace(/\/+$/, "");
    lobbyJoinId = info.lobby;
    log(`join code ${JOIN} -> server ${info.server} at ${api}`);
  }

  for (let i = 0; i < PLAYERS; i++) bots.push(new Bot(i, NAMES[i % NAMES.length] + (i >= NAMES.length ? i : "")));
  if (LEADER_OAUTH && !JOIN) bots[0].oauthToken = LEADER_OAUTH;
  await Promise.all(bots.map((b) => b.createGuest(api)));
  log(`created ${bots.length} guests`);

  let joinCode = JOIN;
  if (!JOIN) {
    const leader = bots[0];
    const created = await postForm(`${api}/api/lobby/create?guest=${leader.oauthToken ? "false" : "true"}`, { token: leader.guestToken });
    if (!created) throw new Error("lobby/create returned null");
    leader.userToken = created.id;
    leader.isLeader = true;
    lobbyJoinId = created["join-id"];
    joinCode = created["join-token"]?.token ?? null;
    log(`lobby created, pronto join code: ${joinCode ?? "(none: pronto not reachable from server?)"}`);
    // exercise the same path the UI uses: resolve join code via pronto
    if (joinCode) {
      const info = await getJson(`${PRONTO}/v1/token/${encodeURIComponent(joinCode)}`);
      if (info.lobby !== lobbyJoinId) stats.errors.push("pronto join token resolved to a different lobby id");
    }
  }

  for (const b of bots) {
    if (b.userToken) continue;
    const tok = await postForm(`${api}/api/lobby/join?guest=true`, { lobby: lobbyJoinId, token: b.guestToken });
    if (typeof tok !== "string") throw new Error(`${b.label} lobby/join returned ${JSON.stringify(tok)}`);
    b.userToken = tok;
  }
  // must connect within 30s, otherwise the server removes the participant again
  await Promise.all(bots.map((b) => b.connect(api)));
  log(`all ${bots.length} bots connected`);
  await sleep(500);

  // print an URL for a human to watch/join
  const serverId = (await getJson(`${PRONTO}/v1/new?game=werewolf&developer=false&fallback=true`).catch(() => null))?.id;
  if (joinCode) log(`humans can join in the browser with code ${joinCode} (${process.env.WW_UI || "http://localhost:8000"}/)`);
  if (serverId) log(`leader view: ${process.env.WW_UI || "http://localhost:8000"}/game/${serverId}/${bots[0].userToken}`);

  if (!JOIN) {
    const leader = bots[0];
    // ErrorMessage frames carry the _tag of the failing request; abort if GameStart fails
    listeners.set("ErrorMessage", (bot, msg) => {
      if (String(msg._tag).endsWith("-start")) { log("GameStart rejected:", msg.error); shutdown(1); }
    });
    // note: these two events use kebab-case type names (FetchRoles.TypeName / SubmitRoles.TypeName)
    const rolesP = waitFor("submit-roles");
    leader.send({ $type: "fetch-roles" });
    let available = [];
    try {
      const { msg } = await rolesP;
      const modes = msg.roles ?? {};
      available = Object.values(modes)[0] ?? [];
      vlog("available roles:", JSON.stringify(modes));
    } catch (e) {
      stats.errors.push(`FetchRoles: ${e.message}`);
      log("WARN: no SubmitRoles answer, falling back to default role names");
      available = ["Werewolf", "Villager", "Oracle", "Witch", "Hunter"];
    }
    const roles = ROLES ? JSON.parse(ROLES) : defaultRoles(available, PLAYERS);
    log("role config:", JSON.stringify(roles));
    // "autofinish-votings" must not be sent: server rejects it while the leader is a player
    leader.send({ $type: "SetGameConfig", config: roles, "leader-is-player": true, "autostart-votings": true, "autofinish-rounds": true });
    await sleep(500);
    leader.send({ $type: "GameStart", _tag: "leader-start" });
  } else {
    log("waiting for the human leader to start the game ...");
  }

  const deadline = Date.now() + TIMEOUT;
  while (Date.now() < deadline) {
    if (stats.gameEnd !== null && !KEEP) break;
    if (bots.every((b) => b.closed)) { log("all sockets closed"); break; }
    await sleep(250);
  }
  if (Date.now() >= deadline) { log(`timeout after ${TIMEOUT / 1000}s`); stats.errors.push("timeout"); }
  shutdown(stats.gameEnd !== null ? 0 : 1);
}

main().catch((e) => {
  // fetch() only says "fetch failed"; the reason (reset, refused, ...) is in e.cause
  const msg = e.cause ? `${e.message} (${e.cause.code ?? e.cause.message ?? e.cause})` : e.message;
  console.error(ts(), "FATAL:", msg);
  stats.errors.push(msg);
  shutdown(1);
});
