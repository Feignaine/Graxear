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

// ── Profiles: photo, follower lists and hiding them, playlists on the profile, backup ──
const jpeg = Buffer.from([0xff, 0xd8, 0xff, 0xe0, ...new Array(200).fill(7), 0xff, 0xd9]).toString("base64");
check((await call("PUT", "/me/photo", { data: Buffer.from("not a picture").toString("base64") }, A)).status === 400, "a photo that is not a picture is refused");
const pic = await call("PUT", "/me/photo", { data: jpeg }, A);
check(pic.status === 200 && pic.data.photo > 0, "photo saved", pic.data);
const served = await fetch(base + "/photo/" + aliceHandle);
check(served.status === 200 && served.headers.get("content-type") === "image/jpeg" && (await served.arrayBuffer()).byteLength === 206, "photo served to anyone");
await call("POST", "/follow/" + bobHandle, null, A);
const seen = await call("GET", "/users/" + aliceHandle, null, B);
check(seen.data.photo === pic.data.photo && seen.data.followers === 1 && seen.data.followingCount === 1 && seen.data.showFollows, "profile shows photo and counts", seen.data);
const theirFollowers = await call("GET", "/users/" + aliceHandle + "/followers", null, B);
check(theirFollowers.data.users.length === 1 && theirFollowers.data.users[0].handle === bobHandle && theirFollowers.data.users[0].self, "someone's followers list", theirFollowers.data);
const theirFollowing = await call("GET", "/users/" + aliceHandle + "/following", null, B);
check(theirFollowing.data.users[0].handle === bobHandle, "someone's following list", theirFollowing.data);
check((await call("PATCH", "/me", { showFollows: false }, A)).data.showFollows === false, "followers hidden");
const hidden = await call("GET", "/users/" + aliceHandle, null, B);
check(hidden.data.followers === null && hidden.data.followingCount === null && !hidden.data.showFollows, "hidden counts are not sent", hidden.data);
check((await call("GET", "/users/" + aliceHandle + "/followers", null, B)).status === 403, "hidden lists are refused");
const own = await call("GET", "/me", null, A);
check(own.data.followers === 1 && own.data.photo === pic.data.photo && !own.data.showFollows, "you still see your own counts", own.data);
check((await call("GET", "/users/" + aliceHandle + "/followers", null, A)).status === 200, "and your own lists");
await call("PATCH", "/me", { showFollows: true }, A);

const library = {
  version: 1,
  playlists: [
    { id: "p1", name: "Road trip", public: true, songs: [{ title: "Kali Kedua", artist: "Raisa", videoId: "UnHPk4yyPVQ", duration: 258 }, { title: "Yellow", artist: "Coldplay", path: "/home/x.flac" }] },
    { id: "p2", name: "Secret", public: false, songs: [{ title: "Fix You", artist: "Coldplay" }] },
  ],
  favorites: [{ title: "Monokrom", artist: "Tulus", videoId: "abcdefghijk" }],
  recent: [{ title: "Kali Kedua", artist: "Raisa", videoId: "UnHPk4yyPVQ" }],
  history: [{ title: "Kali Kedua", artist: "Raisa", plays: 12 }],
};
const saved = await call("PUT", "/me/backup", { data: library }, A);
check(saved.status === 200 && saved.data.shared === 1, "backup saved, one public playlist", saved.data);
const restored = await call("GET", "/me/backup", null, A);
check(JSON.stringify(restored.data.data) === JSON.stringify(library) && restored.data.updated === saved.data.updated, "backup comes back the same");
check((await call("GET", "/me/backup", null, B)).data.data === null, "nobody else gets your backup");
const shown = await call("GET", "/users/" + aliceHandle, null, B);
check(shown.data.playlists.length === 1 && shown.data.playlists[0].name === "Road trip" && shown.data.playlists[0].count === 2 && shown.data.playlists[0].cover === "UnHPk4yyPVQ",
  "only the public playlist is on the profile", shown.data.playlists);
const opened = await call("GET", "/users/" + aliceHandle + "/playlists/p1", null, B);
check(opened.data.songs.length === 2 && !JSON.stringify(opened.data).includes("/home/x.flac"), "a public playlist opens, without file paths", opened.data);
check((await call("GET", "/users/" + aliceHandle + "/playlists/p2", null, B)).status === 404, "a private playlist does not");

