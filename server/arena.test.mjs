// node --test server/arena.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { Field, Room, RULES, adopt, raised } from './arena.js';
import worker, { Arena } from './worker.js';
import { openDb, serve } from './local.mjs';

const beats = seconds => Math.round(seconds * RULES.rate);
/** Đặt một con rắn thẳng đuột, đầu ở (x, y), quay về hướng angle. */
function put(field, id, x, y, angle, grown = 0) {
  const s = field.add(id, raised(grown));
  field.spawn(s);
  Object.assign(s, { x, y, angle, want: angle, shield: 0, far: s.length, trail: [] });
  for (let at = 0; at <= s.length; at += 9) s.trail.push({ x: x - Math.cos(angle) * (s.length - at), y: y - Math.sin(angle) * (s.length - at), at });
  s.trail.push({ x, y, at: s.length });
  return s;
}
function run(field, seconds, each) {
  const deaths = [];
  for (let i = 0; i < beats(seconds); i++) { each?.(i); deaths.push(...field.step()); }
  return deaths;
}

test('đâm đầu vào thân con khác thì chết, con kia được điểm', () => {
  const f = new Field(), a = put(f, 1, 0, 0, 0, 1), b = put(f, 2, -300, 250, -Math.PI / 2);
  assert.deepEqual(run(f, 3), [{ id: 2, by: 1 }]);
  assert.ok(a.alive && !b.alive);
  assert.deepEqual([a.score, b.score], [1, 0]);
  assert.ok(Math.abs(b.back - f.time - RULES.wait) < 3);
});

test('đi ngang qua sau đuôi thì không sao', () => {
  const f = new Field();
  put(f, 1, 0, 0, 0); put(f, 2, -420, 250, -Math.PI / 2);
  assert.deepEqual(run(f, 2.5), []);
});

test('hai con đâm đầu vào nhau thì chỉ một con chết, con kia được điểm, con nào cũng có thể thắng', () => {
  const won = new Set();
  for (let i = 1; i <= 40; i++) {
    const f = new Field(steady(i * 7919)), a = put(f, 1, -200, 0, 0), b = put(f, 2, 200, 0, Math.PI), deaths = run(f, 2);
    assert.equal(deaths.length, 1);
    const [{ id, by }] = deaths;
    assert.equal(id + by, 3);
    assert.deepEqual([a.alive, b.alive, a.score, b.score], [by === 1, by === 2, by === 1 ? 1 : 0, by === 2 ? 1 : 0]);
    won.add(by);
  }
  assert.equal(won.size, 2);
});

test('chạm đầu lúc cắt ngang thì con cắt sống, dù bò thường hay lao', () => {
  for (const went of [0, 9, 23]) { // b vừa bò ngang qua trước mặt a
    const f = new Field(steady()), a = { x: went, y: 0, angle: 0, went }, b = { x: 20, y: went, angle: Math.PI / 2, went };
    assert.ok(f.rams(a, b) && !f.rams(b, a));
  }
  for (const boost of [false, true]) for (let far = 150; far < 174; far += 2) for (let i = -6; i <= 6; i++) { // đủ mọi lúc trong một nhịp
    const f = new Field(steady()), a = put(f, 1, -far, 0, 0), b = put(f, 2, i, far, -Math.PI / 2);
    const deaths = [];
    for (let k = 0; k < 40 && !deaths.length; k++) { a.boost = b.boost = boost; deaths.push(...f.step()); }
    assert.equal(deaths.length, 1, `${boost} ${i} ${far}`);
  }
});

test('đang được che chở thì không chết và không hạ được ai', () => {
  const f = new Field(), a = put(f, 1, 0, 0, 0, 1), b = put(f, 2, -300, 100, -Math.PI / 2);
  b.shield = 3; b.born = f.time;
  assert.deepEqual(run(f, 2.5), []);
  b.shield = 0; a.shield = 3; a.born = f.time;
  Object.assign(b, { x: a.x - 200, y: a.y + 60, angle: -Math.PI / 2, want: -Math.PI / 2 });
  assert.deepEqual(run(f, 1), []);
  assert.ok(a.alive && b.alive);
});

