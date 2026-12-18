// Three members against a local `wrangler dev`: create, join, add, sync, control, permissions, end.
const BASE = process.env.JAM_URL || "http://127.0.0.1:8787";
const WS = BASE.replace(/^http/, "ws");
let failures = 0;
const check = (ok, what) => { console.log((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

function member(code, id, name) {
  const ws = new WebSocket(`${WS}/jam/${code}/ws?member=${id}&name=${encodeURIComponent(name)}&platform=test`);
  const m = { ws, state: null, events: [], welcome: null };
  ws.onmessage = (e) => {
    const msg = JSON.parse(e.data);
    if (msg.type === "state") m.state = msg; else if (msg.type === "welcome") m.welcome = msg; else m.events.push(msg);
  };
  m.open = new Promise((r, j) => { ws.onopen = r; ws.onerror = j; });
  m.send = (msg) => ws.send(JSON.stringify(msg));
  m.until = async (test, ms = 3000) => { const end = Date.now() + ms; while (Date.now() < end) { if (m.state && test(m.state)) return true; await sleep(30); } return false; };
  return m;
}

const created = await (await fetch(`${BASE}/jam/new`, { method: "POST", body: JSON.stringify({ member: "host-1", name: "Host" }) })).json();
check(/^[A-Z2-9]{6}$/.test(created.code || ""), "Jam created: " + created.code);
const code = created.code;
const host = member(code, "host-1", "Host");
await host.open;
await host.until((s) => s.members.length === 1);
check(host.welcome && host.welcome.host === true, "creator is the host");
const guest = member(code, "guest-1", "Budi");
const guest2 = member(code, "guest-2", "Sari");
await Promise.all([guest.open, guest2.open]);
check(await host.until((s) => s.members.length === 3), "three members");
await guest.until(() => guest.welcome);
check(guest.welcome && guest.welcome.host === false, "guest is not the host");

guest.send({ type: "add", songs: [{ videoId: "UnHPk4yyPVQ", title: "Kali Kedua", artist: "Raisa", seconds: 258 }, { videoId: "1RrF6Ee_io0", title: "Monokrom", artist: "Tulus", seconds: 215 }] });
check(await host.until((s) => s.queue.length === 2 && s.index === 0 && s.playing), "guest adds songs; the first starts");
check(host.events.some((e) => e.type === "added" && e.name === "Budi"), "others are told who added");
guest2.send({ type: "add", next: true, songs: [{ videoId: "abcdefghijk", title: "Next", artist: "X", seconds: 100 }] });
check(await host.until((s) => s.queue.length === 3 && s.queue[1].title === "Next"), "play next goes after the current song");
guest.send({ type: "add", songs: [{ videoId: "bad id!!", title: "x" }] });
await sleep(300);
check(host.state.queue.length === 3, "bad song ids are refused");

host.send({ type: "seek", pos: 100 });
check(await guest.until((s) => Math.abs(s.pos - 100) < 0.01), "seek reaches everyone");
const s = guest.state;
const now = s.pos + ((s.server || Date.now()) - s.updated) / 1000;
check(now >= 100 && now < 101, "clock: position follows time " + now.toFixed(2));
guest.send({ type: "pause" });
check(await host.until((st) => !st.playing), "guest pauses (guests may control)");

host.send({ type: "settings", guestsControl: false });
check(await guest.until((st) => st.settings.guestsControl === false), "host turns guest control off");
guest.send({ type: "play" });
await sleep(300);
check(host.state.playing === false, "guest can no longer play/pause");
guest2.send({ type: "settings", guestsControl: true });
await sleep(300);
check(host.state.settings.guestsControl === false, "only the host changes settings");
guest.send({ type: "add", songs: [{ videoId: "zzzzzzzzzzz", title: "Still allowed", artist: "Y", seconds: 90 }] });
check(await host.until((st) => st.queue.length === 4), "guests can still add songs");

host.send({ type: "play" });
const key0 = host.state.queue[0].key;
guest.send({ type: "ended", key: key0 });
guest2.send({ type: "ended", key: key0 });
check(await host.until((st) => st.index === 1 && st.playing), "song end moves on once (two reports)");
await sleep(300);
check(host.state.index === 1, "not skipped twice");

guest.ws.close();
check(await host.until((st) => st.members.length === 2), "leaving updates the members");
const back = member(code, "guest-1", "Budi");
await back.open;
check(await back.until((st) => st.queue.length === 4 && st.index === 1), "rejoining gets the whole state");
const info = await (await fetch(`${BASE}/jam/${code}`)).json();
check(info.host === "Host" && info.members === 3 && info.nowPlaying, "info for the join page");
const missing = member("ZZZZZZ", "x", "x");
await missing.open.catch(() => {});
await sleep(400);
check(missing.events.some((e) => e.type === "error" && e.code === "no-jam"), "unknown code is refused");

host.send({ type: "kick", member: "guest-2" });
await sleep(400);
check(guest2.events.some((e) => e.type === "kicked"), "host can remove someone");
host.send({ type: "end" });
await sleep(400);
check(back.events.some((e) => e.type === "jam-ended"), "host ends the Jam for everyone");
const gone = await fetch(`${BASE}/jam/${code}`);
check(gone.status === 404, "an ended Jam is gone");
console.log(failures === 0 ? "ALL OK" : failures + " failures");
process.exit(failures ? 1 : 0);
