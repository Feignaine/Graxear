// Graxify accounts: sign in with a code sent to your email (no passwords), follow people, and a Blend
// with anyone you follow who follows you back (mutuals). Data lives in D1 (binding DB).
//
// What others can see of you: your handle, your name, your photo, how many follow you and whom you follow
// (unless you hide that), the playlists you chose to show, and (only to mutuals, through a Blend) the songs your
// player shared as your taste. Your email is never shown to anyone. Your library backup is only ever sent to you.

const CODE_LIFETIME = 10 * 60 * 1000;
const CODE_ATTEMPTS = 5;
const RESEND_WAIT = 60 * 1000;
const CODES_PER_HOUR = 5;          // per email
const CODES_PER_HOUR_IP = 20;      // per address the requests come from
const SESSION_LIFETIME = 180 * 24 * 60 * 60 * 1000;
const MAX_TASTE = 200;
const BLEND_SIZE = 50;
const HANDLE = /^[a-z0-9_.]{3,20}$/;
const EMAIL = /^[^\s@]{1,64}@[^\s@]{1,190}\.[^\s@]{2,}$/;
const FROM = "Graxify <noreply@graxify.my.id>";
const MAX_PHOTO = 200 * 1024;       // bytes; the apps send a small square JPEG
const MAX_BACKUP = 1024 * 1024;     // characters of JSON
const MAX_SHARED = 50;              // playlists shown on a profile
const MAX_SHARED_SONGS = 1000;
const NOW_FRESH = 15 * 60 * 1000;    // a song sent longer ago than this is no longer "listening now"
const ACTIVITY_KEPT = 24 * 3600 * 1000;
const MAX_COLLABS = 50;              // made or joined, per person
const MAX_COLLAB_SONGS = 500;
const MAX_COLLAB_MEMBERS = 20;

class Problem extends Error {
  constructor(status, code) {
    super(code);
    this.status = status;
    this.code = code;
  }
}

function clean(value, max) {
  return String(value == null ? "" : value).replace(/[\u0000-\u001f\u007f]/g, " ").trim().slice(0, max);
}

function simplify(text) {
  return String(text || "").toLowerCase().replace(/[([].*?[)\]]/g, "").replace(/[^\p{L}\p{N}]/gu, "");
}

async function sha256(text) {
  const bytes = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text)));
  return Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join("");
}

function randomToken() {
  const bytes = new Uint8Array(32);
  crypto.getRandomValues(bytes);
  return btoa(String.fromCharCode(...bytes)).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

function randomCode() {
  // Uniform over 000000–999999: values at the top of the 32-bit range are drawn again.
  const limit = Math.floor(0x100000000 / 1000000) * 1000000;
  const word = new Uint32Array(1);
  do crypto.getRandomValues(word); while (word[0] >= limit);
  return String(word[0] % 1000000).padStart(6, "0");
}

function sameText(a, b) {
  if (a.length !== b.length) return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++) diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return diff === 0;
}

function publicUser(row) {
  return { handle: row.handle, name: row.name, photo: row.photo || null };
}

export function isAccountPath(path) {
  return /^\/(auth|me|friends|follow|users|blend|photo|collabs)(\/|$)/.test(path);
}

export async function handleAccounts(request, env, url, json) {
  try {
    if (!env.DB) throw new Problem(503, "accounts-unavailable");
    const path = url.pathname;
    const method = request.method;
    const big = path === "/me/photo" || path === "/me/backup";
    const body = method === "POST" || method === "PUT" || method === "PATCH" ? await readBody(request, big ? 1536 * 1024 : 256 * 1024) : {};

    // Photos are public, like the profile itself, so they can be shown with a plain link.
    let match = path.match(/^\/photo\/([^/]+)$/);
    if (match && method === "GET") return await photo(env, match[1]);

    if (path === "/auth/start" && method === "POST") return json(await startSignIn(env, body, request));
    if (path === "/auth/verify" && method === "POST") return json(await verifyCode(env, body));

    const me = await signedIn(env, request);
    if (path === "/auth/logout" && method === "POST") {
      await env.DB.prepare("DELETE FROM sessions WHERE token = ?").bind(me.session).run();
      return json({ ok: true });
    }
    if (path === "/me" && method === "GET") return json(await myProfile(env, me));
    if (path === "/me" && method === "PATCH") return json(await changeProfile(env, me, body));
    if (path === "/me" && method === "DELETE") {
      await deleteAccount(env, me.id);
      return json({ ok: true });
    }
    if (path === "/me/taste" && method === "PUT") return json(await saveTaste(env, me, body));
    if (path === "/me/photo" && method === "PUT") return json(await savePhoto(env, me, body));
    if (path === "/me/photo" && method === "DELETE") {
      await env.DB.batch([
        env.DB.prepare("DELETE FROM photos WHERE user_id = ?").bind(me.id),
        env.DB.prepare("UPDATE users SET photo = NULL WHERE id = ?").bind(me.id),
      ]);
      return json({ photo: null });
    }
    if (path === "/me/backup" && method === "PUT") return json(await saveBackup(env, me, body));
    if (path === "/me/sync" && method === "POST") return json(await syncLibrary(env, me, body));
    if (path === "/me/backup" && method === "GET") {
      const row = await env.DB.prepare("SELECT data, updated FROM backups WHERE user_id = ?").bind(me.id).first();
      return json(row ? { data: JSON.parse(row.data), updated: row.updated } : { data: null, updated: null });
    }
    if (path === "/friends" && method === "GET") return json(await friends(env, me));
    if (path === "/friends/activity" && method === "GET") return json(await activity(env, me));
    if (path === "/me/now" && method === "PUT") return json(await saveNow(env, me, body));
    if (path === "/me/stats" && method === "PUT") return json(await saveStats(env, me, body));
    if (path === "/collabs" && method === "GET") return json(await collabList(env, me));
    if (path === "/collabs" && method === "POST") return json(await collabCreate(env, me, body));
    match = path.match(/^\/collabs\/([\w-]{1,40})$/);
    if (match && method === "GET") return json(await collabView(env, await collabFor(env, me, match[1])));
    if (match && method === "PATCH") return json(await collabRename(env, me, await collabFor(env, me, match[1]), body));
    if (match && method === "DELETE") return json(await collabLeave(env, me, await collabFor(env, me, match[1])));
    match = path.match(/^\/collabs\/([\w-]{1,40})\/songs$/);
    if (match && method === "POST") return json(await collabSongs(env, me, await collabFor(env, me, match[1]), body));
    match = path.match(/^\/collabs\/([\w-]{1,40})\/members$/);
    if (match && method === "POST") return json(await collabInvite(env, me, await collabFor(env, me, match[1]), body));
    if (path === "/users" && method === "GET") return json(await search(env, me, url.searchParams.get("q")));

    match = path.match(/^\/users\/([^/]+)$/);
    if (match && method === "GET") return json(await profile(env, me, await userByHandle(env, match[1])));
    match = path.match(/^\/users\/([^/]+)\/(followers|following)$/);
    if (match && method === "GET") return json(await followList(env, me, await userByHandle(env, match[1]), match[2]));
    match = path.match(/^\/users\/([^/]+)\/playlists\/([^/]+)$/);
    if (match && method === "GET") return json(await sharedPlaylist(env, await userByHandle(env, match[1]), decodeURIComponent(match[2])));
    match = path.match(/^\/follow\/([^/]+)$/);
    if (match && (method === "POST" || method === "DELETE")) {
      const other = await userByHandle(env, match[1]);
      if (other.id === me.id) throw new Problem(400, "self");
      if (method === "POST") {
        await env.DB.prepare("INSERT OR IGNORE INTO follows (follower, followee, created) VALUES (?, ?, ?)").bind(me.id, other.id, Date.now()).run();
      } else {
        await env.DB.prepare("DELETE FROM follows WHERE follower = ? AND followee = ?").bind(me.id, other.id).run();
      }
      return json(await profile(env, me, other));
    }
    match = path.match(/^\/blend\/([^/]+)$/);
    if (match && method === "GET") return json(await blend(env, me, await userByHandle(env, match[1])));
    throw new Problem(404, "not-found");
  } catch (error) {
    if (error instanceof Problem) return json({ error: error.code }, error.status);
    console.log("accounts error", error && error.stack);
    return json({ error: "server" }, 500);
  }
}