test('hết che chở lúc đang nằm chồng lên con khác thì chưa chết ngay', () => {
  const f = new Field(), a = put(f, 1, 0, 0, 0, 1), b = put(f, 2, -200, 0, 0);
  a.x += 0; b.shield = 0.2; b.born = f.time;
  assert.deepEqual(run(f, 1), []);
});

test('cuộn qua thân mình thì không chết', () => {
  const f = new Field(), a = put(f, 1, 0, 0, 0, 1);
  assert.deepEqual(run(f, 12, () => { a.want = a.angle + 1; }), []);
  assert.ok(a.alive);
});

test('chạm mép sân thì trượt theo mép, không chết và không kẹt', () => {
  const f = new Field(), a = put(f, 1, f.radius - 200, 0, 0), from = a.far;
  let out = 0;
  assert.deepEqual(run(f, 20, () => { out = Math.max(out, Math.hypot(a.x, a.y)); }), []);
  assert.ok(out <= f.radius && a.far - from > RULES.speed * 20 * 0.8, `${a.far - from}`);
  assert.ok(a.trail.length < 100);
});

test('mọi con bò nhanh như nhau, con to quẹo rộng hơn', () => {
  const way = grown => {
    const f = new Field(), a = put(f, 1, 0, 0, 0, grown);
    let turn = 0, last = 0;
    run(f, 1, () => { a.want = a.angle + 2; });
    const from = f.time;
    for (last = a.angle; turn < Math.PI;) { a.want = a.angle + 2; f.step(); turn += a.angle - last; last = a.angle; }
    return { far: a.far - a.length, time: f.time, turning: f.time - from };
  };
  const small = way(0), big = way(1);
  assert.ok(Math.abs(small.far / small.time - big.far / big.time) < 2);
  assert.ok(big.turning > small.turning * 2);
});

test('rắn dài mãi không dừng, nhưng tới cỡ 5 thì thôi dày thêm, và sân rộng ra theo', () => {
  const f = new Field(), at = hours => { const s = f.add(1, hours); return [s.size, s.r, s.length]; };
  const all = [0, 100, 300, 1000, 10_000].map(at);
  assert.deepEqual(all.map(a => +a[0].toFixed(2)), [1, 3.77, 6.55, 10.59, 19.46]);
  for (let i = 1; i < all.length; i++) assert.ok(all[i][2] > all[i - 1][2] && all[i][1] >= all[i - 1][1]);
  assert.equal(all[2][1], all[4][1]);
  for (const [size, r, length] of all) assert.ok(r < 6.5 * size && length > 360 * size); // thon và dài hơn ngoài desktop
  for (let i = 1; i <= RULES.most; i++) f.add(i, 1e5);
  run(f, 90);
  assert.ok(f.radius > 5000 && f.radius <= 8000, `${f.radius}`);
});

test('app bản trước không biết dáng mới thì được mời cập nhật', async () => {
  const { join } = room();
  assert.equal((await join(1, { v: 3 })).last('bye').why, 'version');
  assert.deepEqual((await join(1)).last('hi').rules.body, RULES.body);
});

test('lao nhanh được chừng hai giây rồi phải chờ hồi sức', () => {
  const f = new Field(), a = put(f, 1, -1000, 0, 0);
  a.boost = true;
  let dashed = 0;
  run(f, 3, () => { if (a.dashing) dashed++; });
  assert.ok(dashed / RULES.rate > 1.8 && dashed / RULES.rate < 2.3, `${dashed / RULES.rate}`);
  a.boost = false;
  run(f, RULES.rest);
  assert.equal(a.power, 1);
});

