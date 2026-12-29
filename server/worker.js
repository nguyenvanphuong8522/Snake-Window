// Máy chủ xếp hạng và tài khoản của Nuôi rắn, chạy trên Cloudflare Workers với cơ sở dữ liệu D1. Xem README.md.
//
//   GET  /top                                        bảng xếp hạng, con dài nhất đứng đầu
//   POST /score {user, token, key, name, hours, meals, size, reared}  gửi điểm, phải đang đăng nhập; thêm "view": true để nhận luôn bảng và hạng của mình
//   POST /leave {key}                                rời bảng, xoá hết dữ liệu của mình
//
//   GET  /arena                                      vào đấu trường, qua WebSocket; xem arena.js
//   GET  /arena/count                                đang có mấy người trong đấu trường
//   GET  /quyen-rieng-tu                             trang quyền riêng tư, tiếng Anh ở /privacy; chưa đặt CONTACT (xem wrangler.toml) thì chưa có
//
//   POST /account/code     {user, what}               gửi mã 6 số tới email; what là new (đăng ký) hoặc reset (quên mật khẩu)
//   POST /account/new      {user, proof, save, code, from?}  đăng ký, nhận thẻ đăng nhập (token); from {user, token} là tài khoản cũ được thay thế
//   POST /account/reset    {user, proof, code}        đặt mật khẩu mới, mọi máy phải đăng nhập lại
//   POST /account/login    {user, proof, save?}      đăng nhập, nhận thẻ mới và con rắn; kèm save thì con đó thay con cũ
//                          {user, proof, look: true} chỉ xem con rắn, máy đang đăng nhập không bị đẩy ra
//   POST /account/save     {user, token, save}       lưu con rắn
//   POST /account/password {user, token, proof}      đổi mật khẩu
//   POST /account/logout   {user, token}
//
// user là email. Bản 1.17.0 dùng tên đăng nhập và không có mã; các tài khoản đó vẫn chạy.
//
// proof là mật khẩu đã được game băm chậm (PBKDF2), nên máy chủ không bao giờ thấy mật khẩu thật.
//
// Máy chủ không tin số người chơi gửi lên. Tuổi rắn không thể tăng nhanh hơn thời gian thật, nên số giờ được công nhận
// không bao giờ quá START_HOURS cộng thời gian đã trôi qua kể từ lúc tham gia, tính bằng đồng hồ của máy chủ.

import { Room, current, maturity, raised } from './arena.js';
import { privacy } from './privacy.js';

const START_HOURS = 24;      // rắn nuôi từ trước khi tham gia được tính ngay tối đa chừng này, phần dư được cộng dần
const MEALS_PER_HOUR = 150;  // ăn liên tục, mỗi lượt 3 icon, cũng không nhanh hơn được
const BEST_MEAL = 0.3;       // khớp với Config.cs: MealHours nhân 3 cho icon to nhất
const SHOWN = 50, DEEPEST = 1000;        // hiện bao nhiêu người, và đếm hạng tới đâu thì thôi
const TRIES = 10, COOL = 600; // gõ sai chừng này lần liền thì phải chờ chừng này giây
const CODE_LIVES = 900, CODE_TRIES = 5;  // mã gửi qua thư sống chừng này giây, và gõ sai được chừng này lần
const MAIL_GAP = 60, MAILS_EACH = 5, MAILS_NET = 10, MAILS_ALL = 95; // giãn cách giữa hai thư, số thư một ngày cho mỗi email, mỗi địa chỉ mạng, và cả máy chủ (gói miễn phí của Resend là 100)
const BACK = 30;             // xem score()
const REST = 60;             // hai lần ghi của một người cách nhau ít nhất chừng này giây
const GRACE = 7 * 86400;     // dòng gửi từ hồi chưa bắt đăng nhập thì còn hiện chừng này giây sau lần gửi cuối; chủ nó đăng nhập là hiện lại
const GOOGLE = 'google8fdce726dd1cac60.html'; // tệp Google Search Console hỏi để biết trang này là của ai; bỏ đi là mất quyền xem. Để ở đây vì thư mục trang/ tự chuyển hướng địa chỉ có đuôi .html
const ARENA_CALLS = 90_000, ARENA_SECONDS = 96_000; // đấu trường tự nghỉ khi trong ngày đã dùng chừng này; gói miễn phí cho 100 000 lượt và 104 000 giây

