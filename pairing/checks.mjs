// Run only against the local Worker with Node.js and the ws package.
import {createRequire} from "node:module";
import assert from "node:assert/strict";
import {once} from "node:events";
import {randomInt} from "node:crypto";
const WebSocket=createRequire(import.meta.url)("ws");
const root="127.0.0.1:18874";
const device=String(randomInt(100000000000,1000000000000));
const open=(role,code=device)=>new WebSocket("ws://"+root+"/v1",{headers:{"X-Prism-Device":code,"X-Prism-Role":role}});
async function reject(role,code,status) {
  const s=open(role,code);
  const [,response]=await once(s,"unexpected-response");
  response.resume();
  assert.equal(response.statusCode,status);
}
assert.deepEqual(await (await fetch("http://"+root+"/health")).json(),{service:"PrismLink",version:1,relay:false});
await reject("viewer",device,404);
await reject("host","123",400);
const h=open("host");
assert.equal(String((await once(h,"message"))[0]),"READY");
await reject("host",device,409);
const start=once(h,"message");
const v=open("viewer");
assert.equal(String((await once(v,"message"))[0]),"START");
assert.equal(String((await start)[0]),"START");
await reject("viewer",device,404);
const closed=Promise.all([once(v,"close"),once(h,"close")]);
v.send("arbitrary payload");
for(const [code] of await closed) assert.equal(code,1008);
console.log("PASS local Worker: relay off, invalid/offline, collisions, single viewer, reject non-pairing traffic");
