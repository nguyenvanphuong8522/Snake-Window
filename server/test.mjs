// node --test server/test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import worker, { findPlayer, keepArena } from './worker.js';
import { readFileSync } from 'node:fs';
import { DatabaseSync } from 'node:sqlite';
import { openDb } from './local.mjs';

const key = n => n.toString(16).padStart(64, '0');
function world() {
  const env = { DB: openDb(':memory:') };
  const send = async (path, body, raw) => {
    const r = await worker.fetch(new Request('http://x' + path, body || raw ? { method: 'POST', body: raw ?? JSON.stringify(body) } : {}), env);
    return { status: r.status, ...(await r.json()) };
  };
  // Mỗi khoá có tài khoản riêng, lập ở lần gửi đầu.
  const tokens = new Map(), token = k => tokens.get(k) ?? tokens.set(k, send('/account/new', { user: 'nguoi_' + k, proof: key(5000 + k), save: snake() }).then(r => r.token)).get(k);
  const score = async (k, more) => send('/score', { user: 'nguoi_' + k, token: await token(k), key: key(k), name: 'Rắn ' + k, hours: 1, meals: 0, size: 0.01, ...more });
  return { env, send, score, token };
}
const snake = more => ({ hours: 30, meals: 25, bonus: 1.5, color: null, pattern: 'Diamond', rankKey: null, rankName: null, ...more });
/** Tua đồng hồ của máy chủ. */
function clock(t) {
  let now = 1_800_000_000_000;
  t.mock.method(Date, 'now', () => now);
  return hours => { now += hours * 3600_000; };
}

test('điểm thật đi qua nguyên vẹn', async t => {
  const pass = clock(t), { score } = world();
  assert.equal((await score(1, { hours: 5.5, meals: 12, size: 0.06 })).me.hours, 5.5);
  pass(10);
  const { me } = await score(1, { hours: 15.4, meals: 30, size: 0.16 });
  const { size, grown, ...rest } = me;
  assert.deepEqual(rest, { name: 'Rắn 1', hours: 15.4, meals: 30, arena: 0 });
  assert.ok(Math.abs(size - 0.16) < 1e-9 && Math.abs(grown + 100 * Math.log(0.84)) < 1e-9);
});

test('phần đấu trường cho hay lấy: giữ riêng, cộng vào cỡ trên bảng, rời bảng cũng không xoá được phần đã mất', async t => {
  clock(t);
  const { env, send, score } = world(), H = size => -100 * Math.log(1 - size), near = (a, b) => assert.ok(Math.abs(a - b) < 1e-6, `${a} ${b}`);
  await score(1, { hours: 20, size: 0.18 });
  const { id } = await findPlayer(env.DB, key(1));
  await keepArena(env.DB, id, { arena: -3, fed: 2, day: 7 });
  const { reared, ...found } = await findPlayer(env.DB, key(1));
  assert.deepEqual(found, { id, name: 'Rắn 1', arena: -3, fed: 2, day: 7 });
  near(reared, H(0.18));
  const { me, top } = await score(1, { hours: 20, size: 0.18, view: true, arena: 50 }); // có dòng rồi thì không nghe máy người chơi nữa
  assert.equal(me.arena, -3);
  near(H(me.size), H(0.18) - 3);
  near(top[0].size, me.size);
  assert.equal(top[0].arena, -3);
  await send('/leave', { key: key(1) });
  await keepArena(env.DB, id, { arena: 9, fed: 0, day: 0 });
  assert.equal(await findPlayer(env.DB, key(1)), null);
  assert.equal((await score(1, { arena: -3 })).me.arena, -3);
  assert.equal((await score(2, { arena: 1e6 })).me.arena, 30);
  assert.equal((await score(3, { arena: 'x' })).me.arena, 0);
});

