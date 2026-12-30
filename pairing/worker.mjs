// One short, ordered PAKE exchange per pair. No database, TURN or stream endpoint.
import { DurableObject } from "cloudflare:workers";

const fail = status => new Response(null, {status});
export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname === "/health" && request.method === "GET")
      return Response.json({service: "PrismLink", version: 1, relay: false});
    if (request.method !== "GET" || url.pathname !== "/v1" || url.search ||
        request.headers.get("Upgrade")?.toLowerCase() !== "websocket" || request.headers.has("Origin"))
      return fail(404);
    const code = request.headers.get("X-Prism-Device");
    const role = request.headers.get("X-Prism-Role");
    if (!/^[0-9]{12}$/.test(code) || !["host", "viewer"].includes(role))
      return fail(400);
    const ip = request.headers.get("CF-Connecting-IP") || "local";
    if (!(await env.ATTEMPTS.limit({key: ip})).success) return fail(429);
    return env.ROOMS.get(env.ROOMS.idFromName(code)).fetch(request);
  }
};

export class Pairing extends DurableObject {
  fetch(request) {
    const host = request.headers.get("X-Prism-Role") === "host";
    const active = this.ctx.getWebSockets().filter(ws => ws.readyState === 1);
    if (host && active.length) return fail(409);
    const waiting = active.find(ws => ws.deserializeAttachment()?.waiting);
    if (!host && (!waiting || active.length !== 1)) return fail(404);
    const [client, server] = Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(server);
    if (host) {
      server.serializeAttachment({waiting: true});
      server.send("READY");
    } else {
      const pair = {id: crypto.randomUUID(), expires: Date.now() + 45000, next: 0};
      waiting.serializeAttachment({...pair, host: true});
      server.serializeAttachment({...pair, host: false});
      waiting.send("START");
      server.send("START");
    }
    return new Response(null, {status: 101, webSocket: client});
  }

  other(ws, state) {
    return state?.id && this.ctx.getWebSockets().find(s =>
      s !== ws && s.readyState === 1 && s.deserializeAttachment()?.id === state.id);
  }

  webSocketMessage(ws, data) {
    const state = ws.deserializeAttachment();
    const other = this.other(ws, state);
    const seq = state.next;
    const step = (seq >> 1) + 1;
    const b = data instanceof ArrayBuffer ? new Uint8Array(data) : null;
    const length = b ? b.length - 8 : 0;
    if (!other || !b || seq >= 8 || Date.now() > state.expires ||
        Number(state.host) !== (seq & 1) || length < 1 ||
        b[0] !== 80 || b[1] !== 76 || b[2] !== 80 || b[3] !== 49 ||
        b[4] !== (seq & 1) || b[5] !== step || b[6]*256 + b[7] !== length ||
        (step < 4 ? length !== [0,1600,800,32][step] : (length < 29 || length > 8220))) {
      if (other) other.close(1008, "Invalid exchange");
      ws.close(1008, "Invalid exchange");
      return;
    }
    state.next++;
    ws.serializeAttachment(state);
    other.serializeAttachment({...state, host: !state.host});
    other.send(data);
    if (seq === 7) {
      other.close(1000, "Complete");
      ws.close(1000, "Complete");
    }
  }

  webSocketClose(ws) {
    const peer = this.other(ws, ws.deserializeAttachment());
    if (peer) peer.close(1000, "Peer left");
    if (ws.readyState < 2) ws.close(1000, "Closed");
  }

  webSocketError(ws) { this.webSocketClose(ws); }
}
