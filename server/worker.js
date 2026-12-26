// Máy chủ xếp hạng và tài khoản của Nuôi rắn, chạy trên Cloudflare Workers với cơ sở dữ liệu D1. Xem README.md.
//
//   GET  /top                                        bảng xếp hạng
//   POST /score {key, name, hours, meals, size}      gửi điểm; thêm "view": true để nhận luôn bảng và hạng của mình
//   POST /leave {key}                                rời bảng, xoá hết dữ liệu của mình
//
//   POST /account/new      {user, proof, save}       đăng ký, nhận thẻ đăng nhập (token)
//   POST /account/login    {user, proof, save?}      đăng nhập, nhận thẻ mới và con rắn; kèm save thì con đó thay con cũ
//                          {user, proof, look: true} chỉ xem con rắn, máy đang đăng nhập không bị đẩy ra
//   POST /account/save     {user, token, save}       lưu con rắn
//   POST /account/password {user, token, proof}      đổi mật khẩu
//   POST /account/logout   {user, token}
//
// proof là mật khẩu đã được game băm chậm (PBKDF2), nên máy chủ không bao giờ thấy mật khẩu thật.
//
// Máy chủ không tin số người chơi gửi lên. Tuổi rắn không thể tăng nhanh hơn thời gian thật, nên số giờ được công nhận
// không bao giờ quá START_HOURS cộng thời gian đã trôi qua kể từ lúc tham gia, tính bằng đồng hồ của máy chủ.

const START_HOURS = 24;      // rắn nuôi từ trước khi tham gia được tính ngay tối đa chừng này, phần dư được cộng dần
const MEALS_PER_HOUR = 150;  // ăn liên tục, mỗi lượt 3 icon, cũng không nhanh hơn được
const GROW_HOURS = 100, BEST_MEAL = 0.3; // khớp với Config.cs: GrowHours, và MealHours nhân 3 cho icon to nhất
const SHOWN = 50, DEEPEST = 1000;        // hiện bao nhiêu người, và đếm hạng tới đâu thì thôi
const TRIES = 10, COOL = 600; // gõ sai chừng này lần liền thì phải chờ chừng này giây
const REST = 60;             // hai lần ghi của một người cách nhau ít nhất chừng này giây

export default {
  async fetch(request, env) {
    try {
      const { pathname } = new URL(request.url), way = `${request.method} ${pathname}`;
      const account = request.method === 'POST' && pathname.startsWith('/account/') && Object.hasOwn(accounts, pathname.slice(9)) && accounts[pathname.slice(9)];
      if (!account && !['GET /top', 'POST /score', 'POST /leave'].includes(way)) return reply({ error: 'not_found' }, 404);
      if (env.LIMIT) { // địa chỉ mạng chỉ dùng để đếm lượt gọi, không lưu lại
        const { success } = await env.LIMIT.limit({ key: request.headers.get('cf-connecting-ip') ?? '' });
        if (!success) return reply({ error: 'too_many' }, 429);
      }
      if (way === 'GET /top') return reply({ top: await top(env.DB) });

      const body = await read(request);
      if (account) {
        if (!body || typeof body.user !== 'string' || !/^[a-z0-9_]{3,20}$/.test(body.user)) return reply({ error: 'bad_request' }, 400);
        return await account(env.DB, body, Math.floor(Date.now() / 1000));
      }
      if (!body || typeof body.key !== 'string' || !/^[0-9a-f]{64}$/.test(body.key)) return reply({ error: 'bad_request' }, 400);
      const id = await hash(body.key);
      if (way === 'POST /leave') {
        await env.DB.prepare('DELETE FROM players WHERE id = ?').bind(id).run();
        return reply({ left: true });
      }
      return await score(env.DB, id, body);
    } catch (e) {
      console.error(e);
      return reply({ error: 'server' }, 500);
    }
  },
};