async function readBody(request, limit) {
  const text = await request.text();
  if (text.length > limit) throw new Problem(413, "too-large");
  if (!text) return {};
  try {
    const value = JSON.parse(text);
    return value && typeof value === "object" ? value : {};
  } catch (e) {
    throw new Problem(400, "bad-request");
  }
}

// ── Signing in ──

async function startSignIn(env, body, request) {
  const email = clean(body.email, 254).toLowerCase();
  if (!EMAIL.test(email)) throw new Problem(400, "bad-email");
  const language = body.language === "id" ? "id" : "en";
  const now = Date.now();
  const ip = request.headers.get("CF-Connecting-IP") || "unknown";
  const ipKey = "ip:" + (await sha256(ip));

  const recent = await env.DB.prepare("SELECT COUNT(*) AS n, MAX(created) AS last FROM code_log WHERE key = ? AND created > ?")
    .bind(email, now - 3600000).first();
  if (recent.last && now - recent.last < RESEND_WAIT) throw new Problem(429, "wait");
  if (recent.n >= CODES_PER_HOUR) throw new Problem(429, "too-many");
  const fromIp = await env.DB.prepare("SELECT COUNT(*) AS n FROM code_log WHERE key = ? AND created > ?").bind(ipKey, now - 3600000).first();
  if (fromIp.n >= CODES_PER_HOUR_IP) throw new Problem(429, "too-many");

  const code = randomCode();
  await env.DB.batch([
    env.DB.prepare("INSERT OR REPLACE INTO codes (email, hash, expires, attempts) VALUES (?, ?, ?, 0)")
      .bind(email, await sha256(email + "|" + code), now + CODE_LIFETIME),
    env.DB.prepare("INSERT INTO code_log (key, created) VALUES (?, ?), (?, ?)").bind(email, now, ipKey, now),
    env.DB.prepare("DELETE FROM code_log WHERE created < ?").bind(now - 86400000),
  ]);
  await sendCode(env, email, code, language);
  return { ok: true, expires: CODE_LIFETIME / 1000 };
}

async function sendCode(env, email, code, language) {
  if (!env.RESEND_API_KEY) {
    // Only for `wrangler dev` with DEV_LOG_CODES=1 in .dev.vars; the real server has no such setting.
    if (env.DEV_LOG_CODES === "1") {
      console.log("DEV sign-in code for " + email + ": " + code);
      return;
    }
    throw new Problem(503, "email-unavailable");
  }
  const id = language === "id";
  const subject = (id ? "Kode masuk Graxify: " : "Your Graxify sign-in code: ") + code;
  const lines = id
    ? ["Kode masuk Graxify kamu:", code, "Kode ini berlaku 10 menit. Kalau kamu tidak sedang masuk ke Graxify, abaikan email ini."]
    : ["Your Graxify sign-in code:", code, "It works for 10 minutes. If you are not signing in to Graxify, you can ignore this email."];
  const html = '<div style="font-family:Segoe UI,Arial,sans-serif;max-width:420px;margin:auto;padding:24px;color:#1b1f22">' +
    '<p style="font-size:15px">' + lines[0] + '</p>' +
    '<p style="font-size:34px;letter-spacing:8px;font-weight:700;margin:18px 0;color:#111">' + code + '</p>' +
    '<p style="font-size:13px;color:#5b6468">' + lines[2] + '</p></div>';
  const reply = await fetch("https://api.resend.com/emails", {
    method: "POST",
    headers: { Authorization: "Bearer " + env.RESEND_API_KEY, "Content-Type": "application/json" },
    body: JSON.stringify({ from: env.EMAIL_FROM || FROM, to: [email], subject, text: lines.join("\n\n"), html }),
  });
  if (!reply.ok) {
    console.log("resend failed " + reply.status + " " + (await reply.text()).slice(0, 300));
    throw new Problem(502, "email-failed");
  }
}