test('khai khống giờ chỉ được tính theo thời gian thật', async t => {
  const pass = clock(t), { score } = world();
  assert.equal((await score(1, { hours: 1e6, meals: 1e9, size: 1 })).me.hours, 24);
  pass(10);
  const { me } = await score(1, { hours: 1e6, meals: 1e9, size: 1 });
  assert.equal(me.hours, 34);
  assert.equal(me.meals, 34 * 150);
  assert.ok(me.size < 1);
});

test('rắn nuôi lâu trước khi tham gia thì được cộng dần cho đủ', async t => {
  const pass = clock(t), { score } = world();
  assert.equal((await score(1, { hours: 50 })).me.hours, 24);
  pass(72);
  assert.equal((await score(1, { hours: 70 })).me.hours, 70);
});

test('nuôi rất lâu thì vẫn phân được hạng, app cũ và app mới xếp chung một bảng', async t => {
  const pass = clock(t), { score, send } = world();
  for (const k of [1, 2, 3]) await score(k, { hours: 1 });
  pass(5000);
  await score(1, { hours: 4000, reared: 4000 }); await score(2, { hours: 4500, reared: 4500 }); await score(3, { hours: 300, size: 1 - Math.exp(-3) });
  const { top } = await send('/top');
  assert.deepEqual(top.map(p => [p.rank, p.name, Math.round(p.grown)]), [[1, 'Rắn 2', 4500], [2, 'Rắn 1', 4000], [3, 'Rắn 3', 300]]);
  assert.equal((await score(1, { hours: 4000, reared: 1e9, name: 'Khai khống' })).me.grown, 4000);
  for (const reared of [-1, 'x', []]) assert.equal((await score(2, { reared })).status, 400);
});

test('thêm cột cho bảng đang có: không ai bị ngắn đi, thứ hạng giữ nguyên', () => {
  const db = new DatabaseSync(':memory:'), old = readFileSync(new URL('schema.sql', import.meta.url), 'utf8')
    .replace(/^  reared .*\n/m, '').replace(/^CREATE INDEX IF NOT EXISTS players_by_hours.*\n/m, '');
  db.exec(old);
  const rows = [['a', 3, 10, 0.05, 0], ['b', 200, 50, 0.85, -4], ['c', 900, 0, 0.99988, 12], ['d', 0, 0, 0, 0]];
  for (const [id, hours, meals, size, arena] of rows) db.prepare("INSERT INTO players (id, name, hours, meals, size, joined, seen, arena, owner) VALUES (?, ?, ?, ?, ?, 0, 0, ?, 'x')").run(id, id, hours, meals, size, arena);
  db.exec(readFileSync(new URL('them-cot-1.29.sql', import.meta.url), 'utf8'));
  const now = db.prepare('SELECT id, size, reared FROM players').all();
  for (const p of now) assert.ok(Math.abs(1 - Math.exp(-p.reared / 100) - p.size) < 1e-4, JSON.stringify(p));
  assert.equal(db.prepare('SELECT group_concat(id, \'\') AS ids FROM (SELECT id FROM players ORDER BY max(0, reared + arena) DESC)').get().ids, 'cbad');
  assert.match(db.prepare('EXPLAIN QUERY PLAN SELECT id FROM players ORDER BY max(0, reared + arena) DESC LIMIT 50').get().detail, /players_by_hours/);
});

test('rời bảng rồi vào lại không được lợi gì', async t => {
  const pass = clock(t), { score, send } = world();
  await score(1, { hours: 999 }); pass(100); await score(1, { hours: 999 });
  await send('/leave', { key: key(1) });
  assert.equal((await send('/top')).top.length, 0);
  assert.equal((await score(1, { hours: 999 })).me.hours, 24);
});

test('gửi dồn dập thì chỉ ghi một lần mỗi phút, đổi tên thì ghi ngay', async t => {
  const pass = clock(t), { score } = world();
  await score(1, { hours: 1 });
  assert.equal((await score(1, { hours: 2 })).me.hours, 1);
  assert.equal((await score(1, { hours: 2, name: 'Tên mới' })).me.name, 'Tên mới');
  pass(1 / 30);
  assert.equal((await score(1, { hours: 3, name: 'Tên mới' })).me.hours, 3);
});

