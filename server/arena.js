// Đấu trường: rắn của mọi người trong một sân tròn. File này không dính tới Cloudflare, nên chạy thử được bằng Node.
//
// Field là luật chơi, chỉ tính toán. Room nối Field với người chơi qua những đường truyền có send(), close().
//
// Người chơi gửi lên: tin đầu là JSON {t:'hello', v, key, color, pattern}, sau đó chỉ gửi 4 byte: hướng (2 byte), đang lao, số thứ tự của lần gửi.
// Máy chủ gửi về: JSON cho những việc lâu lâu mới có, và ảnh chụp sân dạng nhị phân 10 lần mỗi giây, xem snapshot().

export const RULES = {
  rate: 20,          // mỗi giây tính chừng này nhịp
  every: 2,          // mấy nhịp thì gửi ảnh chụp một lần
  speed: 190,        // mọi con bò nhanh như nhau, đơn vị mỗi giây
  dash: 1.9,         // lao nhanh gấp mấy lần
  dashFor: 2,        // lao được mấy giây thì hết sức
  rest: 6,           // nghỉ mấy giây thì sức đầy lại
  again: 0.25,       // cạn sức rồi thì phải hồi tới mức này mới lao tiếp được
  turn: [14, 11],    // vòng quẹo hẹp nhất: số đầu cộng số sau nhân cỡ rắn; rắn to quẹo rộng hơn
  wait: 30,          // chết rồi chờ mấy giây
  shield: 3,         // vừa vào sân thì mấy giây không chết và không hạ được ai
  linger: 5,         // mất kết nối thì rắn còn trong sân mấy giây
  most: 30,          // sân chứa nhiều nhất mấy người
  room: [1300, 90],  // bán kính sân: số đầu cộng số sau nhân số người
  sizes: [1, 4],     // cỡ rắn: số đầu cộng số sau nhân mức lớn 0..1; khớp NewbornSize, AdultSize trong Config.cs
  idle: 180,         // không đụng vào chuột mấy giây thì mời ra
  silent: 15,        // không nghe thấy gì mấy giây thì coi như mất kết nối
  memory: 600,       // ra khỏi sân rồi thì còn nhớ điểm mấy giây
};
const RADIUS = 6.5, LENGTH = 360; // của con cỡ 1, khớp SetSize trong Snake.cs
const TAU = Math.PI * 2;

/** Bề dày thân ở chỗ cách đầu t phần chiều dài, so với chỗ dày nhất. Khớp SlimAt trong Snake.cs. */
const slim = t => t < 0.32 ? 0.72 + 0.28 * Math.sin(t / 0.32 * Math.PI / 2) : t < 0.5 ? 1 : 1 - 0.88 * ((t - 0.5) / 0.5) ** 1.4;

export class Field {
  constructor(random = Math.random) {
    this.random = random;
    this.snakes = new Map(); // id -> rắn, kể cả con đang chờ hồi sinh
    this.time = 0;
    this.tick = 0;
    this.radius = RULES.room[0];
  }

  add(id, grown) {
    const size = RULES.sizes[0] + RULES.sizes[1] * Math.min(1, Math.max(0, grown));
    const s = { id, size, r: RADIUS * size, length: LENGTH * size, score: 0, alive: false, back: 0, x: 0, y: 0, angle: 0, want: 0, boost: false, tired: false, power: 1, shield: 0, seen: 0, trail: [], far: 0 };
    this.snakes.set(id, s);
    return s;
  }

  spawn(s) {
    let best = -1;
    for (let k = 0; k < 24; k++) {
      const a = this.random() * TAU, d = Math.sqrt(this.random()) * this.radius * 0.8, x = Math.cos(a) * d, y = Math.sin(a) * d;
      let near = 1e9;
      for (const o of this.snakes.values()) if (o.alive && o !== s) for (let i = 0; i < o.trail.length; i += 4) near = Math.min(near, Math.hypot(o.trail[i].x - x, o.trail[i].y - y) - o.r);
      if (near > best) { best = near; s.x = x; s.y = y; }
    }
    s.angle = s.want = Math.atan2(-s.y, -s.x); // quay mặt vào giữa sân
    Object.assign(s, { alive: true, born: this.time, power: 1, tired: false, boost: false, far: 0, shield: RULES.shield, trail: [{ x: s.x, y: s.y, at: 0 }] });
  }

