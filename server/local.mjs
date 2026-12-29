// Chạy thử máy chủ xếp hạng ngay trên máy, không cần tài khoản Cloudflare: node server/local.mjs [cổng]
// Dùng đúng worker.js, chỉ thay D1 bằng SQLite có sẵn trong Node (từ bản 24). Dữ liệu nằm ở server/local.db.
// Thêm vài con rắn thử trong đấu trường: node server/local.mjs 8787 6
import { createServer } from 'node:http';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { DatabaseSync } from 'node:sqlite';
import { fileURLToPath } from 'node:url';
import worker, { findPlayer, keepArena } from './worker.js';
import { Room, RULES } from './arena.js';

export function openDb(file) {
  const db = new DatabaseSync(file);
  const run = name => db.exec(readFileSync(new URL(name, import.meta.url), 'utf8')), had = db.prepare('PRAGMA table_info(players)').all().map(c => c.name);
  if (had.length > 0 && !had.includes('arena')) run('./them-cot-1.25.sql'); // file lập từ bản trước
  if (had.length > 0 && !had.includes('owner')) run('./them-cot-1.27.sql');
  if (had.length > 0 && !had.includes('reared')) run('./them-cot-1.29.sql');
  run('./schema.sql');
  const statement = (sql, args = []) => ({
    bind: (...a) => statement(sql, a),
    first: async () => db.prepare(sql).get(...args) ?? null, // cả lệnh ghi có RETURNING
    all: async () => ({ results: db.prepare(sql).all(...args).map(r => ({ ...r })) }),
    run: async () => db.prepare(sql).run(...args),
  });
  return { prepare: sql => statement(sql) };
}

/** Phần WebSocket vừa đủ để chơi thử trên máy. Trên mạng thì Cloudflare lo việc này. */
function upgrade(room, request, socket) {
  const key = request.headers['sec-websocket-key'];
  if (request.url !== '/arena' || !key) return socket.end('HTTP/1.1 404 Not Found\r\n\r\n');
  socket.setNoDelay(true);
  socket.write(`HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ${createHash('sha1').update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64')}\r\n\r\n`);
  let open = true, rest = Buffer.alloc(0);
  const frame = (kind, data) => {
    if (!open) return;
    const body = Buffer.from(data), head = body.length < 126 ? Buffer.from([0x80 | kind, body.length]) : Buffer.from([0x80 | kind, 126, body.length >> 8, body.length & 255]);
    socket.write(Buffer.concat([head, body]));
  };
  const line = room.open({
    send: data => frame(typeof data === 'string' ? 1 : 2, data),
    close: (code, why) => { frame(8, Buffer.concat([Buffer.from([code >> 8, code & 255]), Buffer.from(why)])); open = false; socket.end(); },
  });
  socket.on('data', chunk => {
    rest = Buffer.concat([rest, chunk]);
    while (open && rest.length >= 6) {
      const kind = rest[0] & 15, short = rest[1] & 127, at = short === 126 ? 4 : 2, size = short === 126 ? rest.readUInt16BE(2) : short;
      if (short === 127 || !(rest[1] & 128)) return socket.destroy();
      if (rest.length < at + 4 + size) return;
      const body = Buffer.from(rest.subarray(at + 4, at + 4 + size).map((b, i) => b ^ rest[at + (i & 3)]));
      rest = rest.subarray(at + 4 + size);
      if (kind === 1) line.message(body.toString());
      else if (kind === 2) line.message(body);
      else if (kind === 9) frame(10, body);
      else if (kind === 8) { frame(8, body.subarray(0, 2)); open = false; socket.end(); }
    }
  });
  const gone = () => { open = false; line.closed(); };
  socket.on('close', gone);
  socket.on('error', gone);
}

const TRIAL = 'f'.repeat(56); // khoá của rắn thử