async function score(db, id, body) {
  const name = cleanName(body.name);
  if (!name) return reply({ error: 'name' }, 400);
  if (![body.hours, body.meals, body.size].every(n => Number.isFinite(n) && n >= 0)) return reply({ error: 'bad_request' }, 400);

  const now = Math.floor(Date.now() / 1000);
  let me = await db.prepare('SELECT name, hours, meals, size, joined, seen FROM players WHERE id = ?').bind(id).first();
  if (!me || me.name !== name || now - me.seen >= REST) {
    const joined = me?.joined ?? now;
    const hours = Math.min(body.hours, START_HOURS + (now - joined) / 3600);
    const meals = Math.min(Math.floor(body.meals), Math.floor(hours * MEALS_PER_HOUR));
    const size = Math.min(body.size, 1 - Math.exp(-(hours + meals * BEST_MEAL) / GROW_HOURS));
    me = { name, hours, meals, size, joined, seen: now };
    await db.prepare(`INSERT INTO players (id, name, hours, meals, size, joined, seen) VALUES (?, ?, ?, ?, ?, ?, ?)
      ON CONFLICT (id) DO UPDATE SET name = excluded.name, hours = excluded.hours, meals = excluded.meals, size = excluded.size, seen = excluded.seen`)
      .bind(id, name, hours, meals, size, joined, now).run();
  }
  const mine = { name: me.name, hours: me.hours, meals: me.meals, size: me.size };
  if (body.view !== true) return reply({ me: mine });

  // Chỉ đếm hạng khi có người xem, và đếm có giới hạn, để không tốn lượt đọc của gói miễn phí.
  const above = await db.prepare('SELECT COUNT(*) AS n FROM (SELECT 1 FROM players WHERE hours > ? LIMIT ?)').bind(me.hours, DEEPEST).first();
  return reply({ me: { ...mine, rank: above.n < DEEPEST ? above.n + 1 : null }, top: await top(db, id) });
}

// ------------------------------------------------------------------ tài khoản

const SECRET = /^[0-9a-f]{64}$/, bad = () => reply({ error: 'bad_request' }, 400), out = () => reply({ error: 'signed_out' }, 401);

const accounts = {
  async new(db, { user, proof, save: raw }, now) {
    const save = cleanSave(raw);
    if (!SECRET.test(proof) || !save) return bad();
    const salt = secret(), token = secret();
    const made = await db.prepare(`INSERT INTO accounts (user, salt, pass, token, save, hours, meals, since, seen) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
      ON CONFLICT (user) DO NOTHING RETURNING user`)
      .bind(user, salt, await hash(salt + proof), await hash(token), JSON.stringify(save), save.hours, save.meals, now, now).first();
    return made ? reply({ token, save }) : reply({ error: 'taken' }, 409);
  },

  async login(db, { user, proof, look, save: raw }, now) {
    const mine = raw == null ? null : cleanSave(raw);
    if (!SECRET.test(proof) || raw != null && !mine) return bad();
    // Tính lượt thử ngay trong lệnh đọc, để gửi dồn nhiều lượt cùng lúc cũng không lách được.
    const row = await db.prepare(`UPDATE accounts SET tries = CASE WHEN ?1 - tried > ?2 THEN 1 ELSE tries + 1 END, tried = ?1
      WHERE user = ?3 AND (tries < ?4 OR ?1 - tried > ?2) RETURNING salt, pass, save`).bind(now, COOL, user, TRIES).first();
    if (!row) {
      const locked = await db.prepare('SELECT 1 AS yes FROM accounts WHERE user = ?').bind(user).first();
      return locked ? reply({ error: 'locked' }, 429) : reply({ error: 'login' }, 401);
    }
    if (await hash(row.salt + proof) !== row.pass) return reply({ error: 'login' }, 401);
    if (look === true) {
      await db.prepare('UPDATE accounts SET tries = 0 WHERE user = ?').bind(user).run();
      return reply({ save: JSON.parse(row.save) });
    }
    const token = secret();
    if (mine) await db.prepare('UPDATE accounts SET tries = 0, token = ?, seen = ?, save = ?, hours = ?, meals = ?, since = ? WHERE user = ?')
      .bind(await hash(token), now, JSON.stringify(mine), mine.hours, mine.meals, now, user).run();
    else await db.prepare('UPDATE accounts SET tries = 0, token = ?, seen = ? WHERE user = ?').bind(await hash(token), now, user).run();
    return reply({ token, save: mine ?? JSON.parse(row.save) });
  },

  async save(db, { user, token, save: raw }, now) {
    const save = cleanSave(raw);
    if (!SECRET.test(token) || !save) return bad();
    const id = await hash(token), row = await db.prepare('SELECT save, hours, meals, since FROM accounts WHERE user = ? AND token = ?').bind(user, id).first();
    if (!row) return out();
    const passed = (now - row.since) / 3600 + 0.1, old = JSON.parse(row.save); // dư vài phút cho đồng hồ hai bên lệch nhau
    save.hours = Math.min(save.hours, row.hours + passed);
    save.meals = Math.min(save.meals, row.meals + Math.floor(passed * MEALS_PER_HOUR));
    if (save.hours < old.hours) (save.hours = old.hours, save.meals = old.meals, save.bonus = old.bonus); // không bao giờ nhỏ lại
    const kept = await db.prepare('UPDATE accounts SET save = ?, seen = ? WHERE user = ? AND token = ? RETURNING user').bind(JSON.stringify(save), now, user, id).first();
    return kept ? reply({ save }) : out();
  },

  async password(db, { user, token, proof }) {
    if (!SECRET.test(token) || !SECRET.test(proof)) return bad();
    const salt = secret();
    const kept = await db.prepare('UPDATE accounts SET salt = ?, pass = ?, tries = 0 WHERE user = ? AND token = ? RETURNING user')
      .bind(salt, await hash(salt + proof), user, await hash(token)).first();
    return kept ? reply({ done: true }) : out();
  },

  async logout(db, { user, token }) {
    if (!SECRET.test(token)) return bad();
    await db.prepare('UPDATE accounts SET token = NULL WHERE user = ? AND token = ?').bind(user, await hash(token)).run();
    return reply({ done: true });
  },
};