async function verifyCode(env, body) {
  const email = clean(body.email, 254).toLowerCase();
  const code = clean(body.code, 12).replace(/\D/g, "");
  if (!EMAIL.test(email) || code.length !== 6) throw new Problem(400, "bad-code");
  const now = Date.now();
  const row = await env.DB.prepare("SELECT hash, expires, attempts FROM codes WHERE email = ?").bind(email).first();
  if (!row || row.expires < now) throw new Problem(400, "expired");
  if (row.attempts >= CODE_ATTEMPTS) throw new Problem(429, "too-many");
  if (!sameText(row.hash, await sha256(email + "|" + code))) {
    await env.DB.prepare("UPDATE codes SET attempts = attempts + 1 WHERE email = ?").bind(email).run();
    throw new Problem(400, row.attempts + 1 >= CODE_ATTEMPTS ? "too-many" : "wrong-code");
  }
  await env.DB.prepare("DELETE FROM codes WHERE email = ?").bind(email).run();

  let user = await env.DB.prepare("SELECT id, handle, name FROM users WHERE email = ?").bind(email).first();
  let created = false;
  if (!user) {
    const name = clean(body.name, 40) || email.split("@")[0].slice(0, 40);
    const handle = await freeHandle(env, email.split("@")[0]);
    const id = crypto.randomUUID();
    await env.DB.prepare("INSERT INTO users (id, email, handle, name, taste, created) VALUES (?, ?, ?, ?, '[]', ?)")
      .bind(id, email, handle, name, now).run();
    user = { id, handle, name };
    created = true;
  }
  const token = randomToken();
  await env.DB.batch([
    env.DB.prepare("INSERT INTO sessions (token, user_id, created, used) VALUES (?, ?, ?, ?)").bind(await sha256(token), user.id, now, now),
    env.DB.prepare("DELETE FROM sessions WHERE used < ?").bind(now - SESSION_LIFETIME),
  ]);
  return { token, created, handle: user.handle, name: user.name };
}

async function freeHandle(env, start) {
  let base = simplify(start).replace(/[^a-z0-9]/g, "").slice(0, 14);
  if (base.length < 3) base = "user";
  for (let attempt = 0; attempt < 20; attempt++) {
    const handle = attempt === 0 ? base : base + Math.floor(1000 + Math.random() * 9000);
    const taken = await env.DB.prepare("SELECT 1 FROM users WHERE handle = ?").bind(handle).first();
    if (!taken) return handle;
  }
  return "user" + randomToken().replace(/[^a-z0-9]/g, "").slice(0, 10);
}

async function signedIn(env, request) {
  const header = request.headers.get("Authorization") || "";
  const token = header.startsWith("Bearer ") ? header.slice(7).trim() : "";
  if (!token || token.length > 100) throw new Problem(401, "signed-out");
  const hash = await sha256(token);
  const now = Date.now();
  const row = await env.DB.prepare(
    "SELECT u.id, u.email, u.handle, u.name, u.photo, u.show_follows, u.show_activity, s.used FROM sessions s JOIN users u ON u.id = s.user_id WHERE s.token = ?").bind(hash).first();
  if (!row || row.used < now - SESSION_LIFETIME) throw new Problem(401, "signed-out");
  if (now - row.used > 3600000) await env.DB.prepare("UPDATE sessions SET used = ? WHERE token = ?").bind(now, hash).run();
  return { ...row, session: hash };
}

// ── Profile ──

async function counts(env, id) {
  const row = await env.DB.prepare(
    "SELECT (SELECT COUNT(*) FROM follows WHERE followee = ?) AS followers, (SELECT COUNT(*) FROM follows WHERE follower = ?) AS following")
    .bind(id, id).first();
  return { followers: row.followers, followingCount: row.following };
}

async function myProfile(env, me) {
  const backup = await env.DB.prepare("SELECT updated FROM backups WHERE user_id = ?").bind(me.id).first();
  return {
    handle: me.handle, name: me.name, email: me.email, photo: me.photo || null, showFollows: !!me.show_follows,
    showActivity: !!me.show_activity, stats: await statsOf(env, me.id, true),
    ...(await counts(env, me.id)), backedUp: backup ? backup.updated : null, playlists: await sharedList(env, me.id),
  };
}

async function changeProfile(env, me, body) {
  if (body.showFollows !== undefined) {
    me.show_follows = body.showFollows ? 1 : 0;
    await env.DB.prepare("UPDATE users SET show_follows = ? WHERE id = ?").bind(me.show_follows, me.id).run();
  }
  if (body.showActivity !== undefined) {
    me.show_activity = body.showActivity ? 1 : 0;
    await env.DB.prepare("UPDATE users SET show_activity = ?" + (me.show_activity ? "" : ", now_song = NULL, now_at = NULL") + " WHERE id = ?")
      .bind(me.show_activity, me.id).run();
  }
  if (body.name !== undefined) {
    const name = clean(body.name, 40);
    if (!name) throw new Problem(400, "bad-name");
    await env.DB.prepare("UPDATE users SET name = ? WHERE id = ?").bind(name, me.id).run();
    me.name = name;
  }
  if (body.handle !== undefined) {
    const handle = clean(body.handle, 40).toLowerCase().replace(/^@/, "");
    if (!HANDLE.test(handle)) throw new Problem(400, "bad-handle");
    if (handle !== me.handle) {
      const taken = await env.DB.prepare("SELECT 1 FROM users WHERE handle = ?").bind(handle).first();
      if (taken) throw new Problem(409, "handle-taken");
      await env.DB.prepare("UPDATE users SET handle = ? WHERE id = ?").bind(handle, me.id).run();
      me.handle = handle;
    }
  }
  return { handle: me.handle, name: me.name, email: me.email, photo: me.photo || null, showFollows: !!me.show_follows, showActivity: !!me.show_activity };
}