test('thứ hạng, đồng hạng, và người ngoài 50 hạng đầu', async t => {
  clock(t); const { score } = world();
  for (let i = 1; i <= 60; i++) await score(i, { hours: 20, size: 0.18 - i * 0.001 });
  await score(61, { hours: 20, size: 0.179 });
  const last = await score(60, { view: true, hours: 20, size: 0.12 });
  assert.equal(last.me.rank, 61); assert.equal(last.top.length, 50); assert.ok(!last.top.some(p => p.me));
  assert.deepEqual(last.top.slice(0, 3).map(p => p.rank), [1, 1, 3]);
  const second = await score(2, { view: true });
  assert.equal(second.top.find(p => p.me).name, 'Rắn 2'); assert.equal(second.me.rank, 3);
});

test('xếp theo chiều dài, tính cả đấu trường, chứ không theo giờ nuôi', async t => {
  clock(t); const { env, score, send } = world();
  await score(1, { hours: 20, size: 0.10 }); await score(2, { hours: 15, size: 0.12 }); await score(3, { hours: 6, size: 0.05 });
  const names = async () => (await send('/top')).top.map(p => p.name).join();
  assert.equal(await names(), 'Rắn 2,Rắn 1,Rắn 3');
  await keepArena(env.DB, (await findPlayer(env.DB, key(3))).id, { arena: 20, fed: 0, day: 0 });
  await keepArena(env.DB, (await findPlayer(env.DB, key(2))).id, { arena: -5, fed: 0, day: 0 });
  assert.equal(await names(), 'Rắn 3,Rắn 1,Rắn 2');
  for (const [k, rank] of [[3, 1], [1, 2], [2, 3]]) { const { me, top } = await score(k, { view: true }); assert.equal(me.rank, rank); assert.equal(top.find(p => p.me).rank, rank); }
  const sizes = (await send('/top')).top.map(p => p.size); assert.deepEqual(sizes, [...sizes].sort((a, b) => b - a));
});

test('phải đăng nhập mới lên bảng và vào đấu trường được', async t => {
  clock(t); const { env, score, send, token } = world(), mine = await token(1);
  for (const [more, error] of [[{ user: undefined }, 'account'], [{ token: undefined }, 'account'], [{ token: 'x' }, 'account'], [{ user: 5 }, 'account'], [{ token: key(9) }, 'signed_out'], [{ user: 'nguoi_2' }, 'signed_out']]) {
    const r = await score(1, more); assert.deepEqual([r.status, r.error], [401, error], JSON.stringify(more));
  }
  assert.equal((await send('/top')).top.length, 0);
  assert.equal(await findPlayer(env.DB, key(1)), null);
  assert.equal((await score(1)).status, 200);
  assert.equal((await findPlayer(env.DB, key(1))).name, 'Rắn 1');
  await send('/account/logout', { user: 'nguoi_1', token: mine });
  assert.equal((await score(1)).error, 'signed_out');
  assert.ok(!JSON.stringify(await env.DB.prepare('SELECT * FROM players').first()).includes('nguoi_1'));
});

test('mỗi tài khoản chỉ một con trên bảng', async t => {
  clock(t); const { score, send } = world();
  await score(1); await score(2); await score(1, { key: key(77), name: 'Con mới' });
  assert.deepEqual((await send('/top')).top.map(p => p.name).sort(), ['Con mới', 'Rắn 2']);
});

