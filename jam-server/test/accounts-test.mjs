// Accounts end to end against `wrangler dev` (DEV_LOG_CODES=1): node test/accounts-test.mjs <url> <wrangler log file>
import { readFileSync } from "node:fs";
const base = process.argv[2] || "http://127.0.0.1:8799";
const log = process.argv[3];
let failures = 0;
const check = (ok, what, detail) => { console.log((ok ? "PASS " : "FAIL ") + what + (ok || detail === undefined ? "" : " → " + JSON.stringify(detail))); if (!ok) failures++; };
const call = async (method, path, body, token) => {
  const r = await fetch(base + path, { method, headers: { "Content-Type": "application/json", ...(token ? { Authorization: "Bearer " + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  return { status: r.status, data: await r.json() };
};
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const codeFor = async (email) => {
  for (let i = 0; i < 50; i++) {
    const found = [...readFileSync(log, "utf8").matchAll(new RegExp("DEV sign-in code for " + email.replace(/[.+]/g, "\\$&") + ": (\\d{6})", "g"))];
    if (found.length) return found[found.length - 1][1];
    await sleep(200);
  }
  return null;
};
const stamp = Date.now().toString(36);
const signIn = async (email, name) => {
  const start = await call("POST", "/auth/start", { email, language: "id" });
  if (start.status !== 200) return { start };
  const code = await codeFor(email);
  const done = await call("POST", "/auth/verify", { email, code, name });
  return { start, code, done, token: done.data.token };
};

check((await call("POST", "/auth/start", { email: "not an email" })).status === 400, "bad email refused");
check((await call("GET", "/me")).status === 401, "signed out without a token");
const aliceMail = "alice." + stamp + "@example.com", bobMail = "bob." + stamp + "@example.com";
const again = await call("POST", "/auth/start", { email: aliceMail });
check(again.status === 200, "code sent", again);
check((await call("POST", "/auth/start", { email: aliceMail })).status === 429, "second code within a minute refused");
const realCode = await codeFor(aliceMail);
const wrong = realCode === "000000" ? "111111" : "000000";
const bad = await call("POST", "/auth/verify", { email: aliceMail, code: wrong });
check(bad.status === 400 && bad.data.error === "wrong-code", "wrong code refused", bad);
const alice = await call("POST", "/auth/verify", { email: aliceMail, code: realCode, name: "Alice" });
check(alice.status === 200 && alice.data.created && alice.data.token, "right code signs in and makes the account", alice.data);
check((await call("POST", "/auth/verify", { email: aliceMail, code: realCode })).status === 400, "a code works only once");
const A = alice.data.token;
const me = await call("GET", "/me", null, A);
check(me.data.email === aliceMail && me.data.name === "Alice", "profile", me.data);
const renamed = await call("PATCH", "/me", { handle: "alice_" + stamp.slice(-6) }, A);
check(renamed.status === 200, "handle changed", renamed.data);
const aliceHandle = renamed.data.handle;

const bob = await signIn(bobMail, "Bob");
check(bob.token, "second account", bob);
const B = bob.token;
const bobHandle = bob.done.data.handle;
check((await call("PATCH", "/me", { handle: aliceHandle }, B)).status === 409, "taken handle refused");
const found = await call("GET", "/users?q=" + aliceHandle.slice(0, 5), null, B);
check(found.data.users.some((u) => u.handle === aliceHandle) && !JSON.stringify(found.data).includes("@example.com"), "search finds people, never their email", found.data);

await call("PUT", "/me/taste", { songs: [
  { title: "Bohemian Rhapsody", artist: "Queen", plays: 40, videoId: "fJ9rUzIMcZQ" },
  { title: "Yellow", artist: "Coldplay", plays: 12 },
  { title: "Kali Kedua", artist: "Raisa", plays: 9 }] }, A);
await call("PUT", "/me/taste", { songs: [
  { title: "Bohemian Rhapsody (Remastered 2011)", artist: "Queen", plays: 5 },
  { title: "Monokrom", artist: "Tulus", plays: 30 },
  { title: "Fix You", artist: "Coldplay", plays: 3 }] }, B);

check((await call("GET", "/blend/" + bobHandle, null, A)).status === 403, "no Blend before following each other");
const follow = await call("POST", "/follow/" + bobHandle, null, A);
check(follow.data.following && !follow.data.mutual, "follow", follow.data);
check((await call("GET", "/blend/" + bobHandle, null, A)).status === 403, "no Blend when only one follows");
const back = await call("POST", "/follow/" + aliceHandle, null, B);
check(back.data.mutual, "following back makes mutuals", back.data);
const lists = await call("GET", "/friends", null, A);
check(lists.data.following[0].handle === bobHandle && lists.data.following[0].mutual && lists.data.followers[0].mutual, "friends list shows mutuals", lists.data);
const blend = await call("GET", "/blend/" + bobHandle, null, A);
check(blend.status === 200 && blend.data.songs[0].title === "Bohemian Rhapsody" && blend.data.songs[0].from.length === 2 && blend.data.songs.length === 5,
  "Blend: shared song first, then turns", blend.data);
check(blend.data.score > 0 && blend.data.score <= 100, "taste match " + blend.data.score + "%");
const unfollow = await call("DELETE", "/follow/" + bobHandle, null, A);
check(!unfollow.data.following && (await call("GET", "/blend/" + aliceHandle, null, B)).status === 403, "unfollow ends the Blend");

check((await call("POST", "/auth/logout", null, B)).status === 200 && (await call("GET", "/me", null, B)).status === 401, "sign out ends the session");
check((await call("DELETE", "/me", null, A)).status === 200 && (await call("GET", "/me", null, A)).status === 401, "delete account");
console.log(failures === 0 ? "ALL OK" : failures + " failures");
process.exit(failures ? 1 : 0);