async function deleteAccount(env, id) {
  await env.DB.batch([
    env.DB.prepare("DELETE FROM sessions WHERE user_id = ?").bind(id),
    env.DB.prepare("DELETE FROM photos WHERE user_id = ?").bind(id),
    env.DB.prepare("DELETE FROM backups WHERE user_id = ?").bind(id),
    env.DB.prepare("DELETE FROM shared_playlists WHERE user_id = ?").bind(id),
    env.DB.prepare("DELETE FROM follows WHERE follower = ? OR followee = ?").bind(id, id),
    env.DB.prepare("DELETE FROM collab_members WHERE user_id = ?").bind(id),
    env.DB.prepare("DELETE FROM collab_members WHERE collab_id IN (SELECT id FROM collabs WHERE owner = ?)").bind(id),
    env.DB.prepare("DELETE FROM collabs WHERE owner = ?").bind(id),
    env.DB.prepare("DELETE FROM users WHERE id = ?").bind(id),
  ]);
}

// The player sends the songs it knows you like best (most played, imported history); only mutuals see them, as a Blend.
async function saveTaste(env, me, body) {
  const songs = Array.isArray(body.songs) ? body.songs : [];
  const taste = [];
  const seen = new Set();
  for (const song of songs) {
    if (!song || typeof song !== "object") continue;
    const title = clean(song.title, 200);
    const artist = clean(song.artist, 200);
    const key = simplify(artist) + "|" + simplify(title);
    if (!title || seen.has(key)) continue;
    seen.add(key);
    const videoId = /^[\w-]{11}$/.test(String(song.videoId || "")) ? song.videoId : undefined;
    const plays = Math.max(1, Math.min(1000000, Math.floor(Number(song.plays) || 1)));
    taste.push(videoId ? { title, artist, videoId, plays } : { title, artist, plays });
    if (taste.length >= MAX_TASTE) break;
  }
  await env.DB.prepare("UPDATE users SET taste = ? WHERE id = ?").bind(JSON.stringify(taste), me.id).run();
  return { ok: true, songs: taste.length };
}

// A small square picture: JPEG, PNG or WebP, sent as base64.
async function savePhoto(env, me, body) {
  let bytes;
  try {
    bytes = Uint8Array.from(atob(String(body.data || "")), (c) => c.charCodeAt(0));
  } catch (e) {
    throw new Problem(400, "bad-photo");
  }
  if (bytes.length === 0) throw new Problem(400, "bad-photo");
  if (bytes.length > MAX_PHOTO) throw new Problem(413, "too-large");
  const jpeg = bytes[0] === 0xff && bytes[1] === 0xd8;
  const png = bytes[0] === 0x89 && bytes[1] === 0x50 && bytes[2] === 0x4e && bytes[3] === 0x47;
  const webp = bytes.length > 12 && String.fromCharCode(...bytes.slice(0, 4)) === "RIFF" && String.fromCharCode(...bytes.slice(8, 12)) === "WEBP";
  if (!jpeg && !png && !webp) throw new Problem(400, "bad-photo");
  const version = Date.now();
  await env.DB.batch([
    env.DB.prepare("INSERT OR REPLACE INTO photos (user_id, type, data) VALUES (?, ?, ?)")
      .bind(me.id, jpeg ? "image/jpeg" : png ? "image/png" : "image/webp", bytes),
    env.DB.prepare("UPDATE users SET photo = ? WHERE id = ?").bind(version, me.id),
  ]);
  return { photo: version };
}

async function photo(env, raw) {
  const handle = decodeURIComponent(raw).toLowerCase().replace(/^@/, "");
  const row = HANDLE.test(handle) ? await env.DB.prepare(
    "SELECT p.type, p.data FROM photos p JOIN users u ON u.id = p.user_id WHERE u.handle = ?").bind(handle).first() : null;
  if (!row) return new Response("", { status: 404, headers: { "Access-Control-Allow-Origin": "*" } });
  return new Response(new Uint8Array(row.data), {
    headers: { "Content-Type": row.type, "Cache-Control": "public, max-age=86400", "Access-Control-Allow-Origin": "*" },
  });
}

function cleanSong(song) {
  if (!song || typeof song !== "object") return null;
  const title = clean(song.title, 200);
  if (!title) return null;
  const out = { title, artist: clean(song.artist, 200) };
  const album = clean(song.album, 200);
  if (album) out.album = album;
  const duration = Math.floor(Number(song.duration) || 0);
  if (duration > 0 && duration < 100000) out.duration = duration;
  if (/^[\w-]{11}$/.test(String(song.videoId || ""))) out.videoId = song.videoId;
  // Songs from Audius and Jamendo are found again by their id on any device.
  else if (/^(audius|jamendo):[\w-]{1,40}$/.test(String(song.path || ""))) out.path = song.path;
  return out;
}