const key = n => n.toString(16).padStart(64, '0');
/** Số ngẫu nhiên lần nào chạy cũng như nhau, để hai con không tình cờ được thả đâm vào nhau. */
const steady = (n = 1) => () => (n = n * 16807 % 2147483647) / 2147483647;
/** Một sân có đồng hồ giả. */
function room(random, grown = 0) {
  let now = 1e12;
  const r = new Room(async k => { const n = parseInt(k, 16); return n > 0 && n < 100 ? { id: 'n' + n, name: 'Rắn ' + n, reared: raised(grown) } : null; }, () => now, random);
  const join = async (n, more) => {
    const got = [], c = { got, open: true, all: t => got.filter(m => m.t === t), last: t => got.findLast(m => m.t === t) };
    const line = r.open({ send: d => got.push(typeof d === 'string' ? JSON.parse(d) : { t: 'shot', d }), close: () => { c.open = false; } });
    c.steer = (turn, dash = 0) => line.message(new Uint8Array([turn & 255, turn >> 8, dash, 9]));
    c.raw = d => line.message(d);
    c.drop = () => line.closed();
    if (n !== undefined) await line.message(JSON.stringify({ t: 'hello', v: 4, key: key(n), color: 0x112233, pattern: 2, ...more }));
    return c;
  };
  const pass = (seconds, each) => { for (let i = 0; i < seconds * 20; i++) { now += 50; each?.(i); r.run(); } };
  const wiggle = (...cs) => i => { if (i % 40 === 0) for (const c of cs) if (c.open) c.steer(1000 + i % 4000); };
  return { r, join, pass, wiggle, skip: hours => { now += hours * 3600_000; } };
}

test('vào sân thì được thả ra và nhận ảnh chụp đều đặn', async () => {
  const { r, join, pass, wiggle } = room(), a = await join(1), b = await join(2);
  assert.equal(a.last('hi').id, 1);
  assert.ok(a.last('born'));
  assert.deepEqual([a.last('in').name, a.last('in').color, a.last('in').pattern], ['Rắn 2', 0x112233, 2]);
  assert.equal(b.all('in').length, 2);
  pass(2, wiggle(a, b));
  const shots = a.all('shot');
  assert.ok(Math.abs(shots.length - 2 * RULES.rate / RULES.every) <= 1, `${shots.length}`);
  const d = shots.at(-1).d, v = new DataView(d.buffer);
  assert.equal(d.length, 7 + 24);
  assert.equal(d[16], 9);
  assert.equal(d[6], 2);
  const s = r.field.snakes.get(d[7]);
  assert.ok(Math.abs(v.getInt16(8, true) / 4 - s.x) < 1);
  assert.ok(Math.abs(v.getUint16(17, true) / 65536 * Math.PI * 2 - (s.want + Math.PI * 4) % (Math.PI * 2)) < 0.01);
  assert.equal(r.playing, 2);
});

test('khoá sai, chưa tham gia bảng, bản khác, tin bậy đều bị mời ra', async () => {
  const { r, join } = room();
  assert.equal((await join(100)).last('bye').why, 'join');
  assert.equal((await join(1, { key: 'x' })).last('bye').why, 'broken');
  assert.equal((await join(1, { v: 2 })).last('bye').why, 'version');
  const c = await join(); await c.raw('{'); assert.equal(c.last('bye').why, 'broken');
  const d = await join(); d.steer(1); assert.equal(d.last('bye').why, 'broken');
  const e = await join(1); e.raw(new Uint8Array(3)); assert.equal(e.last('bye').why, 'broken');
  const f = await join(1, { color: -5, pattern: 99 }); assert.ok(f.open);
  assert.deepEqual([f.last('in').color, f.last('in').pattern], [null, 0]);
  assert.equal(r.guests.size, 0);
});

test('gửi dồn dập thì bị ngắt, gửi đúng nhịp thì không', async () => {
  const { join, pass } = room(), a = await join(1), b = await join(2);
  for (let i = 0; i < 60; i++) a.steer(i);
  assert.equal(a.last('bye').why, 'spam');
  pass(30, i => { if (i % 2.5 < 1) b.steer(i); });
  assert.ok(b.open);
});