/** Vài con rắn thử đi lang thang và biết né, để một mình cũng chơi thử được. Chỉ có ở máy chủ thử. */
function wander(room, count) {
  for (let i = 0; i < count; i++) {
    const key = TRIAL + i.toString(16).padStart(8, '0'), color = [null, 0xD98C4A, 0x5B8FD6, 0xC45A6B, 0x8E6BC4, 0xD4B23C][i % 6];
    const hello = () => {
      const line = room.open({ send() {}, close() { setTimeout(hello, 3000); } });
      line.message(JSON.stringify({ t: 'hello', v: 4, key, color, pattern: i % 6 }));
      let turn = 0, spin = 0, rate = 0, side = 0, dodge = 0, dash = 0;
      const steer = setInterval(() => {
        const me = [...room.people.values()].find(p => p.who === `thu-${i}`);
        if (!me?.line) return clearInterval(steer);
        const s = me.snake;
        if (Math.random() < 0.025) spin = (Math.random() - 0.5) * 0.5;
        turn = s.angle + spin;
        if (Math.hypot(s.x, s.y) > room.field.radius * 0.8) turn = Math.atan2(-s.y, -s.x);
        let near = 130 + s.r * 3, beside = 0;
        for (const o of room.field.snakes.values()) if (o !== s && o.alive) for (let k = 0; k < o.trail.length; k += 3) {
          const dx = o.trail[k].x - s.x, dy = o.trail[k].y - s.y, far = Math.hypot(dx, dy) - o.r;
          if (far < near && Math.cos(Math.atan2(dy, dx) - s.angle) > 0.2) { near = far; beside = Math.atan2(dy, dx); if (dodge <= 0) side = Math.sin(beside - s.angle) > 0 ? -1.7 : 1.7; dodge = 8; turn = beside + side; }
        }
        dodge--;
        // Lái êm tay như người: tốc độ quay tăng giảm dần, đã né về phía nào thì né hẳn về phía đó.
        const off = Math.atan2(Math.sin(turn - s.angle), Math.cos(turn - s.angle));
        rate += (Math.max(-6, Math.min(6, off * 5)) - rate) * 0.4;
        turn = s.angle + rate * 0.08;
        const t = Math.round(((turn / (Math.PI * 2)) % 1 + 1) % 1 * 65536) & 65535;
        line.message(new Uint8Array([t & 255, t >> 8, (dash = dash > 0 ? dash - 1 : Math.random() < 0.004 ? 12 : 0) ? 1 : 0, 0]));
      }, 80);
    };
    hello();
  }
}

export function serve(env, port, extra = 0) {
  const trial = key => {
    if (!extra || !key.startsWith(TRIAL)) return null;
    const i = parseInt(key.slice(TRIAL.length), 16);
    return { id: `thu-${i}`, name: `Rắn thử ${i + 1}`, reared: [0, 20, 60, 170, 500, 1500][i % 6] }; // đủ cỡ từ bé tới to
  };
  const room = new Room(async key => trial(key) ?? await findPlayer(env.DB, key));
  room.save = (who, what) => keepArena(env.DB, who, what);
  env.ARENA ??= { idFromName: () => 0, get: () => ({ fetch: async () => Response.json({ playing: room.playing }) }) };
  const beat = setInterval(() => room.run(), 10);
  const codes = new Map(), post = env.MAIL; // mã vừa gửi, để bản Tune tự đăng ký tài khoản thử; trên mạng không có đường này
  if (post) env.MAIL = async mail => { codes.set(String(mail.to), mail.subject.slice(0, 6)); return post(mail); };
  const server = createServer(async (req, res) => {
    const chunks = [];
    for await (const c of req) chunks.push(c);
    if (req.method === 'POST' && req.url === '/arena/rules') { // bảng chỉnh số kéo tới đâu thì sân đổi tới đó; trên mạng không có đường này
      let numbers;
      try { numbers = JSON.parse(Buffer.concat(chunks).toString()); } catch { numbers = null; }
      room.retune(numbers);
      res.writeHead(200, { 'content-type': 'application/json' });
      return res.end('{"ok":true}');
    }
    if (req.method === 'GET' && req.url.startsWith('/thu/ma/')) {
      res.writeHead(200, { 'content-type': 'application/json' });
      return res.end(JSON.stringify({ digits: codes.get(req.url.slice(8)) ?? null }));
    }
    const answer = await worker.fetch(new Request(`http://localhost${req.url}`, {
      method: req.method, headers: req.headers, ...(chunks.length && { body: Buffer.concat(chunks) }),
    }), env);
    res.writeHead(answer.status, Object.fromEntries(answer.headers));
    res.end(await answer.text());
  });
  server.on('upgrade', (req, socket) => upgrade(room, req, socket));
  server.on('close', () => clearInterval(beat));
  server.room = room;
  if (extra) wander(room, Math.min(extra, RULES.most - 5));
  return new Promise(done => server.listen(port, '127.0.0.1', () => done(server))); // chỉ máy này gọi được
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const port = Number(process.argv[2] ?? 8787);
  const MAIL = async mail => (console.log(`Thư giả gửi tới ${mail.to}: ${mail.subject}`), true); // chạy thử thì mã hiện ở đây, không gửi thư thật
  await serve({ DB: openDb(fileURLToPath(new URL('./local.db', import.meta.url))), MAIL }, port, Number(process.argv[3] ?? 0));
  console.log(`Máy chủ xếp hạng thử: http://localhost:${port}/top  (Ctrl+C để tắt)`);
}