// The whole library of the player, so a new device (or a fresh install) gets it back after signing in.
// Playlists marked public are also shown on the profile.
async function saveBackup(env, me, body) {
  const data = body.data;
  if (!data || typeof data !== "object" || Array.isArray(data)) throw new Problem(400, "bad-backup");
  const text = JSON.stringify(data);
  if (text.length > MAX_BACKUP) throw new Problem(413, "too-large");
  const playlists = Array.isArray(data.playlists) ? data.playlists : [];
  const shared = [];
  for (const playlist of playlists) {
    if (!playlist || typeof playlist !== "object" || playlist.public !== true) continue;
    const id = clean(playlist.id, 64);
    const name = clean(playlist.name, 100);
    if (!id || !name || shared.some((p) => p.id === id)) continue;
    const songs = (Array.isArray(playlist.songs) ? playlist.songs : []).map(cleanSong).filter(Boolean).slice(0, MAX_SHARED_SONGS);
    shared.push({ id, name, songs });
    if (shared.length >= MAX_SHARED) break;
  }
  const now = Date.now();
  await env.DB.batch([
    env.DB.prepare("INSERT OR REPLACE INTO backups (user_id, data, updated) VALUES (?, ?, ?)").bind(me.id, text, now),
    env.DB.prepare("DELETE FROM shared_playlists WHERE user_id = ?").bind(me.id),
    ...shared.map((p, i) => env.DB.prepare("INSERT INTO shared_playlists (user_id, id, name, songs, position) VALUES (?, ?, ?, ?, ?)")
      .bind(me.id, p.id, p.name, JSON.stringify(p.songs), i)),
  ]);
  return { ok: true, updated: now, shared: shared.length };
}

// ── Sync: playlists and favorites follow you between devices ──
// Each device sends what changed since its last sync (playlists with the time they changed, deleted playlists,
// favorites added and removed); the newest change of each playlist wins. The answer is the merged library, which the
// device then shows. Listening history and recently played are kept as sent, as in the backup.

const DELETED_KEPT = 90 * 24 * 3600 * 1000;

function songKey(song) {
  if (!song || typeof song !== "object") return "";
  if (song.videoId) return "v:" + song.videoId;
  if (song.path) return "p:" + song.path;
  return "t:" + String(song.artist || "").toLowerCase() + "|" + String(song.title || "").toLowerCase();
}

function syncSong(song) {
  if (!song || typeof song !== "object") return null;
  const out = cleanSong(song);
  if (!out) return null;
  // Your own files keep their path, so the device they are on finds them again.
  const path = clean(song.path, 1000);
  if (path && !out.videoId) out.path = path;
  return out;
}

function syncSongs(list, limit) {
  return (Array.isArray(list) ? list : []).map(syncSong).filter(Boolean).slice(0, limit);
}

async function syncLibrary(env, me, body) {
  const row = await env.DB.prepare("SELECT data FROM backups WHERE user_id = ?").bind(me.id).first();
  let doc = {};
  try { doc = row ? JSON.parse(row.data) : {}; } catch (e) { doc = {}; }
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) doc = {};
  const playlists = (Array.isArray(doc.playlists) ? doc.playlists : []).filter((p) => p && typeof p === "object" && p.id);
  const deleted = doc.deleted && typeof doc.deleted === "object" ? doc.deleted : {};
  let favorites = Array.isArray(doc.favorites) ? doc.favorites : [];
  const now = Date.now();
  let changed = false;

  // A device signing in for the first time: its playlists with the same name as one in the account are joined to it.
  const adopt = body.first === true;
  for (const item of Array.isArray(body.changed) ? body.changed.slice(0, 500) : []) {
    if (!item || typeof item !== "object") continue;
    const id = clean(item.id, 64);
    const name = clean(item.name, 100);
    if (!id || !name) continue;
    const at = Math.min(Number(item.at) || now, now);
    const songs = syncSongs(item.songs, 5000);
    let index = playlists.findIndex((p) => p.id === id);
    if (adopt && !((deleted[id] || 0) >= at)) {
      // The copy on this device may be old (signed out a while ago), so it only adds its songs to the account's one.
      const same = index >= 0 ? index : playlists.findIndex((p) => String(p.name).toLowerCase() === name.toLowerCase());
      if (same >= 0) {
        const have = Array.isArray(playlists[same].songs) ? playlists[same].songs : [];
        const keys = new Set(have.map(songKey));
        const extra = songs.filter((s) => !keys.has(songKey(s)));
        if (extra.length || (item.public === true && !playlists[same].public)) {
          playlists[same] = { ...playlists[same], songs: have.concat(extra), public: playlists[same].public || item.public === true, modified: now };
          changed = true;
        }
        continue;
      }
    }
    if ((deleted[id] || 0) >= at) continue;
    if (index >= 0 && (Number(playlists[index].modified) || 0) > at) continue;
    const playlist = { id, name, public: item.public === true, songs, modified: at };
    if (index >= 0) playlists[index] = playlist;
    else playlists.push(playlist);
    delete deleted[id];
    changed = true;
  }
  for (const item of Array.isArray(body.deleted) ? body.deleted.slice(0, 500) : []) {
    const id = clean(item && item.id, 64);
    if (!id) continue;
    const at = Math.min(Number(item.at) || now, now);
    const index = playlists.findIndex((p) => p.id === id);
    if (index >= 0 && (Number(playlists[index].modified) || 0) > at) continue;
    if (index >= 0) playlists.splice(index, 1);
    deleted[id] = Math.max(deleted[id] || 0, at);
    changed = true;
  }
  for (const [id, at] of Object.entries(deleted)) if (now - at > DELETED_KEPT) delete deleted[id];

  const fav = body.favorites && typeof body.favorites === "object" ? body.favorites : {};
  const removed = new Set((Array.isArray(fav.removed) ? fav.removed : []).map(String));
  if (removed.size) {
    const before = favorites.length;
    favorites = favorites.filter((s) => !removed.has(songKey(s)));
    changed = changed || favorites.length !== before;
  }
  const have = new Set(favorites.map(songKey));
  for (const song of syncSongs(fav.added, 2000)) {
    const key = songKey(song);
    if (have.has(key)) continue;
    have.add(key);
    favorites.unshift(song);
    changed = true;
  }
  favorites = favorites.slice(0, 5000);

  if (Array.isArray(body.recent)) {
    const recent = syncSongs(body.recent, 100);
    if (JSON.stringify(recent) !== JSON.stringify(doc.recent || [])) { doc.recent = recent; changed = true; }
  }
  if (Array.isArray(body.history)) {
    const history = body.history.slice(0, 200);
    if (JSON.stringify(history) !== JSON.stringify(doc.history || [])) { doc.history = history; changed = true; }
  }

  let version = Number(doc.syncVersion) || 0;
  const updated = changed || !row ? now : Number(doc.syncUpdated) || now;
  if (changed || !row) {
    version += 1;
    const next = { ...doc, version: 1, app: clean(body.app, 20) || doc.app || "", playlists, deleted, favorites,
      syncVersion: version, syncUpdated: updated };
    await saveBackup(env, me, { data: next });
    doc = next;
  }
  return { version, updated, playlists, favorites, recent: Array.isArray(doc.recent) ? doc.recent : [] };
}