test('dòng từ hồi chưa bắt đăng nhập: còn hiện một tuần, không vào được sân, đăng nhập thì nhận lại đủ', async t => {
  const pass = clock(t), { env, score, send } = world();
  await score(1, { hours: 20, size: 0.1 }); await score(2);
  await env.DB.prepare('UPDATE players SET owner = NULL, arena = 4 WHERE name = ?').bind('Rắn 1').run();
  assert.equal((await send('/top')).top[0].name, 'Rắn 1');
  assert.equal(await findPlayer(env.DB, key(1)), null);
  assert.equal((await score(2, { view: true })).me.rank, 2);
  pass(8 * 24);
  assert.deepEqual((await send('/top')).top.map(p => p.name), ['Rắn 2']);
  assert.equal((await score(2, { view: true })).me.rank, 1);
  const back = await score(1, { hours: 20, size: 0.1, view: true });
  assert.deepEqual([back.me.arena, back.me.rank, back.me.hours], [4, 1, 20]);
  assert.ok(await findPlayer(env.DB, key(1)));
});

test('không lộ khoá hay id ra ngoài', async t => {
  clock(t); const { env, score, send } = world();
  await score(1);
  assert.deepEqual(Object.keys((await send('/top')).top[0]).sort(), ['arena', 'grown', 'hours', 'meals', 'name', 'rank', 'size']);
  const row = await env.DB.prepare('SELECT * FROM players').first();
  assert.notEqual(row.id, key(1));
});

test('biệt danh', async t => {
  clock(t); const { score } = world();
  for (const name of ['Bé Na', 'Rắn_lục-9', 'Nguyễn Phượng', 'ab', '蛇蛇']) assert.equal((await score(1, { name })).status, 200, name);
  assert.equal((await score(1, { name: '  Bé   Na ' })).me.name, 'Bé Na');
  for (const name of ['a', '', '   ', '--', 'x'.repeat(17), '<b>x</b>', 'a.com', 'a\nb', "'; DROP", 'a' + '\u0337'.repeat(9), '\u202Eabc', 5, null, 'x'.repeat(5000)])
    assert.equal((await score(1, { name })).status, 400, String(name).slice(0, 20));
});

test('dữ liệu hỏng bị từ chối mà máy chủ không lỗi', async t => {
  clock(t); const { score, send } = world();
  for (const bad of [{ hours: -1 }, { hours: 'x' }, { hours: null }, { meals: -5 }, { size: [] }, { key: 'abc' }, { key: 7 }]) assert.equal((await score(1, bad)).status, 400, JSON.stringify(bad));
  for (const raw of ['', 'x', '[]', 'null', '{"key":1e999}', '{'.repeat(900), 'y'.repeat(9999)]) assert.equal((await send('/score', null, raw || ' ')).status, 400, raw.slice(0, 10));
  assert.equal((await send('/khac')).status, 404);
  assert.equal((await send('/top')).top.length, 0);
});

test('gọi quá nhiều thì bị chặn', async t => {
  clock(t); const { env, send } = world();
  let left = 2; env.LIMIT = { limit: async () => ({ success: left-- > 0 }) };
  assert.deepEqual([(await send('/top')).status, (await send('/top')).status, (await send('/top')).status], [200, 200, 429]);
});

// ------------------------------------------------------------------ tài khoản

const pass1 = key(101), pass2 = key(102);

test('đổi máy: đăng nhập ở máy mới là có lại đúng con rắn, máy cũ không ghi đè được nữa', async t => {
  const pass = clock(t), { send } = world();
  const old = await send('/account/new', { user: 'na_01', proof: pass1, save: snake() });
  pass(5);
  const last = snake({ hours: 34.9, meals: 40, color: 255, pattern: 'Bands', rankKey: key(7), rankName: 'Bé Na' });
  assert.deepEqual((await send('/account/save', { user: 'na_01', token: old.token, save: last })).save, last);
  assert.deepEqual((await send('/account/login', { user: 'na_01', proof: pass1, look: true })).save, last);
  assert.equal((await send('/account/save', { user: 'na_01', token: old.token, save: last })).status, 200); // chỉ xem thì máy cũ vẫn còn
  const now = await send('/account/login', { user: 'na_01', proof: pass1 });
  assert.deepEqual(now.save, last);
  assert.equal((await send('/account/save', { user: 'na_01', token: old.token, save: snake({ hours: 35 }) })).error, 'signed_out');
  assert.equal((await send('/account/save', { user: 'na_01', token: now.token, save: last })).status, 200);
});