export default {
  async fetch(request, env) {
    try {
      const { pathname } = new URL(request.url), way = `${request.method} ${pathname}`;
      const account = request.method === 'POST' && pathname.startsWith('/account/') && Object.hasOwn(accounts, pathname.slice(9)) && accounts[pathname.slice(9)];
      if (way === `GET /${GOOGLE}`) return new Response(`google-site-verification: ${GOOGLE}`, { headers: { 'content-type': 'text/html; charset=utf-8' } });
      if (['GET /quyen-rieng-tu', 'GET /privacy'].includes(way) && env.CONTACT) return new Response(privacy(env.CONTACT, way === 'GET /privacy'), { headers: { 'content-type': 'text/html; charset=utf-8', 'cache-control': 'public, max-age=3600' } });
      if (!account && !['GET /arena', 'GET /arena/count', 'POST /arena/pull', 'GET /top', 'POST /score', 'POST /leave'].includes(way)) return reply({ error: 'not_found' }, 404);
      if (env.LIMIT) { // địa chỉ mạng chỉ dùng để đếm lượt gọi, không lưu lại
        const { success } = await env.LIMIT.limit({ key: request.headers.get('cf-connecting-ip') ?? '' });
        if (!success) return reply({ error: 'too_many' }, 429);
      }
      if (way === 'GET /top') return reply({ top: await top(env.DB) });
      if (way === 'GET /arena/count') return reply({ playing: await arenaCount(env) });
      if (way === 'POST /arena/pull') return env.ARENA ? await arena(env).fetch('https://san/pull') : reply({ error: 'not_found' }, 404);
      if (way === 'GET /arena') {
        if (!env.ARENA || request.headers.get('upgrade')?.toLowerCase() !== 'websocket') return reply({ error: 'not_found' }, 404);
        return await arena(env).fetch(request);
      }

      const body = await read(request);
      if (account) {
        if (!body || typeof body.user !== 'string' || !NAME.test(body.user) && !isEmail(body.user)) return reply({ error: 'bad_request' }, 400);
        return await account(env.DB, body, Math.floor(Date.now() / 1000), env, request.headers.get('cf-connecting-ip'));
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

const arena = env => env.ARENA.get(env.ARENA.idFromName('san'), { locationHint: 'apac' });

let counted = { at: -Infinity, playing: 0 }; // hỏi sân cũng tốn lượt, nên nhớ câu trả lời mười giây
async function arenaCount(env) {
  if (!env.ARENA) return 0;
  if (Date.now() - counted.at > 10_000) {
    counted = { at: Date.now(), playing: counted.playing };
    counted.playing = (await (await arena(env).fetch('https://san/count')).json()).playing;
  }
  return counted.playing;
}

/** Tìm người đã tham gia bảng xếp hạng bằng tài khoản; cỡ rắn lấy từ đây chứ không tin máy người chơi. */
export async function findPlayer(db, key) {
  const id = await hash(key), row = await db.prepare('SELECT name, reared, arena, fed, day FROM players WHERE id = ? AND owner IS NOT NULL').bind(id).first();
  return row && { id, ...row };
}

/** Nhớ số giờ nuôi mà đấu trường đã cho hay đã lấy. Rời bảng xếp hạng rồi thì không còn dòng nào để ghi. */
export const keepArena = (db, id, { arena, fed, day }) => db.prepare('UPDATE players SET arena = ?, fed = ?, day = ? WHERE id = ?').bind(arena, fed, day, id).run();

/** Đấu trường: một chương trình duy nhất giữ cả sân trong bộ nhớ, chỉ chạy khi có người chơi. */
// Số tác giả đưa lên bằng bảng chỉnh nằm ở nhánh config; app cũng đọc file này, xem Numbers.cs. Địa chỉ theo tên nhánh trả về số cũ
// tới năm phút, nên hỏi nhánh đang ở commit nào trước rồi đọc theo commit.
const HEADS = 'https://github.com/nguyenvanphuong8522/Snake-Window.git/info/refs?service=git-upload-pack',
  NUMBERS = 'https://raw.githubusercontent.com/nguyenvanphuong8522/Snake-Window/', ASK_EVERY = 300_000;

export class Arena {
  constructor(ctx, env) {
    this.ctx = ctx;
    this.room = new Room(key => findPlayer(env.DB, key));
    this.room.save = (who, what) => ctx.waitUntil(keepArena(env.DB, who, what).catch(e => console.error('arena', e)));
    this.loop = null;
    this.spent = { day: 0, calls: 0, seconds: 0 };
    this.pulled = 0;
    ctx.blockConcurrencyWhile(async () => {
      this.spent = await ctx.storage.get('spent') ?? this.spent;
      this.room.retune(await ctx.storage.get('numbers')); // của lần trước, để vào sân là có ngay
    });
  }

  async fetch(request) {
    this.count(1);
    if (new URL(request.url).pathname === '/pull') {
      await this.pull(true);
      return reply({ numbers: current() });
    }
    if (request.headers.get('upgrade')?.toLowerCase() !== 'websocket') return reply({ playing: this.room.playing });
    const { 0: client, 1: server } = new WebSocketPair();
    server.accept();
    server.binaryType = 'arraybuffer';
    if (this.tired) {
      server.send(JSON.stringify({ t: 'bye', why: 'quota' }));
      server.close(1000, 'quota');
      return new Response(null, { status: 101, webSocket: client });
    }
    const line = this.room.open(server);
    server.addEventListener('message', e => this.ctx.waitUntil(line.message(e.data)));
    server.addEventListener('close', () => line.closed());
    server.addEventListener('error', () => line.closed());
    if (this.loop === null) {
      this.saved = Date.now();
      this.loop = setInterval(() => this.beat(), 10); // hỏi giờ dày hơn nhịp nhiều, để nhịp nào cũng đi đúng lúc
      this.ctx.waitUntil(this.pull());
    }
    return new Response(null, { status: 101, webSocket: client });
  }

  /**
   * Có người trong sân thì năm phút lại xem tác giả có đưa số mới lên không; bảng chỉnh gọi thì xem ngay. Ai gọi cũng được, vì số chỉ
   * lấy từ kho mã của tác giả. Không đọc được thì cứ dùng số đang có.
   */
  async pull(called = false) {
    const now = Date.now();
    if (now - this.pulled < (called ? 3000 : ASK_EVERY)) return;
    this.pulled = now;
    try {
      const heads = await fetch(HEADS, { cache: 'no-store' }), commit = heads.ok && /([0-9a-f]{40}) refs\/heads\/config\n/.exec(await heads.text())?.[1];
      if (!commit || commit === this.commit) return;
      const answer = await fetch(`${NUMBERS}${commit}/config.json`);
      if (!answer.ok) return;
      const text = await answer.text(), numbers = text.length < 50_000 ? JSON.parse(text).numbers : null;
      if (this.room.retune(numbers)) await this.ctx.storage.put('numbers', numbers);
      this.commit = commit;
    } catch (e) { console.error('numbers', e); }
  }

  get tired() { return this.spent.calls > ARENA_CALLS || this.spent.seconds > ARENA_SECONDS; }

  /** Cộng vào số đã dùng hôm nay; Cloudflare tính lại từ đầu lúc 0 giờ UTC, tức 7 giờ sáng ở Việt Nam. */
  count(calls, seconds = 0) {
    const day = Math.floor(Date.now() / 86_400_000);
    if (day !== this.spent.day) this.spent = { day, calls: 0, seconds: 0 };
    this.spent.calls += calls;
    this.spent.seconds += seconds;
  }

  beat() {
    this.room.run();
    const now = Date.now(), quiet = !this.room.busy;
    if (now - this.saved < 30_000 && !quiet) return;
    this.count(this.room.used / 20, (now - this.saved) / 1000); // hai mươi tin tính là một lượt
    this.room.used = 0;
    this.saved = now;
    this.ctx.waitUntil(this.ctx.storage.put('spent', this.spent));
    if (this.tired) this.room.shut('quota');
    if (!quiet) this.ctx.waitUntil(this.pull());
    if (quiet) { clearInterval(this.loop); this.loop = null; }
  }
}

/** Rắn lớn bằng nuôi mấy giờ, tính cả phần đấu trường cho hay lấy: càng nhiều thì càng dài. Phải viết y như chỉ mục players_by_hours trong schema.sql. */
const GROWN = 'max(0, reared + arena)';
/** Trả kèm size, mức trưởng thành 0..1, cho app trước bản 1.29.0. */
const shown = ({ reared, arena, ...p }) => { const grown = Math.max(0, reared + arena); return { ...p, arena, grown, size: maturity(grown) }; };
/** Dòng nào được hiện trên bảng. */
const LISTED = '(owner IS NOT NULL OR seen > ?)';

async function score(db, id, body) {
  const name = cleanName(body.name);
  if (!name) return reply({ error: 'name' }, 400);
  const claim = body.reared ?? (Number.isFinite(body.size) ? raised(body.size) : NaN); // app trước bản 1.29.0 chỉ gửi size
  if (![body.hours, body.meals, claim].every(n => Number.isFinite(n) && n >= 0)) return reply({ error: 'bad_request' }, 400);

  if (typeof body.user !== 'string' || !NAME.test(body.user) && !isEmail(body.user) || !SECRET.test(body.token)) return reply({ error: 'account' }, 401);
  if (!await db.prepare('SELECT 1 AS yes FROM accounts WHERE user = ? AND token = ?').bind(body.user, await hash(body.token)).first()) return out();

  const now = Math.floor(Date.now() / 1000), owner = await hash(body.user);
  let me = await db.prepare('SELECT name, hours, meals, reared, joined, seen, arena, owner FROM players WHERE id = ?').bind(id).first();
  if (!me || me.name !== name || me.owner !== owner || now - me.seen >= REST) {
    if (me?.owner !== owner) await db.prepare('DELETE FROM players WHERE owner = ? AND id <> ?').bind(owner, id).run(); // mỗi tài khoản chỉ một con trên bảng
    const joined = me?.joined ?? now;
    const hours = Math.min(body.hours, START_HOURS + (now - joined) / 3600);
    const meals = Math.min(Math.floor(body.meals), Math.floor(hours * MEALS_PER_HOUR));
    const reared = Math.min(claim, hours + meals * BEST_MEAL);
    // Rời bảng rồi vào lại thì mang theo phần đấu trường đã lấy, không thì rời bảng là hết gầy. Phần được cho thì chỉ nhận tới một mức.
    const arena = me?.arena ?? Math.max(-1000, Math.min(BACK, Number.isFinite(body.arena) ? body.arena : 0));
    me = { name, hours, meals, reared, joined, seen: now, arena, owner };
    await db.prepare(`INSERT INTO players (id, name, hours, meals, size, reared, joined, seen, arena, owner) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
      ON CONFLICT (id) DO UPDATE SET name = excluded.name, hours = excluded.hours, meals = excluded.meals, size = excluded.size, reared = excluded.reared, seen = excluded.seen, owner = excluded.owner`)
      .bind(id, name, hours, meals, maturity(reared), reared, joined, now, arena, owner).run();
  }
  const mine = shown({ name: me.name, hours: me.hours, meals: me.meals, reared: me.reared, arena: me.arena });
  if (body.view !== true) return reply({ me: mine });

  // Chỉ đếm hạng khi có người xem, và đếm có giới hạn, để không tốn lượt đọc của gói miễn phí.
  const above = await db.prepare(`SELECT COUNT(*) AS n FROM (SELECT 1 FROM players WHERE ${GROWN} > (SELECT ${GROWN} FROM players WHERE id = ?) AND ${LISTED} LIMIT ?)`).bind(id, now - GRACE, DEEPEST).first();
  return reply({ me: { ...mine, rank: above.n < DEEPEST ? above.n + 1 : null }, top: await top(db, id) });
}

// ------------------------------------------------------------------ tài khoản

const NAME = /^[a-z0-9_]{3,20}$/, SECRET = /^[0-9a-f]{64}$/, bad = () => reply({ error: 'bad_request' }, 400), out = () => reply({ error: 'signed_out' }, 401);

const accounts = {
  async code(db, { user, what, lang }, now, env, net) {
    if (what !== 'new' && what !== 'reset' || !isEmail(user)) return bad();
    const known = await db.prepare('SELECT 1 AS yes FROM accounts WHERE user = ?').bind(user).first();
    if (what === 'new' && known) return reply({ error: 'taken' }, 409);
    if (what === 'reset' && !known) return reply({ error: 'no_account' }, 404);
    return await sendCode(db, env, net, user, what, now, lang === 'en');
  },

  async new(db, { user, proof, save: raw, code, from }, now) {
    const save = cleanSave(raw);
    if (!SECRET.test(proof) || !save) return bad();
    if (!NAME.test(user)) {
      const error = await useCode(db, user, 'new', code, now);
      if (error) return reply({ error }, 400);
    }
    const salt = secret(), token = secret();
    const made = await db.prepare(`INSERT INTO accounts (user, salt, pass, token, save, hours, meals, since, seen) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
      ON CONFLICT (user) DO NOTHING RETURNING user`)
      .bind(user, salt, await hash(salt + proof), await hash(token), JSON.stringify(save), save.hours, save.meals, now, now).first();
    if (!made) return reply({ error: 'taken' }, 409);
    if (from && SECRET.test(from.token) && typeof from.user === 'string') await db.prepare('DELETE FROM accounts WHERE user = ? AND token = ?').bind(from.user, await hash(from.token)).run();
    return reply({ token, save });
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
    if (save.hours < old.hours) (save.hours = old.hours, save.meals = old.meals, save.bonus = old.bonus, save.arena = old.arena); // không bao giờ nhỏ lại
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

  async reset(db, { user, code, proof }, now) {
    if (!SECRET.test(proof)) return bad();
    const error = await useCode(db, user, 'reset', code, now);
    if (error) return reply({ error }, 400);
    const salt = secret();
    await db.prepare('UPDATE accounts SET salt = ?, pass = ?, token = NULL, tries = 0 WHERE user = ?').bind(salt, await hash(salt + proof), user).run();
    return reply({ done: true });
  },
};

/** Gửi mã 6 số. Đếm lượt trước khi gửi, để không ai dùng máy chủ này làm chỗ dội thư. */
async function sendCode(db, env, net, email, what, now, english) {
  if (!env.MAIL && !env.RESEND_KEY) return reply({ error: 'mail_off' }, 503);
  const day = Math.floor(now / 86400);
  const spend = (who, most, gap) => db.prepare(`INSERT INTO mails (who, day, count, last) VALUES (?1, ?2, 1, ?3)
    ON CONFLICT (who) DO UPDATE SET count = CASE WHEN day = ?2 THEN count + 1 ELSE 1 END, day = ?2, last = ?3
    WHERE (day <> ?2 OR count < ?4) AND ?3 - last >= ?5 RETURNING who`).bind(who, day, now, most, gap).first();
  await db.prepare('DELETE FROM mails WHERE day < ?').bind(day).run();
  if (net && !await spend('net:' + await hash(`${day}/${net}`), MAILS_NET, 0) || !await spend('mail:' + await hash(email), MAILS_EACH, MAIL_GAP)) return reply({ error: 'mail_soon' }, 429);
  if (!await spend('all', MAILS_ALL, 0)) return reply({ error: 'mail_full' }, 429);

  const code = String(crypto.getRandomValues(new Uint32Array(1))[0] % 1_000_000).padStart(6, '0');
  await db.prepare(`INSERT INTO codes (user, what, code, sent, tries) VALUES (?1, ?2, ?3, ?4, 0)
    ON CONFLICT (user) DO UPDATE SET what = ?2, code = ?3, sent = ?4, tries = 0`)
    .bind(email, what, await hash(`${email}/${what}/${code}`), now).run();

  const good = await (env.MAIL ?? resend)({
    to: [email], ...letter(code, what, english, env.MAIL_FROM),
  }, env);
  return good ? reply({ done: true }) : reply({ error: 'mail_failed' }, 502);
}

/** Nội dung thư. App từ bản 1.30 mới nói mình dùng tiếng gì; không nói thì là tiếng Việt. */
function letter(code, what, english, from) {
  const fresh = what === 'new';
  const [game, subject, use, life, warn] = english
    ? ['Iconda', `${code} is your Iconda code`, `Use this code to ${fresh ? 'create your account' : 'set a new password'} in`, 'The code works for 15 minutes.', "If you didn't ask for this, just ignore this email, and don't give the code to anyone."]
    : ['Nuôi rắn', `${code} là mã Nuôi rắn của bạn`, `Dùng mã này để ${fresh ? 'tạo tài khoản' : 'đặt mật khẩu mới'} trong trò chơi`, 'Mã có hiệu lực trong 15 phút.', 'Nếu không phải bạn yêu cầu thì cứ bỏ qua thư này, và đừng đưa mã cho ai.'];
  return {
    from: english ? from.replace(/^[^<]*</, 'Iconda <') : from, subject,
    text: `${english ? 'Your code is' : 'Mã của bạn là'} ${code}\n\n${use} ${game}. ${life}\n\n${warn}`,
    html: `<div style="font-family:Segoe UI,Arial,sans-serif;color:#263026;max-width:420px;margin:auto;padding:24px"><p>${use} <b>${game}</b>:</p><p style="font-size:32px;letter-spacing:6px;font-weight:600;background:#def0d6;border-radius:12px;padding:16px;text-align:center">${code}</p><p>${life}</p><p style="color:#707a6e;font-size:13px">${warn}</p></div>`,
  };
}

/** Thử một mã, trả về mã lỗi. Lượt thử được tính ngay trong lệnh đọc nên gõ dồn dập cũng không quá số lần cho phép. */
async function useCode(db, user, what, code, now) {
  if (typeof code !== 'string' || !/^\d{6}$/.test(code)) return 'code';
  const row = await db.prepare('UPDATE codes SET tries = tries + 1 WHERE user = ? AND what = ? AND code IS NOT NULL AND sent > ? AND tries < ? RETURNING code')
    .bind(user, what, now - CODE_LIVES, CODE_TRIES).first();
  if (!row) return 'code_old';
  if (await hash(`${user}/${what}/${code}`) !== row.code) return 'code';
  return await db.prepare('UPDATE codes SET code = NULL WHERE user = ? AND code = ? RETURNING user').bind(user, row.code).first() ? null : 'code_old'; // mỗi mã dùng một lần
}

async function resend(mail, env) {
  const answer = await fetch('https://api.resend.com/emails', {
    method: 'POST', headers: { authorization: `Bearer ${env.RESEND_KEY}`, 'content-type': 'application/json', 'user-agent': 'nuoi-ran' }, body: JSON.stringify(mail),
  });
  if (!answer.ok) console.error('resend', answer.status, (await answer.text()).slice(0, 300));
  return answer.ok;
}

const isEmail = text => typeof text === 'string' && text.length <= 100 && /^[a-z0-9._%+-]{1,64}@([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}$/.test(text);

/** Con rắn gửi lên, chỉ giữ những phần đã biết; có phần nào sai thì trả về null. */
function cleanSave(raw) {
  if (!raw || typeof raw !== 'object') return null;
  const { hours, meals, bonus, arena = 0, color = null, pattern, rankKey = null, rankName = null } = raw;
  if (!Number.isFinite(hours) || hours < 0 || hours > 1e6 || !Number.isInteger(meals) || meals < 0 || meals > 1e9 || !Number.isFinite(bonus) || !Number.isFinite(arena) || Math.abs(arena) > 1e6) return null;
  if (color !== null && !(Number.isInteger(color) && color >= 0 && color <= 0xFFFFFF)) return null;
  if (typeof pattern !== 'string' || !/^[A-Za-z]{1,20}$/.test(pattern)) return null;
  if (rankKey !== null && !(typeof rankKey === 'string' && SECRET.test(rankKey)) || rankName !== null && !cleanName(rankName)) return null;
  const most = meals * BEST_MEAL;
  return { hours, meals, bonus: Math.max(-most, Math.min(most, bonus)), color, pattern, rankKey, rankName, ...(arena !== 0 && { arena }) };
}

const secret = () => [...crypto.getRandomValues(new Uint8Array(32))].map(b => b.toString(16).padStart(2, '0')).join('');

async function top(db, id = '') {
  const { results } = await db.prepare(`SELECT id, name, hours, meals, reared, arena FROM players WHERE ${LISTED} ORDER BY ${GROWN} DESC LIMIT ?`).bind(Math.floor(Date.now() / 1000) - GRACE, SHOWN).all();
  let rank = 0, last = Infinity;
  return results.map(({ id: who, ...row }, i) => {
    const p = shown(row);
    if (p.grown < last) rank = i + 1; // dài bằng nhau thì đồng hạng
    last = p.grown;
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
