// Port middleware for the vendored Elm module `WebSocket` (ui/vendor/websocket,
// a copy of bburdette/websocket 1.0.3).
//
// Based on ui/js/websocket.js of Garados007/Tournament (commit 5fa6432), which is
// GPL-3.0. Both projects have the same author, who relicenses this file under
// the license of Werewolf (README.md, section "License").
//
// Werewolf sends discrete game commands (votes, chat messages, ...) instead of the
// complete state, so this version differs from Tournament (marked "Werewolf:"):
//   1. Messages are queued (FIFO) instead of coalesced to the latest one.
//   2. Nothing is sent again after a reconnect. The server sends the complete
//      game state on every connect (GameWebSocketConnection), and a resend
//      would duplicate a vote or a chat message.
//   3. No minimum interval between two sends (a workaround for Tournament's relay).
//   4. Close codes 1012 (server restart) and 4404 (lobby not found) give up at
//      once, also after a successful handshake. Other disruptions give up after
//      60 s online without a working connection.
//   5. This is the only reconnect layer. Elm (Network/NetworkManager.elm) is
//      told about every close, with `final` (no more reconnects) and `retryIn`
//      (ms until the next attempt), so it can show the disruption. The first
//      message after a reconnect tells Elm that the connection works again.
//
// Wiring: `new ElmWebSocketPorts().subscribe(app)`.
// Tests: `node --test ui/test/` (uses an injected `env` instead of the browser).
var ElmWebSocketPorts = (function () {
  const BACKOFF_START = 500;
  const BACKOFF_MAX = 15000;
  // Werewolf: close codes that make a reconnect pointless.
  const FATAL_CODES = [
    1012, // server restart (maintenance): all lobbies are gone
    4404, // lobby not found on the server
  ];
  // Werewolf: give up after this time online without a working connection
  // (Tournament counts failed handshakes instead).
  const GIVE_UP_AFTER = 60000;

  class ElmWebSocketPorts {
    constructor(env) {
      // `env` exists for tests; the browser uses its globals.
      env = env || {};
      this.WebSocket = env.WebSocket || window.WebSocket;
      this.isOnline = env.isOnline || (() => navigator.onLine !== false);
      this.now = env.now || Date.now;
      this.random = env.random || Math.random;
      this.entries = {};
    }

    subscribe(app, commandPort, messagePort, closePort) {
      this.messagePort = app.ports[messagePort || "receiveSocketMsg"];
      this.closePort = app.ports[closePort || "receiveSocketClose"];
      app.ports[commandPort || "sendSocketCommand"].subscribe((command) => {
        try {
          this.handle(command);
        } catch (e) {
          // An exception here would surface inside the Elm runtime.
          console.error("websocket command failed", command, e);
        }
      });
      if (typeof window !== "undefined") {
        window.addEventListener("online", () => this.wakeUp());
        document.addEventListener("visibilitychange", () => {
          if (document.visibilityState === "visible") this.wakeUp();
        });
      }
    }

    handle(command) {
      switch (command.cmd) {
        case "connect": this.connect(command.name, command.address); break;
        case "send": this.send(command.name, command.content); break;
        case "close": this.close(command.name); break;
        default: console.warn("unknown websocket command", command);
      }
    }

    connect(name, address) {
      this.close(name);
      const entry = {
        name: name,
        address: address,
        socket: null,
        backoff: BACKOFF_START,
        reconnectTimer: null,
        // Werewolf: FIFO queue of unsent messages.
        queue: [],
        // Werewolf: start of the current disruption while online, or null.
        disruptedSince: null,
      };
      this.entries[name] = entry;
      this.open(entry);
    }

    open(entry) {
      let socket;
      entry.reconnectTimer = null;
      try {
        socket = new this.WebSocket(entry.address);
      } catch (e) {
        // Only an invalid address throws; retrying cannot fix that.
        console.error("cannot create websocket", entry.address, e);
        this.giveUp(entry, 0, "cannot create socket");
        return;
      }
      entry.socket = socket;

      // Events of a replaced or closed socket must not touch the current entry.
      const isCurrent = () => this.entries[entry.name] === entry && entry.socket === socket;

      socket.onopen = () => {
        if (!isCurrent()) return;
        // Werewolf: the disruption and the backoff end with the first message
        // (see onmessage). The server can still close the socket right after the
        // handshake, which must not lead to a fast reconnect loop.
        this.flush(entry);
      };
      socket.onmessage = (event) => {
        if (!isCurrent()) return;
        entry.disruptedSince = null;
        entry.backoff = BACKOFF_START;
        this.messagePort.send({ name: entry.name, msg: "data", data: event.data });
      };
      socket.onclose = (event) => {
        if (!isCurrent()) return;
        entry.socket = null;
        console.log("websocket closed: " + event.code + " " + event.reason);
        const now = this.now();
        if (entry.disruptedSince === null && this.isOnline()) entry.disruptedSince = now;
        if (FATAL_CODES.includes(event.code)
          || (entry.disruptedSince !== null && now - entry.disruptedSince >= GIVE_UP_AFTER))
          this.giveUp(entry, event.code, event.reason);
        else {
          const delay = this.scheduleReconnect(entry);
          this.reportClose(entry.name, event.code, event.reason, false, delay);
        }
      };
      // onerror is always followed by onclose, which does the handling.
      socket.onerror = () => {};
    }

    scheduleReconnect(entry) {
      const delay = Math.round(entry.backoff * (0.75 + this.random() * 0.5));
      entry.backoff = Math.min(entry.backoff * 2, BACKOFF_MAX);
      clearTimeout(entry.reconnectTimer);
      entry.reconnectTimer = setTimeout(() => {
        if (this.entries[entry.name] !== entry) return;
        // While offline a handshake cannot succeed; `online` wakes us up.
        if (!this.isOnline()) {
          entry.reconnectTimer = null;
          entry.disruptedSince = null;
          return;
        }
        this.open(entry);
      }, delay);
      return delay;
    }

    // Reconnects immediately after the device comes back online or the page
    // becomes visible again, instead of waiting for the backoff timer.
    wakeUp() {
      if (!this.isOnline()) return;
      for (const entry of Object.values(this.entries)) {
        if (entry.socket !== null) continue;
        clearTimeout(entry.reconnectTimer);
        entry.reconnectTimer = null;
        entry.backoff = BACKOFF_START;
        // Werewolf: time spent offline or hidden doesn't count towards giving up.
        entry.disruptedSince = this.now();
        this.open(entry);
      }
    }

    giveUp(entry, code, reason) {
      this.dispose(entry);
      delete this.entries[entry.name];
      if (entry.queue.length > 0)
        console.warn("websocket gave up, dropping unsent messages", entry.queue.length);
      this.reportClose(entry.name, code, reason, true, null);
    }

    // Werewolf: Elm gets every close, not only the final one.
    reportClose(name, code, reason, final, retryIn) {
      this.closePort.send({
        name: name,
        code: code,
        reason: reason || "",
        final: final,
        retryIn: retryIn,
      });
    }

    send(name, content) {
      const entry = this.entries[name];
      if (!entry) {
        console.warn("websocket send without connection", name);
        return;
      }
      entry.queue.push(content);
      this.flush(entry);
    }

    // Werewolf: sends the whole queue in order, without a minimum interval.
    flush(entry) {
      if (!entry.socket || entry.socket.readyState !== this.WebSocket.OPEN) return;
      while (entry.queue.length > 0) {
        entry.socket.send(entry.queue[0]);
        entry.queue.shift();
      }
    }

    close(name) {
      const entry = this.entries[name];
      if (!entry) return;
      this.dispose(entry);
      delete this.entries[name];
    }

    dispose(entry) {
      clearTimeout(entry.reconnectTimer);
      entry.reconnectTimer = null;
      if (entry.socket) {
        const socket = entry.socket;
        entry.socket = null;
        try { socket.close(); } catch (e) {}
      }
    }
  }

  return ElmWebSocketPorts;
})();

if (typeof module !== "undefined") module.exports = ElmWebSocketPorts;