// Sync between two devices of the same account (the backup above is the starting library).
const T = Date.now();
const names = (r) => r.data.playlists.map((p) => p.name).join(",");
let s1 = await call("POST", "/me/sync", { first: true, changed: [{ id: "local-1", name: "road TRIP", public: false, at: T, songs: [{ title: "Yellow", artist: "Coldplay", path: "/home/x.flac" }, { title: "Halo", artist: "Beyonce", videoId: "bnVUHWCynig" }] }] }, A);
const road = s1.data.playlists && s1.data.playlists.find((p) => p.id === "p1");
check(s1.status === 200 && s1.data.playlists.length === 2 && road && road.songs.length === 3 && road.public === true,
  "first sync joins a playlist with the same name", s1.data);
const v1 = s1.data.version;
const s1b = await call("POST", "/me/sync", { first: true, changed: [{ id: "p2", name: "Secret", at: T, songs: [] }] }, A);
check(s1b.data.version === s1.data.version && s1b.data.playlists.find((p) => p.id === "p2").songs.length === 1, "an old copy from signing in again does not empty a playlist", s1b.data);
let s2 = await call("POST", "/me/sync", {}, A);
check(s2.data.version === v1 && names(s2) === names(s1), "a sync without changes changes nothing", s2.data);
s2 = await call("POST", "/me/sync", { changed: [{ id: "p3", name: "Gym", at: T + 1, songs: [{ title: "Stronger", artist: "Kanye West", videoId: "PsO6ZnUZI0g" }, { title: "Mine", artist: "Me", path: "audius:abc12" }] }] }, A);
check(s2.data.version === v1 + 1 && names(s2) === "Road trip,Secret,Gym" && s2.data.playlists[2].songs[1].path === "audius:abc12", "a new playlist from device two", s2.data);
let s3 = await call("POST", "/me/sync", { changed: [{ id: "p3", name: "Gym old", at: T - 5000, songs: [] }] }, A);
check(s3.data.playlists[2].name === "Gym", "an older change loses", s3.data.playlists);
s3 = await call("POST", "/me/sync", { changed: [{ id: "p3", name: "Gym 2", at: T + 2, songs: [] }] }, A);
check(s3.data.playlists[2].name === "Gym 2" && s3.data.playlists[2].songs.length === 0, "a newer change wins", s3.data.playlists);
s3 = await call("POST", "/me/sync", { deleted: [{ id: "p2", at: T + 3 }] }, A);
check(names(s3) === "Road trip,Gym 2", "a deleted playlist goes away", s3.data);
s3 = await call("POST", "/me/sync", { changed: [{ id: "p2", name: "Secret", at: T + 1, songs: [] }] }, A);
check(names(s3) === "Road trip,Gym 2", "an edit older than the delete does not bring it back", s3.data);
s3 = await call("POST", "/me/sync", { favorites: { added: [{ title: "Halo", artist: "Beyonce", videoId: "bnVUHWCynig" }, { title: "Monokrom", artist: "Tulus", videoId: "abcdefghijk" }], removed: [] } }, A);
check(s3.data.favorites.length === 2 && s3.data.favorites[0].videoId === "bnVUHWCynig", "a favorite added once", s3.data.favorites);
s3 = await call("POST", "/me/sync", { favorites: { added: [], removed: ["v:abcdefghijk"] }, recent: [{ title: "Halo", artist: "Beyonce", videoId: "bnVUHWCynig" }] }, A);
check(s3.data.favorites.length === 1 && s3.data.recent.length === 1 && s3.data.recent[0].title === "Halo", "a favorite removed, recent saved", s3.data);
const after = await call("GET", "/me/backup", null, A);
check(after.data.data.playlists.length === 2 && after.data.data.favorites.length === 1, "the backup is the synced library", after.data.data);
const shared = await call("GET", "/users/" + aliceHandle, null, B);
check(shared.data.playlists.length === 1 && shared.data.playlists[0].count === 3, "the public playlist on the profile follows the sync", shared.data.playlists);
check((await call("POST", "/me/sync", {}, B)).data.playlists.length === 0, "sync is per account");
check((await call("POST", "/me/sync", {})).status === 401, "sync needs sign-in");
check((await call("PUT", "/me/backup", { data: { blob: "x".repeat(1100 * 1024) } }, A)).status === 413, "a too large backup is refused");
check((await call("DELETE", "/me/photo", null, A)).data.photo === null && (await fetch(base + "/photo/" + aliceHandle)).status === 404, "photo removed");