/** Con rắn gửi lên, chỉ giữ những phần đã biết; có phần nào sai thì trả về null. */
function cleanSave(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const { hours, meals, bonus, color = null, pattern, rankKey = null, rankName = null } = raw;
  if (!Number.isFinite(hours) || hours < 0 || hours > 1e6 || !Number.isInteger(meals) || meals < 0 || meals > 1e9 || !Number.isFinite(bonus)) return null;
  if (color !== null && !(Number.isInteger(color) && color >= 0 && color <= 0xFFFFFF)) return null;
  if (typeof pattern !== 'string' || !/^[A-Za-z]{1,20}$/.test(pattern)) return null;
  if (rankKey !== null && !(typeof rankKey === 'string' && SECRET.test(rankKey)) || rankName !== null && !cleanName(rankName)) return null;
  const most = meals * BEST_MEAL;
  return { hours, meals, bonus: Math.max(-most, Math.min(most, bonus)), color, pattern, rankKey, rankName };
}

const secret = () => [...crypto.getRandomValues(new Uint8Array(32))].map(b => b.toString(16).padStart(2, '0')).join('');

async function top(db, id = '') {
  const { results } = await db.prepare('SELECT id, name, hours, meals, size FROM players ORDER BY hours DESC LIMIT ?').bind(SHOWN).all();
  let rank = 0;
  return results.map(({ id: who, ...p }, i) => {
    if (i === 0 || p.hours < results[i - 1].hours) rank = i + 1; // bằng giờ thì đồng hạng
    return { rank, ...p, ...(who === id && { me: true }) };
  });
}

/** Biệt danh 2 tới 16 ký tự: chữ, số, dấu cách, gạch ngang, gạch dưới. Không hợp lệ thì trả về null. */
function cleanName(raw) {
  if (typeof raw !== 'string' || raw.length > 100) return null;
  const name = raw.normalize('NFC').trim().replace(/ +/g, ' '), length = [...name].length;
  return length >= 2 && length <= 16 && /^[\p{L}\p{M}\p{N} _-]+$/u.test(name) && /[\p{L}\p{N}]/u.test(name) && !/\p{M}{3}/u.test(name) ? name : null;
}

async function read(request) {
  if (Number(request.headers.get('content-length') ?? 0) > 1000) return null;
  const text = await request.text();
  if (text.length > 1000) return null;
  try {
    const body = JSON.parse(text);
    return body && typeof body === 'object' ? body : null;
  } catch { return null; }
}

async function hash(key) {
  const bytes = new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(key)));
  return [...bytes].map(b => b.toString(16).padStart(2, '0')).join('');
}

const reply = (data, status = 200) => Response.json(data, { status, headers: { 'cache-control': 'no-store' } });
