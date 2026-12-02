// Tests for content/js/websocket.js. Run with: node --test "ui/test/*.test.js"
// Based on ui/js/test/websocket.test.js of Garados007/Tournament (commit 5fa6432), which is
// GPL-3.0. Both projects have the same author, who relicenses this file under the license of
// Werewolf (README.md, section "License").
const { test, beforeEach, afterEach, mock } = require("node:test");
const assert = require("node:assert/strict");
const ElmWebSocketPorts = require("../../content/js/websocket.js");

// Longer than any backoff delay, including jitter.
const LONG = 30000;

function makeEnv() {
  const env = { sockets: [], online: true };

  class FakeWebSocket {
    static CONNECTING = 0;
    static OPEN = 1;
    static CLOSING = 2;
    static CLOSED = 3;

    constructor(address) {
      this.address = address;
      this.readyState = FakeWebSocket.CONNECTING;
      this.sent = [];
      this.closeCalled = false;
      env.sockets.push(this);
    }

    send(data) {
      if (this.readyState !== FakeWebSocket.OPEN) throw new Error("socket is not open");
      this.sent.push(data);
    }

    close() {
      this.closeCalled = true;
      this.readyState = FakeWebSocket.CLOSED;
    }

    // Test controls for the events of the browser socket.
    open() {
      this.readyState = FakeWebSocket.OPEN;
      this.onopen({});
    }

    receive(data) {
      this.onmessage({ data });
    }

    drop(code = 1006, reason = "") {
      this.readyState = FakeWebSocket.CLOSED;
      this.onclose({ code, reason });
    }
  }

  env.WebSocket = FakeWebSocket;
  env.latest = () => env.sockets[env.sockets.length - 1];
  return env;
}

function makeApp(env) {
  const app = { received: [], closes: [], ports: {} };
  let handler;
  app.ports.sendSocketCommand = { subscribe: (h) => (handler = h) };
  app.ports.receiveSocketMsg = { send: (m) => app.received.push(m) };
  app.ports.receiveSocketClose = { send: (m) => app.closes.push(m) };
  app.middleware = new ElmWebSocketPorts({
    WebSocket: env.WebSocket,
    isOnline: () => env.online,
    now: () => Date.now(),
    random: () => 0.5,
  });
  app.middleware.subscribe(app);
  app.connect = () => handler({ cmd: "connect", name: "wss", address: "ws://localhost/ws/token" });
  app.send = (content) => handler({ cmd: "send", name: "wss", content });
  app.close = () => handler({ cmd: "close", name: "wss" });
  app.command = (command) => handler(command);
  return app;
}

// Runs the reconnect timer until the middleware creates the next socket.
function nextSocket(env) {
  const count = env.sockets.length;
  for (let waited = 0; waited < LONG && env.sockets.length === count; waited += 50)
    mock.timers.tick(50);
  assert.equal(env.sockets.length, count + 1, "no reconnect");
  return env.latest();
}

let env;
let app;

beforeEach(() => {
  mock.timers.enable({ apis: ["setTimeout", "Date"], now: 1000000 });
  mock.method(console, "log", () => {});
  mock.method(console, "warn", () => {});
  env = makeEnv();
  app = makeApp(env);
});

afterEach(() => {
  mock.timers.reset();
  mock.restoreAll();
});

test("sends while connecting are delivered in order on open", () => {
  app.connect();
  app.send("a");
  app.send("b");
  assert.deepEqual(env.latest().sent, []);
  env.latest().open();
  assert.deepEqual(env.latest().sent, ["a", "b"]);
});

test("received messages are passed to Elm", () => {
  app.connect();
  env.latest().open();
  env.latest().receive("hello");
  assert.deepEqual(app.received, [{ name: "wss", msg: "data", data: "hello" }]);
});

test("a burst of sends is delivered completely and at once", () => {
  app.connect();
  const socket = env.latest();
  socket.open();
  for (const m of ["vote 1", "chat", "vote 2", "chat"]) app.send(m);
  assert.deepEqual(socket.sent, ["vote 1", "chat", "vote 2", "chat"]);
});

test("reconnects after a close and doesn't send old messages again", () => {
  app.connect();
  env.latest().open();
  app.send("vote");
  env.latest().drop();
  assert.deepEqual(app.closes, [{ name: "wss", code: 1006, reason: "", final: false, retryIn: 500 }]);
  const socket = nextSocket(env);
  assert.equal(socket.address, "ws://localhost/ws/token");
  socket.open();
  assert.deepEqual(socket.sent, []);
});