test('chết thì chờ 30 giây, thoát ra vào lại cũng không nhanh hơn', async () => {
  const { r, join, pass, wiggle } = room(), a = await join(1), b = await join(2), s = r.people.get('n1').snake;
  Object.assign(s, { alive: false, back: r.field.time + RULES.wait, score: 4 });
  pass(10, wiggle(a, b));
  a.drop();
  pass(5, wiggle(b));
  const again = await join(1);
  assert.ok(Math.abs(again.last('wait').for - 15) < 0.5);
  assert.equal(again.last('in').score, 4);
  pass(14, wiggle(again, b)); assert.ok(!s.alive);
  pass(2, wiggle(again, b)); assert.ok(s.alive && again.last('born'));
});

test('mất kết nối thì rắn còn trong sân 5 giây rồi mới biến', async () => {
  const { r, join, pass, wiggle } = room(steady()), a = await join(1), b = await join(2), s = r.people.get('n1').snake;
  a.drop();
  assert.equal(r.playing, 1);
  pass(4, wiggle(b)); assert.ok(s.alive);
  pass(2, wiggle(b)); assert.ok(!s.alive && b.last('away').id === 1);
  pass(RULES.memory + 1, wiggle(b)); assert.equal(r.people.size, 1);
});

test('một khoá vào từ hai máy thì máy sau thay máy trước, vẫn một con rắn', async () => {
  const { r, join } = room(), a = await join(1), b = await join(1);
  assert.equal(a.last('bye').why, 'elsewhere');
  assert.ok(!a.open && b.open);
  assert.equal(r.field.snakes.size, 1);
  assert.equal(r.playing, 1);
  a.drop(); assert.equal(r.playing, 1);
});

test('đầy thì báo đầy, có người ra hẳn thì vào được', async () => {
  const { r, join, pass, wiggle } = room(), all = [];
  for (let i = 1; i <= RULES.most; i++) all.push(await join(i));
  assert.equal((await join(50)).last('bye').why, 'full');
  all[0].drop();
  pass(6, wiggle(...all.slice(1)));
  Object.assign(r.people.get('n1').snake, { back: 0 });
  const c = await join(50);
  assert.ok(c.open);
  assert.equal(r.people.size, RULES.most);
});

test('im lặng hay bỏ đó không chơi thì được mời ra, sân vắng thì đồng hồ dừng', async () => {
  const { r, join, pass } = room(), a = await join(1), b = await join(2), c = await join();
  pass(RULES.silent + 1, i => { if (i % 40 === 0) b.steer(5); });
  assert.equal(a.last('bye').why, 'silent');
  assert.equal(c.last('bye').why, 'silent');
  pass(RULES.idle, i => { if (i % 40 === 0 && b.open) b.steer(5); });
  assert.equal(b.last('bye').why, 'idle');
  pass(RULES.wait + 8);
  assert.equal(r.busy, false);
});