async function sharedList(env, userId) {
  const rows = await env.DB.prepare("SELECT id, name, songs FROM shared_playlists WHERE user_id = ? ORDER BY position").bind(userId).all();
  return rows.results.map((r) => {
    const songs = JSON.parse(r.songs);
    const cover = songs.find((s) => s.videoId);
    return { id: r.id, name: r.name, count: songs.length, ...(cover ? { cover: cover.videoId } : {}) };
  });
}

async function sharedPlaylist(env, owner, id) {
  const row = await env.DB.prepare("SELECT id, name, songs FROM shared_playlists WHERE user_id = ? AND id = ?").bind(owner.id, id).first();
  if (!row) throw new Problem(404, "no-playlist");
  return { id: row.id, name: row.name, owner: publicUser(owner), songs: JSON.parse(row.songs) };
}

// ── People ──

async function userByHandle(env, raw) {
  const handle = decodeURIComponent(raw).toLowerCase().replace(/^@/, "");
  if (!HANDLE.test(handle)) throw new Problem(404, "no-user");
  const user = await env.DB.prepare("SELECT id, handle, name, taste, photo, show_follows FROM users WHERE handle = ?").bind(handle).first();
  if (!user) throw new Problem(404, "no-user");
  return user;
}

async function relation(env, me, other) {
  const rows = await env.DB.prepare("SELECT follower FROM follows WHERE (follower = ? AND followee = ?) OR (follower = ? AND followee = ?)")
    .bind(me.id, other.id, other.id, me.id).all();
  const following = rows.results.some((r) => r.follower === me.id);
  const followsYou = rows.results.some((r) => r.follower === other.id);
  return { following, followsYou, mutual: following && followsYou };
}

async function profile(env, me, other) {
  const self = other.id === me.id;
  const visible = self || !!other.show_follows;
  return {
    ...publicUser(other), self, ...(await relation(env, me, other)), showFollows: !!other.show_follows,
    ...(visible ? await counts(env, other.id) : { followers: null, followingCount: null }),
    playlists: await sharedList(env, other.id),
    stats: await statsOf(env, other.id, self),
  };
}

// Who follows someone, or whom they follow; hidden when they chose so. "following" tells whether you follow each one.
async function followList(env, me, other, which) {
  if (other.id !== me.id && !other.show_follows) throw new Problem(403, "hidden");
  const sql = which === "followers"
    ? "SELECT u.handle, u.name, u.photo, u.id FROM follows f JOIN users u ON u.id = f.follower WHERE f.followee = ? ORDER BY f.created DESC LIMIT 500"
    : "SELECT u.handle, u.name, u.photo, u.id FROM follows f JOIN users u ON u.id = f.followee WHERE f.follower = ? ORDER BY f.created DESC LIMIT 500";
  const rows = (await env.DB.prepare(sql).bind(other.id).all()).results;
  const mine = new Set((await env.DB.prepare("SELECT followee FROM follows WHERE follower = ?").bind(me.id).all()).results.map((r) => r.followee));
  return { users: rows.map((r) => ({ ...publicUser(r), self: r.id === me.id, following: mine.has(r.id) })) };
}

async function friends(env, me) {
  const following = await env.DB.prepare(
    "SELECT u.handle, u.name, u.photo, EXISTS (SELECT 1 FROM follows b WHERE b.follower = u.id AND b.followee = ?) AS back " +
    "FROM follows f JOIN users u ON u.id = f.followee WHERE f.follower = ? ORDER BY f.created DESC").bind(me.id, me.id).all();
  const followers = await env.DB.prepare(
    "SELECT u.handle, u.name, u.photo, EXISTS (SELECT 1 FROM follows b WHERE b.follower = ? AND b.followee = u.id) AS back " +
    "FROM follows f JOIN users u ON u.id = f.follower WHERE f.followee = ? ORDER BY f.created DESC").bind(me.id, me.id).all();
  const shape = (rows) => rows.results.map((r) => ({ handle: r.handle, name: r.name, photo: r.photo || null, mutual: !!r.back }));
  return { following: shape(following), followers: shape(followers) };
}

async function search(env, me, query) {
  const text = clean(query, 40).toLowerCase().replace(/^@/, "");
  if (text.length < 2) return { users: [] };
  const like = text.replace(/[%_\\]/g, (c) => "\\" + c) + "%";
  const rows = await env.DB.prepare(
    "SELECT handle, name, photo FROM users WHERE (handle LIKE ? ESCAPE '\\' OR lower(name) LIKE ? ESCAPE '\\') AND id != ? ORDER BY handle = ? DESC, handle LIMIT 10")
    .bind(like, like, me.id, text).all();
  return { users: rows.results.map(publicUser) };
}

// ── Blend ──
// Songs you both like come first, then turns: one of yours, one of theirs, most played first.