  /** Một nhịp. Trả về những cái chết: [{id, by}], by là null khi hai con đâm đầu nhau. */
  step() {
    const h = 1 / RULES.rate;
    this.time += h;
    this.tick++;
    const want = RULES.room[0] + RULES.room[1] * this.snakes.size;
    this.radius += Math.max(-40 * h, Math.min(120 * h, want - this.radius)); // sân rộng ra nhanh, hẹp lại từ từ
    const live = [...this.snakes.values()].filter(s => s.alive);
    for (const s of live) this.move(s, h);

    const hits = new Map(); // ai đâm vào những ai
    const at = (a, b) => { if (!hits.has(a)) hits.set(a, []); hits.get(a).push(b); };
    const ghosts = new Set(live.filter(s => s.shield > 0)), stuck = new Set();
    for (const a of live) for (const b of live) {
      if (a === b || !this.touches(a, b)) continue;
      if (ghosts.has(a) || ghosts.has(b)) { stuck.add(a).add(b); continue; }
      at(a, b);
    }
    // Hết giờ che chở mà còn đang chồng lên con khác thì chờ tách ra đã, không thì chết oan.
    for (const s of ghosts) if ((s.shield -= h) <= 0 && stuck.has(s) && this.time - s.born < RULES.shield + 6) s.shield = h / 2;

    const deaths = [];
    for (const [a, into] of hits) {
      const by = into.find(b => !hits.get(b)?.includes(a)); // hai con đâm đầu nhau thì không ai được điểm
      deaths.push({ id: a.id, by: by?.id ?? null });
      if (by) by.score++;
    }
    for (const { id } of deaths) {
      const s = this.snakes.get(id);
      Object.assign(s, { alive: false, back: this.time + RULES.wait, boost: false });
    }
    return deaths;
  }

  move(s, h) {
    if (s.power <= 0) s.tired = true;
    else if (s.power >= RULES.again) s.tired = false;
    s.dashing = s.boost && !s.tired;
    s.power = Math.max(0, Math.min(1, s.power + (s.dashing ? -h / RULES.dashFor : h / RULES.rest)));
    const most = RULES.speed / (RULES.turn[0] + RULES.turn[1] * s.size) * h;
    const off = Math.atan2(Math.sin(s.want - s.angle), Math.cos(s.want - s.angle));
    s.angle += Math.max(-most, Math.min(most, off));
    const go = RULES.speed * (s.dashing ? RULES.dash : 1) * h, x = s.x, y = s.y;
    s.x += Math.cos(s.angle) * go;
    s.y += Math.sin(s.angle) * go;
    const out = Math.hypot(s.x, s.y), edge = this.radius - s.r;
    if (out > edge) { // chạm mép thì quay đầu bò dọc theo mép
      s.x *= edge / out;
      s.y *= edge / out;
      const side = Math.atan2(s.y, s.x), lean = Math.atan2(Math.sin(s.angle - side), Math.cos(s.angle - side));
      if (Math.abs(lean) < Math.PI / 2) s.angle = side + (lean < 0 ? -Math.PI / 2 : Math.PI / 2);
    }
    const went = Math.hypot(s.x - x, s.y - y);
    if (went < 0.5) return;
    s.far += went;
    s.trail.push({ x: s.x, y: s.y, at: s.far });
    let old = 0;
    while (old < s.trail.length - 2 && s.trail[old + 1].at < s.far - s.length) old++;
    if (old > 8) s.trail.splice(0, old); // dọn từng mớ cho đỡ tốn
  }

  /** Mõm của a có đang chạm thân b không. */
  touches(a, b) {
    const nose = a.r * 0.62, x = a.x + Math.cos(a.angle) * a.r * 1.5, y = a.y + Math.sin(a.angle) * a.r * 1.5;
    const reach = nose + b.r;
    if (Math.hypot(x - b.x, y - b.y) > b.length + reach) return false;
    const t = b.trail, whole = Math.max(60, Math.min(b.length, b.far)); // vừa ra sân thì thân còn ngắn
    for (let i = t.length - 1; i > 0; i--) {
      const p = t[i], q = t[i - 1], back = b.far - p.at;
      if (back > b.length) break;
      if (Math.abs(p.x - x) > reach + 30 || Math.abs(p.y - y) > reach + 30) continue;
      const dx = q.x - p.x, dy = q.y - p.y, all = dx * dx + dy * dy, k = all > 0 ? Math.max(0, Math.min(1, ((x - p.x) * dx + (y - p.y) * dy) / all)) : 0;
      if (Math.hypot(p.x + dx * k - x, p.y + dy * k - y) < nose + b.r * slim(Math.min(1, back / whole))) return true;
    }
    return false;
  }
}