test('nối thật qua WebSocket trên máy, có đếm người chơi', async t => {
  const env = { DB: openDb(':memory:') }, server = await serve(env, 0), port = server.address().port;
  t.after(() => server.close());
  const post = async (path, body) => (await fetch(`http://127.0.0.1:${port}${path}`, { method: 'POST', body: JSON.stringify(body) })).json();
  const { token } = await post('/account/new', { user: 'bay', proof: key(1), save: { hours: 1, meals: 0, bonus: 0, pattern: 'Diamond' } });
  await post('/score', { user: 'bay', token, key: key(7), name: 'Bảy', hours: 10, meals: 0, size: 0.09 });
  const enter = k => new Promise(done => {
    const ws = new WebSocket(`ws://127.0.0.1:${port}/arena`), got = [];
    ws.binaryType = 'arraybuffer';
    ws.onopen = () => ws.send(JSON.stringify({ t: 'hello', v: 4, key: key(k), color: null, pattern: 1 }));
    ws.onmessage = e => { got.push(typeof e.data === 'string' ? JSON.parse(e.data) : e.data); if (got.length === 8) done({ ws, got }); };
    ws.onclose = () => done({ ws, got });
  });
  const { ws, got } = await enter(7);
  assert.equal(got[0].t, 'hi');
  assert.equal(got[1].name, 'Bảy');
  assert.ok(got.some(m => m instanceof ArrayBuffer));
  assert.ok(got[1].size > 1.3 && got[1].size < 1.4, `${got[1].size}`);
  assert.deepEqual(await (await fetch(`http://127.0.0.1:${port}/arena/count`)).json(), { playing: 1 });
  ws.close();
  assert.equal((await enter(8)).got[0].why, 'join');
  assert.equal((await fetch(`http://127.0.0.1:${port}/arena`)).status, 404);
});

test('lao nhanh cỡ nào cũng không xuyên qua thân con bé nhất', () => {
  const was = RULES.dash;
  try {
    for (const dash of [1.9, 3, 5]) for (let i = 0; i < 40; i++) {
      RULES.dash = dash;
      const f = new Field(steady()), a = put(f, 1, 0, 0, 0), b = put(f, 2, 80 + i, 130, Math.PI / 2);
      for (let k = 0; k < 14 && a.alive; k++) { a.boost = true; f.step(); }
      assert.ok(!a.alive && b.alive, `${dash} ${i}`);
    }
  } finally { RULES.dash = was; }
});

// ------------------------------------------------------------------ hạt, lớn lên, gầy đi

const total = f => [...f.food.values()].reduce((n, b) => n + b.worth, 0);

test('chết thì gầy đi và để lại hạt dọc thân, ít hơn số vừa mất', () => {
  const f = new Field(steady()), a = put(f, 1, 0, 0, 0, 0.5), b = put(f, 2, -300, 250, -Math.PI / 2, 0.5), had = f.hours(b), size = b.size;
  for (let i = 0; i < 60 && b.alive; i++) f.step();
  assert.ok(!b.alive && a.alive && b.size < size);
  assert.ok(Math.abs(b.arena + had * RULES.lose) < 1e-9);
  assert.ok(f.food.size >= 8 && f.food.size <= 36);
  assert.ok(total(f) <= had * RULES.lose * RULES.drop + 1e-9);
  for (const x of f.food.values()) assert.ok(b.trail.some(p => Math.hypot(p.x - x.x, p.y - x.y) < b.r * 2 + 12));
  run(f, RULES.rot + 1);
  assert.equal(f.food.size, 0);
});

test('chết bao nhiêu lần cũng không tụt dưới tám phần mười số tự nuôi', () => {
  const f = new Field(steady()), a = put(f, 1, 0, 0, 0, 0.3), own = a.base;
  let last = a.size;
  for (let i = 0; i < 100; i++) { f.fall(a); assert.ok(a.size <= last); last = a.size; }
  assert.ok(Math.abs(f.hours(a) - own * RULES.keep) < 1e-6);
  const young = put(f, 2, 0, 0, 0, 0); f.fall(young);
  assert.equal(young.size, 1);
});

test('ăn hạt thì lớn, càng ăn trong ngày càng ít thấm, hôm sau lại như cũ', async () => {
  const f = new Field(), a = put(f, 1, 0, 0, 0, 0), size = a.size, gains = [];
  for (let i = 0; i < 6; i++) { const was = a.arena; f.feed(a, 5); gains.push(a.arena - was); }
  for (let i = 1; i < 6; i++) assert.ok(gains[i] < gains[i - 1]);
  assert.ok(a.size > size && Math.abs(a.arena - RULES.slow[0] * Math.log(1 + 30 / RULES.slow[0])) < 1e-9);
  const { r, join, pass, wiggle, skip } = room(steady()), one = await join(1, { v: 4 }), s = r.people.get('n1').snake;
  pass(0.1); r.field.feed(s, 8); pass(1, wiggle(one)); assert.equal(s.fed, 8);
  one.drop(); skip(24); r.run(); assert.equal(s.fed, 0);
});