// Listening now, profile stats and playlists made together (Alice and Bob are mutuals again).
await call("POST", "/follow/" + bobHandle, null, A);
let act = await call("GET", "/friends/activity", null, B);
check(act.status === 200 && act.data.friends.length === 0, "no activity before a song is sent", act.data);
const nowSent = await call("PUT", "/me/now", { song: { title: "Halo", artist: "Beyonce", videoId: "bnVUHWCynig", path: "C:/Users/x/Music/halo.flac" } }, A);
check(nowSent.data.shown === true, "song playing sent", nowSent.data);
act = await call("GET", "/friends/activity", null, B);
check(act.data.friends.length === 1 && act.data.friends[0].handle === aliceHandle && act.data.friends[0].live && act.data.friends[0].song.title === "Halo"
  && !JSON.stringify(act.data).includes("Music/halo"), "a mutual sees it, without file paths", act.data);
await call("PATCH", "/me", { showActivity: false }, A);
check((await call("GET", "/friends/activity", null, B)).data.friends.length === 0, "hidden when sharing is off");
check((await call("PUT", "/me/now", { song: { title: "Yellow", artist: "Coldplay" } }, A)).data.shown === false, "nothing kept while off");
await call("PATCH", "/me", { showActivity: true }, A);
await call("PUT", "/me/stats", { month: new Date().toISOString().slice(0, 7), minutes: 1234, topArtists: [{ name: "Queen", plays: 40 }, { name: "queen", plays: 3 }, { name: "Raisa", plays: 9 }] }, A);
const withStats = await call("GET", "/users/" + aliceHandle, null, B);
check(withStats.data.stats && withStats.data.stats.minutes === 1234 && withStats.data.stats.topArtists.length === 2, "top artists on the profile", withStats.data.stats);

const made = await call("POST", "/collabs", { name: "Road trip together", songs: [{ title: "Yellow", artist: "Coldplay", path: "D:/Music/yellow.flac" }, { title: "Halo", artist: "Beyonce", videoId: "bnVUHWCynig" }] }, A);
check(made.status === 200 && made.data.songs.length === 2 && made.data.owner === aliceHandle && !JSON.stringify(made.data).includes("D:/Music"), "collab made, no file paths", made.data);
const cid = made.data.id;
check((await call("GET", "/collabs/" + cid, null, B)).status === 404, "others cannot see it before being invited");
const stranger = await signIn("carol." + stamp + "@example.com", "Carol");
const carolHandle = stranger.done.data.handle;
check((await call("POST", "/collabs/" + cid + "/members", { handle: carolHandle }, A)).status === 403, "only mutuals can be invited");
const invited = await call("POST", "/collabs/" + cid + "/members", { handle: bobHandle }, A);
check(invited.status === 200 && invited.data.members.length === 2 && invited.data.members[0].owner, "mutual invited", invited.data);
const bobList = await call("GET", "/collabs", null, B);
check(bobList.data.collabs.length === 1 && bobList.data.collabs[0].id === cid, "the member has it in their list", bobList.data);
const bobAdds = await call("POST", "/collabs/" + cid + "/songs", { add: [{ title: "Kali Kedua", artist: "Raisa" }, { title: "Halo", artist: "Beyonce", videoId: "bnVUHWCynig" }], remove: ["t:coldplay|yellow"] }, B);
check(bobAdds.data.songs.length === 2 && bobAdds.data.songs[1].by === bobHandle && bobAdds.data.songs[0].title === "Halo", "a member adds and removes songs", bobAdds.data.songs);
check((await call("PATCH", "/collabs/" + cid, { name: "Mine now" }, B)).status === 403, "only the maker renames");
check((await call("PATCH", "/collabs/" + cid, { name: "Weekend" }, A)).data.name === "Weekend", "the maker renames");
check((await call("DELETE", "/collabs/" + cid, null, B)).data.left && (await call("GET", "/collabs", null, B)).data.collabs.length === 0, "a member leaves");
check((await call("DELETE", "/collabs/" + cid, null, A)).data.deleted && (await call("GET", "/collabs/" + cid, null, A)).status === 404, "the maker deletes it");
await call("DELETE", "/me", null, stranger.token);

check((await call("POST", "/auth/logout", null, B)).status === 200 && (await call("GET", "/me", null, B)).status === 401, "sign out ends the session");
check((await call("DELETE", "/me", null, A)).status === 200 && (await call("GET", "/me", null, A)).status === 401, "delete account");
console.log(failures === 0 ? "ALL OK" : failures + " failures");
process.exit(failures ? 1 : 0);