/** Sân cùng người chơi. find(khoá) trả về {id, name, size} của người đã tham gia bảng xếp hạng, không có thì null. */
export class Room {
  constructor(find, now = () => Date.now(), random) {
    this.find = find;
    this.now = now;
    this.field = new Field(random);
    this.people = new Map(); // mã người chơi -> chỗ của họ
    this.guests = new Set(); // đường truyền đã mở mà chưa xưng tên
    this.used = 0;           // tin đã nhận kể từ lần trước Arena hỏi
    this.start = now();
    this.done = 0;
  }

  get playing() { let n = 0; for (const p of this.people.values()) if (p.line) n++; return n; }
  get busy() { return this.people.size + this.guests.size > 0; }

  /** Một đường truyền mới. Trả về hai hàm để báo tin tới và báo đường truyền đứt. */
  open(line) {
    if (!this.busy) { this.start = this.now(); this.done = 0; } // sân vắng thì đồng hồ của nó đứng lại, giờ tính tiếp
    const link = { line, person: null, tokens: 40, last: this.now(), came: this.now(), asked: false };
    this.guests.add(link);
    return {
      message: data => this.message(link, data),
      closed: () => this.lost(link),
    };
  }

  async message(link, data) {
    const now = this.now();
    this.used++;
    link.tokens = Math.min(40, link.tokens + (now - link.last) / 1000 * 14);
    link.last = now;
    if (--link.tokens < 0) return this.kick(link, 'spam');
    if (typeof data === 'string') {
      if (link.asked) return this.kick(link, 'broken');
      link.asked = true;
      return await this.enter(link, data);
    }
    const p = link.person;
    if (!p) return link.asked ? undefined : this.kick(link, 'broken');
    const b = new Uint8Array(data);
    if (b.length !== 4) return this.kick(link, 'broken');
    const turn = b[0] | b[1] << 8, dash = b[2] === 1;
    if (turn !== p.turn || dash !== p.dash) p.moved = now;
    p.turn = turn;
    p.dash = dash;
    p.snake.seen = b[3];
    p.heard = now;
    const s = p.snake;
    s.want = turn / 65536 * TAU;
    s.boost = dash;
  }

  async enter(link, text) {
    let hello;
    try { hello = text.length <= 400 ? JSON.parse(text) : null; } catch { hello = null; }
    if (hello?.t !== 'hello' || typeof hello.key !== 'string' || !/^[0-9a-f]{64}$/.test(hello.key)) return this.kick(link, 'broken');
    if (hello.v !== 1) return this.kick(link, 'version');
    const who = await this.find(hello.key);
    if (link.gone) return;
    if (!who) return this.kick(link, 'join');

    this.guests.delete(link);
    let p = this.people.get(who.id);
    if (!p && this.people.size >= RULES.most) {
      // Người đã rời sân chỉ còn để nhớ điểm: nhường chỗ cho người đang muốn vào.
      const gone = [...this.people.values()].filter(q => !q.line && !q.snake.alive && q.snake.back <= this.field.time).sort((a, b) => a.left - b.left)[0];
      if (!gone) return this.kick(link, 'full');
      this.forget(gone);
    }
    const color = Number.isInteger(hello.color) && hello.color >= 0 && hello.color <= 0xFFFFFF ? hello.color : null;
    const pattern = Number.isInteger(hello.pattern) && hello.pattern >= 0 && hello.pattern < 32 ? hello.pattern : 0;
    if (p) {
      if (p.line) this.kick(p.link, 'elsewhere');
      Object.assign(p, { name: who.name, color, pattern });
    } else {
      let id = 1;
      while (this.field.snakes.has(id)) id++;
      p = { who: who.id, name: who.name, color, pattern, snake: this.field.add(id, who.size) };
      this.people.set(who.id, p);
    }
    const now = this.now();
    Object.assign(p, { line: link.line, link, heard: now, moved: now });
    link.person = p;
    this.tell(p, { t: 'hi', id: p.snake.id, tick: this.field.tick, radius: Math.round(this.field.radius), rules: { rate: RULES.rate, every: RULES.every, speed: RULES.speed, dash: RULES.dash, dashFor: RULES.dashFor, rest: RULES.rest, again: RULES.again, turn: RULES.turn, wait: RULES.wait } });
    for (const q of this.people.values()) if (q !== p) this.tell(p, this.card(q, true));
    this.all(this.card(p, true));
    if (!p.snake.alive && p.snake.back <= this.field.time) this.born(p);
    else if (!p.snake.alive) this.tell(p, { t: 'wait', for: +(p.snake.back - this.field.time).toFixed(1) });
  }

