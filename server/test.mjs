// node --test server/test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import worker from './worker.js';
import { openDb } from './local.mjs';

const key = n => n.toString(16).padStart(64, '0');
function world() {
  const env = { DB: openDb(':memory:') };
  const send = async (path, body, raw) => {
    const r = await worker.fetch(new Request('http://x' + path, body || raw ? { method: 'POST', body: raw ?? JSON.stringify(body) } : {}), env);
    return { status: r.status, ...(await r.json()) };
  };
  return { env, send, score: (k, more) => send('/score', { key: key(k), name: 'Rắn ' + k, hours: 1, meals: 0, size: 0.01, ...more }) };
}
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
  assert.deepEqual(me, { name: 'Rắn 1', hours: 15.4, meals: 30, size: 0.16 });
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
  for (let i = 1; i <= 60; i++) await score(i, { hours: 24 - i * 0.1 });
  await score(61, { hours: 23.9 });
  const last = await score(60, { view: true, hours: 18 });
  assert.equal(last.me.rank, 61); assert.equal(last.top.length, 50); assert.ok(!last.top.some(p => p.me));
  assert.deepEqual(last.top.slice(0, 3).map(p => p.rank), [1, 1, 3]);
  const second = await score(2, { view: true });
  assert.equal(second.top.find(p => p.me).name, 'Rắn 2'); assert.equal(second.me.rank, 3);
});

test('không lộ khoá hay id ra ngoài', async t => {
  clock(t); const { env, score, send } = world();
  await score(1);
  assert.deepEqual(Object.keys((await send('/top')).top[0]).sort(), ['hours', 'meals', 'name', 'rank', 'size']);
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

const snake = more => ({ hours: 30, meals: 25, bonus: 1.5, color: null, pattern: 'Diamond', rankKey: null, rankName: null, ...more });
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