test('miệng quét qua hạt thì ăn được, xa thì không, và mỗi hạt chỉ một con ăn', () => {
  const f = new Field(steady()), a = put(f, 1, 0, 0, 0), b = put(f, 2, 0, 900, 0);
  const bit = (x, y) => { f.food.set(++f.last, { id: f.last, x, y, worth: 0.1, till: 99, of: 9 }); return f.last; };
  const near = bit(100, 0), far = bit(100, 120);
  run(f, 1);
  assert.ok(!f.food.has(near) && f.food.has(far));
  assert.deepEqual(f.eaten, [{ id: 1, food: near }]);
  assert.ok(a.arena > 0 && b.arena === 0);
});

test('hai người rủ nhau chết qua chết lại thì cả hai cộng lại vẫn bé đi', () => {
  const f = new Field(steady()), a = put(f, 1, 0, 0, 0, 0.4), b = put(f, 2, 0, 500, 0, 0.4), had = f.hours(a) + f.hours(b);
  for (let i = 0; i < 6; i++) for (const [x, y] of [[a, b], [b, a]]) { f.food.clear(); x.far = x.length; f.fall(x); f.feed(y, total(f)); }
  assert.ok(f.hours(a) + f.hours(b) < had);
});

test('vào sân thì thấy hạt, nhận cỡ mới của mọi người, và số được ghi lại khi ra', async () => {
  const { r, join, pass, wiggle } = room(steady(), 0.4), saved = [];
  r.save = (who, what) => saved.push([who, what.arena]);
  const a = await join(1, { v: 4 }), old = await join(2), [s, o] = ['n1', 'n2'].map(n => r.people.get(n).snake);
  assert.deepEqual(a.last('food').bits, []);
  assert.equal(a.last('me').arena, 0);
  const lost = r.field.hours(o) * RULES.lose;
  r.field.fall(o); assert.ok(Math.abs(o.arena + lost) < 1e-9 && Math.abs(total(r.field) - lost * RULES.drop) < 1e-9);
  pass(0.1); r.field.feed(s, 3); pass(1, wiggle(a, old));
  assert.ok(a.last('food').bits.length >= 8 * 6);
  assert.ok(a.last('me').arena > 2 && Math.abs(old.all('size').findLast(m => m.id === s.id).size - s.size) < 0.01);
  assert.equal(saved.length, 0);
  a.drop();
  assert.deepEqual(saved, [['n1', s.arena]]);
  const c = await join(3, { v: 4 }); assert.ok(c.last('food').bits.length % 6 === 0 && c.all('food').length === 1);
});

// ------------------------------------------------------------------ số từ bảng chỉnh

/** Trả luật về như cũ sau khi thử. */
const keeping = async act => {
  const was = structuredClone(RULES);
  try { await act(); } finally { Object.assign(RULES, was); }
};

test('mọi số Arena trong Config.cs đều có chỗ ở đây, cùng khoảng kéo', () => keeping(() => {
  const text = readFileSync(new URL('../src/Config.cs', import.meta.url), 'utf8');
  const all = [...text.matchAll(/\[Tune\("[^"]*", "[^"]*", ([\d.]+), ([\d.]+), [\d.]+\)\] public static float (Arena\w+)/g)].filter(m => !m[3].startsWith('ArenaView') && m[3] !== 'ArenaGuess');
  assert.equal(all.length, 16);
  const flat = () => Object.values(RULES).flat();
  for (const [, min, max, name] of all) for (const [push, stop] of [[-1e9, +min], [1e9, +max]]) {
    adopt({ [name]: push === -1e9 ? 1e9 : -1e9 }); // chắc chắn đang ở đầu kia
    const before = flat();
    assert.ok(adopt({ [name]: push }), name);
    const moved = flat().filter((v, i) => v !== before[i]);
    assert.deepEqual(moved, [stop], name);
  }
}));