  /** Một người, kèm vệt thân nếu đang bò, để máy khác vẽ được ngay. */
  card(p, trail) {
    const s = p.snake, points = [];
    if (trail && s.alive) for (let i = s.trail.length - 1, last = Infinity; i >= 0 && s.far - s.trail[i].at <= s.length + 40; i--)
      if (last - s.trail[i].at > 16 || i === 0) { last = s.trail[i].at; points.push(Math.round(s.trail[i].x), Math.round(s.trail[i].y)); }
    return { t: 'in', id: s.id, name: p.name, size: +s.size.toFixed(3), color: p.color, pattern: p.pattern, score: s.score, alive: s.alive, trail: points };
  }

  born(p) {
    const s = p.snake;
    this.field.spawn(s);
    p.moved = Math.max(p.moved, this.now() - (RULES.idle - 20) * 1000);
    this.all({ t: 'born', id: s.id, x: Math.round(s.x), y: Math.round(s.y), angle: +s.angle.toFixed(3) });
  }

  lost(link) {
    link.gone = true;
    this.guests.delete(link);
    const p = link.person;
    if (!p || p.link !== link) return;
    Object.assign(p, { line: null, link: null, left: this.now() });
    p.snake.boost = false;
  }

  kick(link, why) {
    if (link.gone) return;
    try { link.line.send(JSON.stringify({ t: 'bye', why })); link.line.close(1000, why); } catch { /* đường truyền đã đứt */ }
    this.lost(link);
  }

  forget(p) {
    this.field.snakes.delete(p.snake.id);
    this.people.delete(p.who);
    this.all({ t: 'out', id: p.snake.id });
  }

  tell(p, what) {
    if (!p.line) return;
    try { p.line.send(typeof what === 'object' && !(what instanceof Uint8Array) ? JSON.stringify(what) : what); } catch { this.lost(p.link); }
  }

  all(what) {
    const text = what instanceof Uint8Array ? what : JSON.stringify(what);
    for (const p of this.people.values()) this.tell(p, text);
  }

  /** Gọi đều đều; tự tính bù cho đủ nhịp theo đồng hồ, trễ quá thì bỏ bớt chứ không dồn. */
  run() {
    const due = Math.floor((this.now() - this.start) / 1000 * RULES.rate);
    if (due - this.done > 10) this.done = due - 10;
    while (this.done < due) { this.done++; this.beat(); }
  }

  beat() {
    const now = this.now(), field = this.field;
    for (const { id, by } of field.step()) this.all({ t: 'die', id, by, score: by === null ? 0 : field.snakes.get(by).score });
    if (field.tick % RULES.every === 0) this.all(this.snapshot());
    if (field.tick % 5 !== 0) return;
    for (const link of [...this.guests]) if (now - link.came > RULES.silent * 1000) this.kick(link, 'silent');
    for (const p of [...this.people.values()]) {
      const s = p.snake;
      if (p.line) {
        if (now - p.heard > RULES.silent * 1000) { this.kick(p.link, 'silent'); continue; }
        if (now - p.moved > RULES.idle * 1000) { this.kick(p.link, 'idle'); continue; }
        if (!s.alive && s.back <= field.time) this.born(p);
      } else if (s.alive) {
        if (now - p.left > RULES.linger * 1000) { s.alive = false; s.back = 0; this.all({ t: 'away', id: s.id }); }
      } else if (now - p.left > RULES.memory * 1000 || !this.playing && s.back <= field.time) this.forget(p);
    }
  }

  /** Nhịp (4 byte), bán kính sân (2), số con (1), rồi mỗi con 10 byte: số của con rắn, x và y nhân 4, hướng, cờ (1 lao, 2 được che chở), sức, lần gửi mới nhất đã nhận được. */
  snapshot() {
    const live = [...this.field.snakes.values()].filter(s => s.alive), bytes = new Uint8Array(7 + live.length * 10), view = new DataView(bytes.buffer);
    view.setUint32(0, this.field.tick, true);
    view.setUint16(4, Math.round(this.field.radius), true);
    bytes[6] = live.length;
    live.forEach((s, i) => {
      const at = 7 + i * 10;
      bytes[at] = s.id;
      view.setInt16(at + 1, Math.round(s.x * 4), true);
      view.setInt16(at + 3, Math.round(s.y * 4), true);
      view.setUint16(at + 5, Math.round((s.angle / TAU % 1 + 1) % 1 * 65536) & 65535, true);
      bytes[at + 7] = (s.dashing ? 1 : 0) | (s.shield > 0 ? 2 : 0);
      bytes[at + 8] = Math.round(s.power * 255);
      bytes[at + 9] = s.seen;
    });
    return bytes;
  }

  /** Mời mọi người ra, chẳng hạn vì sắp hết lượt miễn phí trong ngày. */
  shut(why) {
    for (const link of [...this.guests]) this.kick(link, why);
    for (const p of [...this.people.values()]) if (p.line) this.kick(p.link, why);
  }
}
