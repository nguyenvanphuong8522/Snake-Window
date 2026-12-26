// Chạy thử máy chủ xếp hạng ngay trên máy, không cần tài khoản Cloudflare: node server/local.mjs [cổng]
// Dùng đúng worker.js, chỉ thay D1 bằng SQLite có sẵn trong Node (từ bản 24). Dữ liệu nằm ở server/local.db.
import { createServer } from 'node:http';
import { readFileSync } from 'node:fs';
import { DatabaseSync } from 'node:sqlite';
import { fileURLToPath } from 'node:url';
import worker from './worker.js';

export function openDb(file) {
  const db = new DatabaseSync(file);
  db.exec(readFileSync(new URL('./schema.sql', import.meta.url), 'utf8'));
  const statement = (sql, args = []) => ({
    bind: (...a) => statement(sql, a),
    first: async () => db.prepare(sql).get(...args) ?? null, // cả lệnh ghi có RETURNING
    all: async () => ({ results: db.prepare(sql).all(...args).map(r => ({ ...r })) }),
    run: async () => db.prepare(sql).run(...args),
  });
  return { prepare: sql => statement(sql) };
}

export function serve(env, port) {
  const server = createServer(async (req, res) => {
    const chunks = [];
    for await (const c of req) chunks.push(c);
    const answer = await worker.fetch(new Request(`http://localhost${req.url}`, {
      method: req.method, headers: req.headers, ...(chunks.length && { body: Buffer.concat(chunks) }),
    }), env);
    res.writeHead(answer.status, Object.fromEntries(answer.headers));
    res.end(await answer.text());
  });
  return new Promise(done => server.listen(port, '127.0.0.1', () => done(server))); // chỉ máy này gọi được
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const port = Number(process.argv[2] ?? 8787);
  const MAIL = async mail => (console.log(`Thư giả gửi tới ${mail.to}: ${mail.subject}`), true); // chạy thử thì mã hiện ở đây, không gửi thư thật
  await serve({ DB: openDb(fileURLToPath(new URL('./local.db', import.meta.url))), MAIL }, port);
  console.log(`Máy chủ xếp hạng thử: http://localhost:${port}/top  (Ctrl+C để tắt)`);
}