test('số hỏng hay tên lạ thì bỏ qua', () => keeping(() => {
  const was = JSON.stringify(RULES);
  for (const bad of [null, undefined, 5, 'x', [], {}, { ArenaDash: '3' }, { ArenaDash: NaN }, { ArenaDash: null }, { rate: 1 }, { dash: 5 }]) assert.equal(adopt(bad), false);
  assert.equal(JSON.stringify(RULES), was);
}));

test('đổi luật giữa ván: mọi người biết ngay, rắn và điểm vẫn còn', () => keeping(async () => {
  const { r, join, pass, wiggle } = room(steady(), 0.3), a = await join(1), b = await join(2), s = r.people.get('n1').snake;
  pass(1, wiggle(a, b)); s.score = 3;
  const at = { x: s.x, y: s.y, far: s.far }, count = a.all('hi').length;
  assert.ok(r.retune({ ArenaDash: 3.3, ArenaTurn: 20 }));
  assert.deepEqual([a.last('hi').rules.dash, a.last('hi').rules.turn[0], b.last('hi').rules.dash], [3.3, 20, 3.3]);
  assert.deepEqual({ x: s.x, y: s.y, far: s.far }, at);
  assert.ok(a.all('in').some(m => m.id === s.id && m.score === 3 && m.alive && m.trail.length >= 4));
  assert.equal(r.retune({ ArenaDash: 3.3 }), false);
  r.retune({ ArenaRot: 77 }); // máy người chơi không cần biết số này
  assert.equal(a.all('hi').length, count + 1);
  pass(1, wiggle(a, b)); assert.ok(a.open && b.open);
}));

test('sân trên mạng tự đọc số tác giả gửi, nhớ cho lần sau, và không đọc được thì vẫn chạy', t => keeping(async () => {
  const kept = new Map(), jobs = [], ctx = { storage: { get: async k => kept.get(k), put: async (k, v) => kept.set(k, v) }, waitUntil: p => jobs.push(p), blockConcurrencyWhile: f => jobs.push(f()) };
  let asked = 0, commit = 'a'.repeat(40), answer = async () => new Response(JSON.stringify({ version: '1.25.0', numbers: { ArenaDash: 2.9, LickEvery: 5 } }));
  t.mock.method(globalThis, 'fetch', async url => {
    if (String(url).startsWith('https://github.com/')) return new Response(`003d${'f'.repeat(40)} refs/heads/config-khac\n003d${commit} refs/heads/config\n003d${'e'.repeat(40)} refs/heads/main\n`);
    asked++;
    assert.match(String(url), new RegExp(`^https://raw\\.githubusercontent\\.com/.*/${commit}/config\\.json$`));
    return answer();
  });
  const one = new Arena(ctx, {}); await Promise.all(jobs);
  await one.pull(); await one.pull();
  assert.deepEqual([asked, RULES.dash, kept.get('numbers').ArenaDash], [1, 2.9, 2.9]);
  RULES.dash = 1; jobs.length = 0; new Arena(ctx, {}); await Promise.all(jobs);
  assert.equal(RULES.dash, 2.9);
  t.mock.method(console, 'error', () => {});
  for (answer of [async () => new Response('', { status: 404 }), async () => new Response('hỏng'), async () => { throw new Error('mạng'); }, async () => new Response('null')]) { one.pulled = 0; commit = 'b'.repeat(40); await one.pull(); }
  assert.equal(RULES.dash, 2.9);
  // Bảng chỉnh gọi thì đọc ngay, và nói lại sân đang dùng số nào.
  answer = async () => new Response(JSON.stringify({ numbers: { ArenaDash: 3.2, ArenaTurnGrow: 9 } }));
  const call = async () => (await (await worker.fetch(new Request('https://x/arena/pull', { method: 'POST' }), { ARENA: { idFromName: () => 0, get: () => ({ fetch: url => one.fetch(new Request(url)) }) } })).json()).numbers;
  one.pulled = 0; const now = await call();
  assert.deepEqual([now.ArenaDash, now.ArenaTurnGrow, now.ArenaTurn, Object.keys(now).length], [3.2, 9, RULES.turn[0], 16]);
  asked = 0; commit = 'c'.repeat(40); await call(); assert.equal(asked, 0); // gọi dồn thì không hỏi lại
  one.pulled = 0; commit = 'b'.repeat(40); await call(); assert.equal(asked, 0); // commit cũ thì khỏi đọc
  assert.equal((await worker.fetch(new Request('https://x/arena/pull'), {})).status, 404);
}));