test('rắn trong tài khoản lớn không nhanh hơn thời gian thật và không nhỏ lại', async t => {
  const pass = clock(t), { send } = world();
  const { token } = await send('/account/new', { user: 'na_01', proof: pass1, save: snake() });
  const save = more => send('/account/save', { user: 'na_01', token, save: snake(more) });
  pass(2);
  assert.ok((await save({ hours: 9999, meals: 1e9 })).save.hours <= 32.11);
  for (let i = 0; i < 20; i++) await save({ hours: 9999, meals: 1e9 });
  const top = (await save({ hours: 9999, meals: 1e9 })).save;
  assert.ok(top.hours <= 32.11 && top.meals <= 25 + 2.1 * 150);
  const low = (await save({ hours: 1, meals: 0, bonus: 0, color: 7 })).save;
  assert.deepEqual([low.hours, low.meals, low.color], [top.hours, top.meals, 7]);
});

test('giữ con trên máy này thì nó thay con trong tài khoản, dù nhỏ hơn', async t => {
  const pass = clock(t), { send } = world();
  await send('/account/new', { user: 'na_01', proof: pass1, save: snake() });
  const { token, save } = await send('/account/login', { user: 'na_01', proof: pass1, save: snake({ hours: 2, meals: 3 }) });
  assert.equal(save.hours, 2);
  pass(1);
  assert.equal((await send('/account/save', { user: 'na_01', token, save: snake({ hours: 3, meals: 3 }) })).save.hours, 3);
});

test('sai mật khẩu, trùng tên, và khoá sau nhiều lần gõ sai', async t => {
  const pass = clock(t), { send } = world(), login = (proof, user = 'na_01') => send('/account/login', { user, proof });
  await send('/account/new', { user: 'na_01', proof: pass1, save: snake() });
  assert.equal((await send('/account/new', { user: 'na_01', proof: pass2, save: snake() })).error, 'taken');
  assert.equal((await login(pass1, 'khong_co')).error, 'login');
  const wrong = await Promise.all(Array.from({ length: 30 }, () => login(pass2)));
  assert.equal(wrong.filter(r => r.error === 'login').length, 10);
  assert.equal((await login(pass1)).error, 'locked');
  pass(0.2);
  assert.equal((await login(pass1)).status, 200);
  for (let i = 0; i < 9; i++) await login(pass2);
  assert.equal((await login(pass1)).status, 200); // đúng thì đếm lại từ đầu
  for (let i = 0; i < 9; i++) assert.equal((await login(pass2)).error, 'login');
});

test('đổi mật khẩu và đăng xuất', async t => {
  clock(t); const { send } = world(), login = proof => send('/account/login', { user: 'na_01', proof });
  const { token } = await send('/account/new', { user: 'na_01', proof: pass1, save: snake() });
  assert.equal((await send('/account/password', { user: 'na_01', token: key(9), proof: pass2 })).error, 'signed_out');
  assert.equal((await send('/account/password', { user: 'na_01', token, proof: pass2 })).status, 200);
  assert.equal((await login(pass1)).error, 'login');
  const again = await login(pass2);
  await send('/account/logout', { user: 'na_01', token: again.token });
  assert.equal((await send('/account/save', { user: 'na_01', token: again.token, save: snake() })).error, 'signed_out');
});

test('máy chủ không giữ mật khẩu hay thẻ đăng nhập ở dạng dùng được', async t => {
  clock(t); const { env, send } = world();
  const { token } = await send('/account/new', { user: 'na_01', proof: pass1, save: snake() });
  const row = JSON.stringify(await env.DB.prepare('SELECT * FROM accounts').first());
  assert.ok(!row.includes(pass1) && !row.includes(token));
});