async function blend(env, me, other) {
  if (other.id === me.id) throw new Problem(400, "self");
  const rel = await relation(env, me, other);
  if (!rel.mutual) throw new Problem(403, "not-mutual");
  const mine = JSON.parse((await env.DB.prepare("SELECT taste FROM users WHERE id = ?").bind(me.id).first()).taste || "[]");
  const theirs = JSON.parse(other.taste || "[]");
  return { with: publicUser(other), me: { handle: me.handle, name: me.name }, ...mixTastes(mine, theirs, me.handle, other.handle) };
}

export function mixTastes(mine, theirs, meHandle, otherHandle) {
  const key = (s) => simplify(s.artist) + "|" + simplify(s.title);
  const byPlays = (list) => [...list].sort((a, b) => (b.plays || 1) - (a.plays || 1));
  const theirKeys = new Map(theirs.map((s) => [key(s), s]));
  const shared = [];
  for (const song of mine) {
    const other = theirKeys.get(key(song));
    if (other) shared.push({ ...song, videoId: song.videoId || other.videoId, plays: (song.plays || 1) + (other.plays || 1) });
  }
  const sharedKeys = new Set(shared.map(key));
  const songs = byPlays(shared).map((s) => ({ title: s.title, artist: s.artist, videoId: s.videoId, from: [meHandle, otherHandle] }));
  const a = byPlays(mine.filter((s) => !sharedKeys.has(key(s))));
  const b = byPlays(theirs.filter((s) => !sharedKeys.has(key(s))));
  for (let i = 0; songs.length < BLEND_SIZE && (i < a.length || i < b.length); i++) {
    if (i < a.length) songs.push({ title: a[i].title, artist: a[i].artist, videoId: a[i].videoId, from: [meHandle] });
    if (songs.length < BLEND_SIZE && i < b.length) songs.push({ title: b[i].title, artist: b[i].artist, videoId: b[i].videoId, from: [otherHandle] });
  }
  songs.length = Math.min(songs.length, BLEND_SIZE);
  for (const song of songs) if (!song.videoId) delete song.videoId;

  // Taste match: shared songs count fully, shared artists count half.
  const artists = (list) => new Set(list.map((s) => simplify(s.artist)).filter(Boolean));
  const artistsA = artists(mine), artistsB = artists(theirs);
  const sharedArtists = [...artistsA].filter((x) => artistsB.has(x)).length;
  // Short lists would match too easily: the score counts at least 20 songs and 10 artists.
  const smaller = Math.max(20, Math.min(mine.length, theirs.length));
  const smallerArtists = Math.max(10, Math.min(artistsA.size, artistsB.size));
  const score = shared.length + sharedArtists === 0 ? 0 : Math.round(100 * Math.min(1,
    0.6 * (shared.length / smaller) + 0.4 * (sharedArtists / smallerArtists)));
  return { score, songs };
}

// ── Listening now ──
// The player sends the song it plays (on each new song and every few minutes); mutuals see it while it is fresh,
// and the last one for a day. Nothing is kept when "show what I listen to" is off.

function nowSong(song) {
  const out = cleanSong(song);
  if (!out) return null;
  delete out.duration;
  return out;
}

async function saveNow(env, me, body) {
  if (!me.show_activity) return { ok: true, shown: false };
  const song = body && body.song ? nowSong(body.song) : null;
  await env.DB.prepare("UPDATE users SET now_song = ?, now_at = ? WHERE id = ?")
    .bind(song ? JSON.stringify(song) : null, song ? Date.now() : null, me.id).run();
  return { ok: true, shown: true };
}

async function activity(env, me) {
  const now = Date.now();
  const rows = await env.DB.prepare(
    "SELECT u.handle, u.name, u.photo, u.now_song, u.now_at FROM follows f JOIN users u ON u.id = f.followee " +
    "WHERE f.follower = ? AND u.show_activity = 1 AND u.now_song IS NOT NULL AND u.now_at > ? " +
    "AND EXISTS (SELECT 1 FROM follows b WHERE b.follower = u.id AND b.followee = ?) ORDER BY u.now_at DESC LIMIT 50")
    .bind(me.id, now - ACTIVITY_KEPT, me.id).all();
  return {
    friends: rows.results.map((r) => ({ ...publicUser(r), song: JSON.parse(r.now_song), at: r.now_at, live: now - r.now_at < NOW_FRESH })),
  };
}

// ── Stats on the profile: top artists this month ──

async function saveStats(env, me, body) {
  const artists = [];
  for (const item of Array.isArray(body.topArtists) ? body.topArtists : []) {
    const name = clean(item && item.name, 100);
    if (!name || artists.some((a) => a.name.toLowerCase() === name.toLowerCase())) continue;
    artists.push({ name, plays: Math.max(0, Math.min(1000000, Math.floor(Number(item.plays) || 0))) });
    if (artists.length >= 10) break;
  }
  const minutes = Math.max(0, Math.min(1000000, Math.floor(Number(body.minutes) || 0)));
  const month = /^\d{4}-\d{2}$/.test(String(body.month || "")) ? body.month : new Date().toISOString().slice(0, 7);
  await env.DB.prepare("UPDATE users SET stats = ? WHERE id = ?").bind(JSON.stringify({ month, topArtists: artists, minutes }), me.id).run();
  return { ok: true };
}

async function statsOf(env, id, self) {
  const row = await env.DB.prepare("SELECT stats, show_activity FROM users WHERE id = ?").bind(id).first();
  if (!row || !row.stats || (!self && !row.show_activity)) return null;
  const stats = JSON.parse(row.stats);
  // Only this month's (or last month's, early in a month) are shown.
  const month = new Date().toISOString().slice(0, 7);
  const last = new Date(Date.now() - 20 * 24 * 3600 * 1000).toISOString().slice(0, 7);
  return stats.month === month || stats.month === last ? stats : null;
}

// ── Playlists made together ──
// Whoever makes one can invite mutuals; every member can add and remove songs, rename only by the maker.
// Songs carry who added them. Members change songs by sending what they added and removed since they last looked.