test('máy người chơi nói hình của họ trễ bao nhiêu; bản cũ không nói thì lấy số thường gặp, nói quá thì không tin hết', () => keeping(async () => {
  const { r, join } = room(steady()), a = await join(1), s = r.people.get('n1').snake;
  assert.equal(s.late, 0.15);
  for (const [sent, dash, late] of [[1, true, 0.15], [0, false, 0.15], [20 << 1 | 1, true, 0.1], [20 << 1, false, 0.1], [127 << 1, false, 0.25]]) {
    a.steer(0, sent);
    assert.deepEqual([s.boost, s.late], [dash, late]);
  }
}));

test('con lao vọt ra trước mõm con khác, chỗ con kia chưa kịp thấy, thì con lao chịu; ngang tốc độ hay đã thấy rồi thì con đâm chịu', () => {
  for (const [late, boost, dead] of [[0, true, 1], [0.15, true, 2], [0.15, false, 1]]) { // con 2 cắt ngang ngay trước mõm con 1
    const f = new Field(steady()), a = put(f, 1, 0, 0, 0), b = put(f, 2, 15, boost ? -120 : -60, Math.PI / 2);
    const hold = () => Object.assign(a, { x: -RULES.speed / RULES.rate, y: 0, angle: 0, want: 0 }); // mỗi nhịp lại bò tới đúng (0, 0)
    a.late = b.late = late; b.boost = boost;
    assert.deepEqual(run(f, 0.6, () => { if (a.alive && b.alive) hold(); }).map(d => d.id), [dead], `trễ ${late}, lao ${boost}`);
  }
});

test('đã chạm nhau thì luôn có một con chết, không con nào bò xuyên qua con nào', () => {
  const random = steady(77), f = new Field(random), plain = new Field(), bare = (a, b) => { const { late } = a; a.late = 0; const hit = plain.touches(a, b); a.late = late; return hit; };
  for (let i = 1; i <= 8; i++) { f.spawn(f.add(i, 20 + i * 25)); }
  let met = 0;
  for (let k = 0; k < 4000; k++) {
    f.radius = Math.min(f.radius, 600);
    for (const s of f.snakes.values()) {
      if (!s.alive) { f.spawn(s); s.shield = 0.2; }
      s.late = 0.16;
      const foe = [...f.snakes.values()].filter(o => o !== s && o.alive).sort((p, q) => Math.hypot(p.x - s.x, p.y - s.y) - Math.hypot(q.x - s.x, q.y - s.y))[0];
      if (foe && k % 3 === 0) s.want = Math.atan2(foe.y - s.y, foe.x - s.x) + (random() - 0.5);
      s.boost = (k + s.id * 13) % 50 < 25;
    }
    met += f.step().length;
    const live = [...f.snakes.values()].filter(s => s.alive && s.shield <= 0);
    for (const a of live) for (const b of live) if (a !== b && bare(a, b)) assert.fail(`nhịp ${k}: ${a.id} chạm ${b.id} mà cả hai còn sống`);
  }
  assert.ok(met > 100);
});