test('dữ liệu tài khoản hỏng bị từ chối', async t => {
  clock(t); const { env, send } = world();
  for (const user of ['ab', 'A_b1', 'có dấu', 'x'.repeat(21), '', null, 5]) assert.equal((await send('/account/new', { user, proof: pass1, save: snake() })).status, 400, String(user));
  for (const bad of [{ hours: -1 }, { hours: 'x' }, { hours: 1e9 }, { meals: 1.5 }, { bonus: null }, { color: -1 }, { color: 1.5 }, { pattern: '<b>' }, { pattern: null }, { rankKey: 'x' }, { rankName: '<b>' }])
    assert.equal((await send('/account/new', { user: 'na_01', proof: pass1, save: snake(bad) })).status, 400, JSON.stringify(bad));
  assert.equal((await send('/account/new', { user: 'na_01', proof: 'x', save: snake() })).status, 400);
  assert.equal((await send('/account/new', { user: 'na_01', proof: pass1 })).status, 400);
  for (const path of ['toString', 'constructor', '', 'x']) assert.equal((await send('/account/' + path, { user: 'na_01' })).status, 404, path);
  assert.equal(await env.DB.prepare('SELECT * FROM accounts').first(), null);
  await send('/account/new', { user: 'na_01', proof: pass1, save: snake() });
  for (const token of [null, 'x', key(1)]) assert.ok((await send('/account/save', { user: 'na_01', token, save: snake() })).status >= 400);
});

// ------------------------------------------------------------------ tài khoản bằng email

const na = 'na.01@example.com';
function post(t) {
  const w = world(), pass = clock(t), box = [];
  w.env.MAIL = async mail => { box.push(mail); return true; };
  const code = () => box.at(-1).subject.slice(0, 6), wrong = () => String((Number(code()) + 1) % 1e6).padStart(6, '0');
  const ask = (user, what = 'new') => w.send('/account/code', { user, what });
  const make = more => w.send('/account/new', { user: na, proof: pass1, save: snake(), code: code(), ...more });
  const join = async () => { await ask(na); return (await make()).token; };
  return { ...w, pass, box, code, wrong, ask, make, join, login: proof => w.send('/account/login', { user: na, proof }) };
}

test('đăng ký bằng email phải có mã đúng', async t => {
  const { send, box, code, wrong, ask, make, login, env } = post(t);
  assert.equal((await send('/account/new', { user: na, proof: pass1, save: snake() })).error, 'code');
  assert.equal((await send('/account/new', { user: na, proof: pass1, save: snake(), code: '123456' })).error, 'code_old');
  assert.equal((await ask(na)).status, 200);
  assert.deepEqual(box[0].to, [na]);
  assert.equal((await make({ code: wrong() })).error, 'code');
  assert.equal((await make({ user: 'khac@example.com' })).error, 'code_old'); // mã của người khác
  assert.equal(await env.DB.prepare('SELECT * FROM accounts').first(), null);
  assert.ok((await make()).token);
  assert.equal((await make()).error, 'code_old'); // mã chỉ dùng một lần
  assert.equal((await login(pass1)).save.hours, 30);
  assert.equal((await ask(na)).error, 'taken');
});

test('quên mật khẩu: lấy lại được bằng mã, máy đang đăng nhập bị đẩy ra', async t => {
  const { send, pass, code, ask, join, login } = post(t), token = await join();
  assert.equal((await ask('la@example.com', 'reset')).error, 'no_account');
  pass(0.1); assert.equal((await ask(na, 'reset')).status, 200);
  assert.equal((await send('/account/reset', { user: na, code: code(), proof: pass2 })).status, 200);
  assert.equal((await send('/account/save', { user: na, token, save: snake() })).error, 'signed_out');
  assert.equal((await login(pass1)).error, 'login');
  assert.equal((await login(pass2)).save.hours, 30);
  assert.equal((await send('/account/reset', { user: na, code: code(), proof: pass1 })).error, 'code_old');
});