test("sends while disconnected are queued and delivered after the reconnect", () => {
  app.connect();
  env.latest().open();
  env.latest().drop();
  app.send("1");
  app.send("2");
  const socket = nextSocket(env);
  socket.open();
  assert.deepEqual(socket.sent, ["1", "2"]);
});

for (const code of [1012, 4404]) {
  test(`close code ${code} gives up at once, also after a successful handshake`, () => {
    app.connect();
    env.latest().open();
    env.latest().receive("state");
    env.latest().drop(code, "bye");
    assert.deepEqual(app.closes, [{ name: "wss", code, reason: "bye", final: true, retryIn: null }]);
    assert.equal(app.middleware.entries.wss, undefined);
    mock.timers.tick(LONG);
    assert.equal(env.sockets.length, 1);
  });
}

test("the backoff grows and every close is reported with the delay", () => {
  app.connect();
  env.latest().drop();
  nextSocket(env).drop();
  nextSocket(env).drop();
  assert.deepEqual(app.closes.map((c) => c.retryIn), [500, 1000, 2000]);
  assert.ok(app.closes.every((c) => !c.final));
});

test("gives up after 60 s online without a working connection", () => {
  app.connect();
  env.latest().open();
  env.latest().receive("state");
  env.latest().drop();
  let socket;
  while (app.middleware.entries.wss) {
    socket = nextSocket(env);
    socket.drop();
  }
  const last = app.closes[app.closes.length - 1];
  assert.equal(last.final, true);
  assert.ok(app.closes.slice(0, -1).every((c) => !c.final));
  assert.ok(Date.now() - 1000000 >= 60000);
  assert.ok(Date.now() - 1000000 < 60000 + 15000 * 1.25 + 50);
});

test("a received message ends the disruption", () => {
  app.connect();
  env.latest().drop();
  mock.timers.tick(50000);
  const socket = env.latest();
  socket.open();
  socket.receive("state");
  socket.drop();
  assert.equal(app.closes[app.closes.length - 1].final, false);
});

test("an open without a message doesn't end the disruption", () => {
  app.connect();
  env.latest().drop();
  // Time passes, the handshakes succeed but the server closes at once.
  for (let i = 0; i < 20 && app.middleware.entries.wss; i++) {
    const socket = nextSocket(env);
    socket.open();
    socket.drop(1011);
  }
  assert.equal(app.middleware.entries.wss, undefined);
  assert.equal(app.closes[app.closes.length - 1].final, true);
});

test("time offline doesn't count towards giving up", () => {
  app.connect();
  env.latest().open();
  env.online = false;
  env.latest().drop();
  // Offline, the middleware waits for the online event instead of retrying.
  mock.timers.tick(5 * 60000);
  assert.equal(env.sockets.length, 1);
  env.online = true;
  app.middleware.wakeUp();
  assert.equal(env.sockets.length, 2);
  env.latest().drop();
  assert.equal(app.closes[app.closes.length - 1].final, false);
});

test("connect with the same name replaces the socket", () => {
  app.connect();
  const old = env.latest();
  old.open();
  app.connect();
  const current = env.latest();
  assert.notEqual(current, old);
  assert.ok(old.closeCalled);
  old.receive("stale");
  old.drop(1000);
  mock.timers.tick(LONG);
  assert.equal(env.sockets.length, 2);
  assert.deepEqual(app.closes, []);
  assert.deepEqual(app.received, []);
  current.open();
  app.send("x");
  assert.deepEqual(current.sent, ["x"]);
});

test("a send without a connection doesn't throw", () => {
  assert.doesNotThrow(() => app.command({ cmd: "send", name: "nope", content: "x" }));
});

test("an explicit close neither reconnects nor reports", () => {
  app.connect();
  const socket = env.latest();
  socket.open();
  app.close();
  assert.ok(socket.closeCalled);
  socket.receive("stale");
  socket.drop(1000);
  mock.timers.tick(LONG);
  assert.equal(env.sockets.length, 1);
  assert.deepEqual(app.closes, []);
  assert.deepEqual(app.received, []);
  assert.equal(app.middleware.entries.wss, undefined);
});