function collabId() {
  const bytes = crypto.getRandomValues(new Uint8Array(9));
  return Array.from(bytes, (b) => "abcdefghijkmnpqrstuvwxyz23456789"[b % 32]).join("");
}

async function collabFor(env, me, id) {
  const row = await env.DB.prepare(
    "SELECT c.* FROM collabs c WHERE c.id = ? AND (c.owner = ? OR EXISTS (SELECT 1 FROM collab_members m WHERE m.collab_id = c.id AND m.user_id = ?))")
    .bind(id, me.id, me.id).first();
  if (!row) throw new Problem(404, "no-collab");
  return row;
}

async function collabView(env, row) {
  const members = await env.DB.prepare(
    "SELECT u.id, u.handle, u.name, u.photo FROM users u WHERE u.id = ? OR u.id IN (SELECT user_id FROM collab_members WHERE collab_id = ?)")
    .bind(row.owner, row.id).all();
  const list = members.results.sort((a, b) => (a.id === row.owner ? -1 : b.id === row.owner ? 1 : 0));
  const owner = list.find((m) => m.id === row.owner);
  return {
    id: row.id, name: row.name, updated: row.updated, owner: owner ? owner.handle : null,
    members: list.map((m) => ({ ...publicUser(m), owner: m.id === row.owner })), songs: JSON.parse(row.songs),
  };
}

async function collabList(env, me) {
  const rows = await env.DB.prepare(
    "SELECT c.* FROM collabs c WHERE c.owner = ? OR c.id IN (SELECT collab_id FROM collab_members WHERE user_id = ?) ORDER BY c.created")
    .bind(me.id, me.id).all();
  const out = [];
  for (const row of rows.results) out.push(await collabView(env, row));
  return { collabs: out };
}

// No file paths: they would show the folders on someone else's computer. Others find these songs by title and artist.
function collabSong(song, handle) {
  const out = cleanSong(song);
  if (!out) return null;
  out.by = handle;
  return out;
}

async function collabCreate(env, me, body) {
  const name = clean(body.name, 100);
  if (!name) throw new Problem(400, "bad-name");
  const have = await env.DB.prepare(
    "SELECT COUNT(*) AS n FROM collabs c WHERE c.owner = ? OR c.id IN (SELECT collab_id FROM collab_members WHERE user_id = ?)").bind(me.id, me.id).first();
  if (have.n >= MAX_COLLABS) throw new Problem(429, "too-many");
  const songs = [];
  const seen = new Set();
  for (const song of Array.isArray(body.songs) ? body.songs : []) {
    const out = collabSong(song, me.handle);
    if (!out || seen.has(songKey(out))) continue;
    seen.add(songKey(out));
    songs.push(out);
    if (songs.length >= MAX_COLLAB_SONGS) break;
  }
  const id = collabId();
  const now = Date.now();
  await env.DB.prepare("INSERT INTO collabs (id, owner, name, songs, created, updated) VALUES (?, ?, ?, ?, ?, ?)")
    .bind(id, me.id, name, JSON.stringify(songs), now, now).run();
  return await collabView(env, await collabFor(env, me, id));
}

async function collabRename(env, me, row, body) {
  if (row.owner !== me.id) throw new Problem(403, "not-owner");
  const name = clean(body.name, 100);
  if (!name) throw new Problem(400, "bad-name");
  await env.DB.prepare("UPDATE collabs SET name = ?, updated = ? WHERE id = ?").bind(name, Date.now(), row.id).run();
  return await collabView(env, await collabFor(env, me, row.id));
}

// The maker deletes it for everyone; a member just leaves.
async function collabLeave(env, me, row) {
  if (row.owner === me.id) {
    await env.DB.batch([
      env.DB.prepare("DELETE FROM collab_members WHERE collab_id = ?").bind(row.id),
      env.DB.prepare("DELETE FROM collabs WHERE id = ?").bind(row.id),
    ]);
    return { ok: true, deleted: true };
  }
  await env.DB.prepare("DELETE FROM collab_members WHERE collab_id = ? AND user_id = ?").bind(row.id, me.id).run();
  return { ok: true, left: true };
}

async function collabSongs(env, me, row, body) {
  const songs = JSON.parse(row.songs);
  const remove = new Set((Array.isArray(body.remove) ? body.remove : []).map(String));
  let kept = songs.filter((s) => !remove.has(songKey(s)));
  const keys = new Set(kept.map(songKey));
  for (const song of Array.isArray(body.add) ? body.add : []) {
    const out = collabSong(song, me.handle);
    if (!out || keys.has(songKey(out))) continue;
    keys.add(songKey(out));
    kept.push(out);
  }
  kept = kept.slice(0, MAX_COLLAB_SONGS);
  await env.DB.prepare("UPDATE collabs SET songs = ?, updated = ? WHERE id = ?").bind(JSON.stringify(kept), Date.now(), row.id).run();
  return await collabView(env, await collabFor(env, me, row.id));
}

async function collabInvite(env, me, row, body) {
  const other = await userByHandle(env, String(body.handle || ""));
  if (other.id === me.id || other.id === row.owner) throw new Problem(400, "self");
  if (!(await relation(env, me, other)).mutual) throw new Problem(403, "not-mutual");
  const count = await env.DB.prepare("SELECT COUNT(*) AS n FROM collab_members WHERE collab_id = ?").bind(row.id).first();
  if (count.n >= MAX_COLLAB_MEMBERS) throw new Problem(429, "too-many");
  await env.DB.batch([
    env.DB.prepare("INSERT OR IGNORE INTO collab_members (collab_id, user_id, added) VALUES (?, ?, ?)").bind(row.id, other.id, Date.now()),
    env.DB.prepare("UPDATE collabs SET updated = ? WHERE id = ?").bind(Date.now(), row.id),
  ]);
  return await collabView(env, await collabFor(env, me, row.id));
}