test('mã sai nhiều lần, hết hạn, dùng nhầm việc', async t => {
  const { send, pass, code, wrong, ask, join } = post(t), reset = c => send('/account/reset', { user: na, code: c, proof: pass2 });
  await ask(na); assert.equal((await reset(code())).error, 'code_old'); // mã đăng ký không đặt lại được mật khẩu
  pass(0.1); await join(); pass(0.1); await ask(na, 'reset');
  const all = await Promise.all(Array.from({ length: 20 }, () => reset(wrong())));
  assert.equal(all.filter(r => r.error === 'code').length, 5);
  assert.equal((await reset(code())).error, 'code_old');
  pass(0.1); await ask(na, 'reset'); pass(0.26);
  assert.equal((await reset(code())).error, 'code_old');
  for (const c of [null, 5, '', '12345', 'abcdef']) assert.equal((await reset(c)).error, 'code');
});

test('tài khoản bản 1.17.0 vẫn chạy, và chuyển sang email được', async t => {
  const { send, ask, make } = post(t), old = (await send('/account/new', { user: 'na_01', proof: pass1, save: snake() })).token;
  assert.equal((await send('/account/save', { user: 'na_01', token: old, save: snake() })).status, 200);
  assert.equal((await ask('na_01', 'reset')).status, 400);
  await ask(na); assert.ok((await make({ from: { user: 'na_01', token: key(9) } })).token); // thẻ sai thì không xoá được của ai
  assert.equal((await send('/account/login', { user: 'na_01', proof: pass1, look: true })).status, 200);
  await ask('b@example.com'); assert.ok((await make({ user: 'b@example.com', from: { user: 'na_01', token: old } })).token);
  assert.equal((await send('/account/login', { user: 'na_01', proof: pass1 })).error, 'login');
});

test('không dội thư được', async t => {
  const { env, pass, box, ask } = post(t);
  await ask(na); assert.equal((await ask(na)).error, 'mail_soon');
  for (let i = 0; i < 20; i++) { pass(0.1); await ask(na); }
  assert.equal(box.length, 5);
  pass(24); assert.equal((await ask(na)).status, 200);
  // Một địa chỉ mạng gửi tới nhiều người.
  const from = (email, net) => worker.fetch(new Request('http://x/account/code', { method: 'POST', headers: { 'cf-connecting-ip': net }, body: JSON.stringify({ user: email, what: 'new' }) }), env);
  box.length = 0; for (let i = 0; i < 20; i++) await from(`x${i}@example.com`, '1.2.3.4');
  assert.equal(box.length, 10);
  assert.equal((await from('y@example.com', '1.2.3.5')).status, 200);
  assert.ok(!JSON.stringify(await env.DB.prepare('SELECT * FROM mails').all()).includes('1.2.3.4'));
});

test('cả máy chủ gửi không quá hạn mức một ngày', async t => {
  const { box, ask } = post(t);
  let last; for (let i = 0; i < 100; i++) last = await ask(`n${i}@example.com`);
  assert.equal(box.length, 95); assert.equal(last.error, 'mail_full');
});

test('email hỏng và dịch vụ thư hỏng', async t => {
  const { env, pass, box, ask } = post(t);
  for (const email of ['', 'x', 'a@b', 'A@c.com', 'a b@c.com', 'a@c.com,b@c.com', 'a@c.com\nBcc: x@y.com', '<a@c.com>', 'a@-c.com', 'a@c..com', null, 5, ['a@c.com'], 'x'.repeat(99) + '@c.com']) assert.equal((await ask(email)).status, 400, String(email));
  assert.equal((await ask(na, 'khac')).status, 400);
  assert.equal(box.length, 0);
  env.MAIL = async () => false; assert.equal((await ask(na)).error, 'mail_failed');
  delete env.MAIL; pass(0.1); assert.equal((await ask(na)).error, 'mail_off');
});

test('gửi qua Resend đúng cách, và không giữ mã ở dạng đọc được', async t => {
  const { env, ask } = post(t), seen = [];
  delete env.MAIL; Object.assign(env, { RESEND_KEY: 'khoa-gia', MAIL_FROM: 'Nuôi rắn <ma@example.com>' });
  t.mock.method(globalThis, 'fetch', async (url, init) => (seen.push([url, init]), new Response('{"id":"1"}')));
  assert.equal((await ask(na)).status, 200);
  const [url, init] = seen[0], mail = JSON.parse(init.body), code = mail.subject.slice(0, 6);
  assert.equal(url, 'https://api.resend.com/emails'); assert.equal(init.headers.authorization, 'Bearer khoa-gia'); assert.ok(init.headers['user-agent']);
  assert.deepEqual([mail.from, mail.to], ['Nuôi rắn <ma@example.com>', [na]]);
  assert.ok(/^\d{6}$/.test(code) && mail.text.includes(code) && mail.html.includes(code));
  assert.notEqual((await env.DB.prepare('SELECT * FROM codes').first()).code, code);
});

test('trang quyền riêng tư chỉ có khi đã đặt nơi liên hệ', async () => {
  const ask = env => worker.fetch(new Request('http://localhost/quyen-rieng-tu'), env);
  assert.equal((await ask({})).status, 404);
  const page = await ask({ CONTACT: 'a"b@example.com' });
  assert.match(page.headers.get('content-type'), /text\/html/);
  assert.ok((await page.text()).includes('mailto:a&quot;b@example.com'));
});

test('app tiếng Anh thì nhận thư tiếng Anh, app cũ vẫn nhận thư tiếng Việt', async () => {
  const mails = [], env = { DB: openDb(':memory:'), MAIL_FROM: 'Nuôi rắn <ma@example.com>', MAIL: async m => mails.push(m) };
  const ask = body => worker.fetch(new Request('http://localhost/account/code', { method: 'POST', body: JSON.stringify(body) }), env);
  assert.equal((await ask({ user: 'a@example.com', what: 'new', lang: 'en' })).status, 200);
  assert.equal((await ask({ user: 'b@example.com', what: 'new' })).status, 200);
  assert.match(mails[0].subject, /^\d{6} is your Iconda code$/);
  assert.equal(mails[0].from, 'Iconda <ma@example.com>');
  assert.match(mails[0].text, /create your account in Iconda/);
  assert.doesNotMatch(mails[0].text + mails[0].html, /[ăđơưạảấầẩậắằẳặẹẻẽếềểễệỉịọỏốồổỗộớờởỡợụủứừửữựỳỵỷỹ]/i);
  assert.match(mails[1].subject, /là mã Nuôi rắn của bạn$/);
  assert.equal(mails[1].from, env.MAIL_FROM);
  assert.match(mails[1].text, /tạo tài khoản trong trò chơi Nuôi rắn\. Mã có hiệu lực/);
});

test('trang quyền riêng tư có tiếng Anh', async () => {
  const page = await (await worker.fetch(new Request('http://localhost/privacy'), { CONTACT: 'a@example.com' })).text();
  assert.ok(page.includes('<html lang="en">') && page.includes('mailto:a@example.com') && page.includes('href="/quyen-rieng-tu"'));
});

test('Google hỏi tệp xác nhận thì trả đúng nội dung, không chuyển hướng', async () => {
  const answer = await worker.fetch(new Request('http://localhost/google8fdce726dd1cac60.html'), {});
  assert.equal(answer.status, 200);
  assert.equal(await answer.text(), 'google-site-verification: google8fdce726dd1cac60.html');
});
