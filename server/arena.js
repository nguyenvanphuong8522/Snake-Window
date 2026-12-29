// Đấu trường: rắn của mọi người trong một sân tròn. File này không dính tới Cloudflare, nên chạy thử được bằng Node.
//
// Field là luật chơi, chỉ tính toán. Room nối Field với người chơi qua những đường truyền có send(), close().
//
// Người chơi gửi lên: tin đầu là JSON {t:'hello', v, key, color, pattern}, sau đó chỉ gửi 4 byte: hướng (2 byte), đang lao (bit 0)
// cùng độ trễ của hình trên máy họ (7 bit còn lại, mỗi nấc 5 ms), số thứ tự của lần gửi.
// Máy chủ gửi về: JSON cho những việc lâu lâu mới có, và ảnh chụp sân dạng nhị phân mỗi nhịp một lần, xem snapshot().

// Những số có tên trong KNOBS ở dưới thì chỉnh bằng bảng chỉnh số (dotnet run -c Tune), không cần sửa ở đây: số ở đây chỉ dùng
// khi chưa nhận được số từ bảng.
export const RULES = {
  rate: 30,          // mỗi giây tính chừng này nhịp; Cloudflare không tính tiền tin gửi về, nên dày hơn cũng không tốn thêm
  every: 1,          // mấy nhịp thì gửi ảnh chụp một lần
  speed: 190,        // mọi con bò nhanh như nhau, đơn vị mỗi giây
  dash: 2.4,         // lao nhanh gấp mấy lần
  dashFor: 2,        // lao được mấy giây thì hết sức
  rest: 6,           // nghỉ mấy giây thì sức đầy lại
  again: 0.25,       // cạn sức rồi thì phải hồi tới mức này mới lao tiếp được
  turn: [14, 11],    // vòng quẹo hẹp nhất: số đầu cộng số sau nhân cỡ rắn; rắn to quẹo rộng hơn, tới cỡ body[3] thì thôi
  body: [0.9, 1.1, 0.75, 5], // dáng trong sân, thon và dài hơn ngoài desktop: dày bằng body[0] * cỡ ^ body[2], tới cỡ body[3] thì thôi dày thêm; dài gấp body[1]
  wait: 30,          // chết rồi chờ mấy giây
  shield: 3,         // vừa vào sân thì mấy giây không chết và không hạ được ai
  linger: 5,         // mất kết nối thì rắn còn trong sân mấy giây
  most: 30,          // sân chứa nhiều nhất mấy người
  room: [1300, 40, 0.04, 8000], // bán kính sân: số đầu, cộng số sau cho mỗi người, cộng chừng này phần tổng chiều dài các con; nhiều nhất là số cuối
  sizes: [1, 4],     // rắn dài mấy mét: số đầu cộng số sau nhân ln(1 + giờ / grow), nên càng lớn càng chậm mà không bao giờ dừng; khớp Growth trong PetState.cs
  idle: 180,         // không đụng vào chuột mấy giây thì mời ra
  silent: 15,        // không nghe thấy gì mấy giây thì coi như mất kết nối
  memory: 600,       // ra khỏi sân rồi thì còn nhớ điểm mấy giây

  // Lớn lên và gầy đi. Mọi thứ tính bằng giờ nuôi như ngoài desktop: một icon cỡ vừa là 0,1 giờ.
  grow: 100,         // khớp GrowHours trong Config.cs
  lose: 0.04,        // chết thì mất chừng này phần
  keep: 0.8,         // nhưng không bao giờ tụt dưới chừng này phần của số tự nuôi ngoài desktop
  drop: 0.8,         // hạt để lại chứa chừng này phần của số vừa mất; ít hơn số mất nên rủ nhau chết qua chết lại không có lời
  least: 0.2,        // con còn bé, không mất gì, vẫn để lại chừng này
  slow: [5, 0.2],    // trong một ngày càng ăn càng ít thấm: ăn x giờ hạt thì lớn thêm k * ln(1 + x / k), với k là số đầu cộng số sau nhân số giờ tự nuôi
  rot: 40,           // hạt nằm mấy giây rồi tan
  heap: 500,         // cả sân nhiều nhất chừng này hạt
};

/** Người chơi thấy rắn khác trễ mấy giây: chừng này nếu máy họ không nói (bản cũ), và tin họ nhiều nhất tới đâu. */
const LATE = 0.15, LATEST = 0.25;

/** Số nào trong Config.cs ứng với số nào ở trên, được từ đâu tới đâu, và là số thứ mấy nếu đó là một dãy. Khoảng khớp với Config.cs. */
const KNOBS = {
  ArenaSpeed: ['speed', 100, 400], ArenaDash: ['dash', 1, 6], ArenaDashFor: ['dashFor', 0.5, 10], ArenaRest: ['rest', 1, 30],
  ArenaTurn: ['turn', 5, 60, 0], ArenaTurnGrow: ['turn', 0, 40, 1], ArenaWait: ['wait', 3, 120], ArenaShield: ['shield', 0, 10],
  ArenaThick: ['body', 0.4, 1.5, 0], ArenaLong: ['body', 0.5, 3, 1],
  ArenaLose: ['lose', 0, 0.3], ArenaKeep: ['keep', 0, 1], ArenaDrop: ['drop', 0, 1], ArenaLeast: ['least', 0, 2], ArenaSlow: ['slow', 1, 50, 0], ArenaRot: ['rot', 5, 120],
};

/** Các số đang dùng, theo tên trong bảng chỉnh. */
export const current = () => Object.fromEntries(Object.entries(KNOBS).map(([name, [rule, , , at]]) => [name, at === undefined ? RULES[rule] : RULES[rule][at]]));

/** Dùng các số tác giả vừa chỉnh; tên lạ hay số hỏng thì bỏ qua. Trả về true nếu có gì đổi. */
export function adopt(numbers) {
  let changed = false;
  for (const [name, [rule, min, max, at]] of Object.entries(KNOBS)) {
    const value = numbers?.[name];
    if (typeof value !== 'number' || !Number.isFinite(value)) continue;
    const good = Math.min(max, Math.max(min, value)), [box, slot] = at === undefined ? [RULES, rule] : [RULES[rule], at];
    if (box[slot] === good) continue;
    box[slot] = good;
    changed = true;
  }
  return changed;
}

const RADIUS = 6.5, LENGTH = 360; // của con cỡ 1, khớp SetSize trong Snake.cs
const TAU = Math.PI * 2;

/** Mức trưởng thành 0..1 ứng với số giờ nuôi, và ngược lại; app trước bản 1.29.0 chỉ biết số này. */
export const maturity = hours => 1 - Math.exp(-Math.max(0, hours) / RULES.grow);
export const raised = grown => -RULES.grow * Math.log(1 - Math.min(0.9999, Math.max(0, grown)));

/** Bề dày thân ở chỗ cách đầu t phần chiều dài, so với chỗ dày nhất. Khớp SlimAt trong Snake.cs. */
const slim = t => t < 0.32 ? 0.72 + 0.28 * Math.sin(t / 0.32 * Math.PI / 2) : t < 0.5 ? 1 : 1 - 0.88 * ((t - 0.5) / 0.5) ** 1.4;

export class Field {
  constructor(random = Math.random) {
    this.random = random;
    this.snakes = new Map(); // id -> rắn, kể cả con đang chờ hồi sinh
    this.time = 0;
    this.tick = 0;
    this.radius = RULES.room[0];
    this.food = new Map();  // số của hạt -> {id, x, y, worth, color, till}
    this.last = 0;          // số của hạt mới nhất
    this.fallen = [];       // hạt vừa rơi và hạt vừa bị ăn, Room lấy ra để báo cho mọi người
    this.eaten = [];
  }

  /**
   * reared là số giờ tự nuôi. past là {arena, fed, day}: đấu trường đã cho thêm (hay lấy bớt) mấy giờ, và hôm nay đã ăn mấy giờ hạt.
   */
  add(id, reared, past = {}) {
    const s = { id, base: reared, arena: past.arena ?? 0, fed: past.fed ?? 0, day: past.day ?? 0, score: 0, alive: false, back: 0, x: 0, y: 0, angle: 0, want: 0, boost: false, tired: false, power: 1, shield: 0, seen: 0, trail: [], far: 0, went: 0 };
    this.fit(s);
    this.snakes.set(id, s);
    return s;
  }

  hours(s) { return Math.max(0, s.base + s.arena); }

  /** Cỡ, bề dày và chiều dài theo số giờ đang có. */
  fit(s) {
    const [thick, long, slow, full] = RULES.body;
    s.size = RULES.sizes[0] + RULES.sizes[1] * Math.log(1 + this.hours(s) / RULES.grow);
    s.bulk = Math.min(s.size, full);
    s.r = RADIUS * thick * s.bulk ** slow;
    s.length = LENGTH * long * s.size;
  }

  /** Con s vừa chết: gầy đi, và để lại hạt dọc theo thân. */
  fall(s) {
    const has = this.hours(s), lost = Math.min(has * RULES.lose, Math.max(0, has - s.base * RULES.keep));
    const whole = Math.min(s.length, s.far), count = Math.max(8, Math.min(36, Math.round(whole / 14)));
    const worth = Math.max(RULES.least, lost * RULES.drop) / count, t = s.trail;
    for (let i = 0, k = t.length - 1; i < count; i++) {
      const at = s.far - whole * i / count;
      while (k > 0 && t[k].at > at) k--;
      const a = this.random() * TAU, d = Math.sqrt(this.random()) * s.r * 1.3;
      let x = t[k].x + Math.cos(a) * d, y = t[k].y + Math.sin(a) * d;
      const out = Math.hypot(x, y), edge = this.radius - 20;
      if (out > edge) { x *= edge / out; y *= edge / out; }
      const bit = { id: ++this.last, x: Math.round(x), y: Math.round(y), worth, till: this.time + RULES.rot, of: s.id };
      this.food.set(bit.id, bit);
      this.fallen.push(bit);
    }
    for (const id of this.food.keys()) { if (this.food.size <= RULES.heap) break; this.food.delete(id); } // hạt cũ nhất đi trước
    s.arena -= lost;
    s.lost = lost;
    this.fit(s);
  }

  /** Ăn những hạt mà miệng vừa quét qua. */
  graze(s) {
    const x = s.x + Math.cos(s.angle) * s.r, y = s.y + Math.sin(s.angle) * s.r, reach = s.r * 1.4 + 10;
    let ate = 0;
    for (const b of this.food.values()) {
      if (Math.abs(b.x - x) > reach || Math.abs(b.y - y) > reach || Math.hypot(b.x - x, b.y - y) > reach) continue;
      this.food.delete(b.id);
      this.eaten.push({ id: s.id, food: b.id });
      ate += b.worth;
    }
    if (ate > 0) this.feed(s, ate);
  }

  feed(s, hours) {
    const k = RULES.slow[0] + RULES.slow[1] * s.base;
    s.arena += k * Math.log((k + s.fed + hours) / (k + s.fed));
    s.fed += hours;
    this.fit(s);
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
    let want = RULES.room[0];
    for (const s of this.snakes.values()) want += RULES.room[1] + RULES.room[2] * s.length;
    want = Math.min(want, RULES.room[3]); // toạ độ gửi đi chỉ chứa được tới 8191
    this.radius += Math.max(-40 * h, Math.min(120 * h, want - this.radius)); // sân rộng ra nhanh, hẹp lại từ từ
    const live = [...this.snakes.values()].filter(s => s.alive);
    for (const s of live) this.move(s, h);

    const hits = new Map(); // ai đâm vào những ai
    const at = (a, b) => { if (!hits.has(a)) hits.set(a, []); hits.get(a).push(b); };
    const ghosts = new Set(live.filter(s => s.shield > 0)), stuck = new Set();
    for (const a of live) for (const b of live) {
      const touch = a === b ? 0 : this.touches(a, b);
      if (!touch) continue;
      if (ghosts.has(a) || ghosts.has(b)) { stuck.add(a).add(b); continue; }
      // Đâm vào khúc cổ mà a chưa kịp thấy: b lao vọt ra trước mặt a thì b chịu, còn ngang tốc độ thì vẫn là a đâm. Phải có một con chết, không thì hai con xuyên qua nhau.
      const rash = touch === 1 && this.unseen(b, a.late) > 1.3 * this.unseen(a, a.late), [dead, by] = rash ? [b, a] : [a, b];
      if (!hits.get(dead)?.includes(by)) at(dead, by);
    }
    // Hết giờ che chở mà còn đang chồng lên con khác thì chờ tách ra đã, không thì chết oan.
    for (const s of ghosts) if ((s.shield -= h) <= 0 && stuck.has(s) && this.time - s.born < RULES.shield + 6) s.shield = h / 2;

    // Hai con chạm đầu nhau thì chỉ một con chết, như slither.io: con sống không bị tính là đã đâm vào con kia.
    for (const [a, into] of hits) for (const b of [...into]) {
      const back = hits.get(b);
      if (!back?.includes(a)) continue;
      if (this.rams(a, b)) back.splice(back.indexOf(a), 1); // mỗi cặp chỉ xét một lần, vì lần sau không còn đủ hai chiều
      else into.splice(into.indexOf(b), 1);
    }

    const deaths = [];
    for (const [a, [by]] of hits) {
      if (!by) continue;
      deaths.push({ id: a.id, by: by.id });
      by.score++;
    }
    for (const { id } of deaths) {
      const s = this.snakes.get(id);
      Object.assign(s, { alive: false, back: this.time + RULES.wait, boost: false });
      this.fall(s);
    }
    if (this.food.size > 0) {
      for (const b of this.food.values()) if (b.till <= this.time) this.food.delete(b.id);
      for (const s of live) if (s.alive) this.graze(s);
    }
    return deaths;
  }

  move(s, h) {
    if (s.power <= 0) s.tired = true;
    else if (s.power >= RULES.again) s.tired = false;
    s.dashing = s.boost && !s.tired;
    s.power = Math.max(0, Math.min(1, s.power + (s.dashing ? -h / RULES.dashFor : h / RULES.rest)));
    const most = RULES.speed / (RULES.turn[0] + RULES.turn[1] * s.bulk) * h;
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
    const went = s.went = Math.hypot(s.x - x, s.y - y);
    if (went < 0.5) return;
    s.far += went;
    s.trail.push({ x: s.x, y: s.y, at: s.far, t: this.time });
    const keep = s.length + RULES.speed * RULES.dash * LATEST; // thừa ra một khúc, vì người khác còn thấy đuôi ở chỗ cũ
    let old = 0;
    while (old < s.trail.length - 2 && s.trail[old + 1].at < s.far - keep) old++;
    if (old > 8) s.trail.splice(0, old); // dọn từng mớ cho đỡ tốn
  }

  /** Hai con chạm đầu nhau thì a có phải con đâm không: con nào chĩa thẳng vào đầu con kia hơn là con đâm, con cắt ngang thì không. */
  rams(a, b) {
    // Xét chỗ đứng đầu nhịp, vì lao nhanh thì cuối nhịp hai đầu có thể đã vượt qua nhau.
    const was = s => [s.x - Math.cos(s.angle) * s.went, s.y - Math.sin(s.angle) * s.went], [ax, ay] = was(a), [bx, by] = was(b);
    const aims = Math.cos(a.angle) * (bx - ax) + Math.sin(a.angle) * (by - ay), aimed = Math.cos(b.angle) * (ax - bx) + Math.sin(b.angle) * (ay - by);
    return Math.abs(aims - aimed) > 1e-6 ? aims > aimed : this.random() < 0.5; // ngang nhau thì may rủi
  }

  /** Mõm của a có chạm thân b không, xét cả quãng vừa đi trong nhịp này: lao nhanh thì một nhịp dài hơn bề dày con bé. 0 là không, 1 là chạm chỗ a chưa thấy, 2 là chạm chỗ a đang thấy. */
  touches(a, b) {
    const steps = Math.max(1, Math.ceil(a.went / 7)); // thưa hơn bề dày con bé nhất thì hai con cùng lao cắt nhau có lúc lọt qua
    let most = 0;
    for (let i = 0; i < steps && most < 2; i++) most = Math.max(most, this.meets(a, b, a.went * i / steps));
    return most;
  }

  /** Trong late giây vừa rồi b đã bò thêm bao xa: khúc đó người đang thấy hình trễ late giây chưa thấy. */
  unseen(b, late) {
    const t = b.trail, then = this.time - late;
    let i = t.length - 1;
    if (!(late > 0)) return 0;
    while (i > 0 && t[i].t > then) i--;
    const p = t[i], q = t[i + 1];
    if (!q) return 0;
    return b.far - p.at - (q.at - p.at) * (p.t === undefined ? 0 : Math.max(0, (then - p.t) / (q.t - p.t)));
  }

  /**
   * Như trên, nhưng lúc mõm còn cách chỗ hiện giờ một quãng behind. Phân biệt chỗ của b mà a đang thấy trên màn hình với khúc cổ vừa bò tới:
   * hình của con đang lao trễ cả trăm đơn vị, không phân biệt thì a quay đầu né kịp rồi mà vẫn chết vì một cái thân chưa hiện ra.
   */
  meets(a, b, behind) {
    const nose = a.r * 0.62, ahead = a.r * 1.5 - behind, x = a.x + Math.cos(a.angle) * ahead, y = a.y + Math.sin(a.angle) * ahead;
    const reach = nose + b.r, hid = this.unseen(b, a.late);
    if (Math.hypot(x - b.x, y - b.y) > b.length + hid + reach) return 0;
    const t = b.trail, whole = Math.max(60, Math.min(b.length, b.far)); // vừa ra sân thì thân còn ngắn
    let felt = 0;
    for (let i = t.length - 1; i > 0; i--) {
      const p = t[i], q = t[i - 1], back = b.far - p.at;
      if (back > b.length + hid) break;
      if (Math.abs(p.x - x) > reach + 30 || Math.abs(p.y - y) > reach + 30) continue;
      const dx = q.x - p.x, dy = q.y - p.y, all = dx * dx + dy * dy, k = all > 0 ? Math.max(0, Math.min(1, ((x - p.x) * dx + (y - p.y) * dy) / all)) : 0;
      const from = back + Math.sqrt(all) * k; // chỗ chạm cách đầu b bao xa
      const thick = Math.max(slim(Math.min(1, back / whole)), from < hid ? 0 : slim(Math.min(1, Math.max(0, back - hid) / whole))); // dày theo chỗ thật hay chỗ đang thấy, bên nào dày hơn
      if (Math.hypot(p.x + dx * k - x, p.y + dy * k - y) >= nose + b.r * thick) continue;
      if (from >= hid) return 2;
      felt = 1;
    }
    return felt;
  }
}

/** Sân cùng người chơi. find(khoá) trả về {id, name, reared} của người đã tham gia bảng xếp hạng, không có thì null. */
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
    this.save = () => {};    // Arena thay bằng lệnh ghi xuống cơ sở dữ liệu: (mã người chơi, {arena, fed, day})
  }

  get day() { return Math.floor(this.now() / 86_400_000); }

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
    const turn = b[0] | b[1] << 8, dash = (b[2] & 1) === 1, late = b[2] >> 1;
    if (turn !== p.turn || dash !== p.dash) p.moved = now;
    p.turn = turn;
    p.dash = dash;
    p.snake.seen = b[3];
    p.snake.late = late ? Math.min(LATEST, late * 0.005) : LATE;
    p.heard = now;
    const s = p.snake;
    s.want = turn / 65536 * TAU;
    s.boost = dash;
  }

  async enter(link, text) {
    let hello;
    try { hello = text.length <= 400 ? JSON.parse(text) : null; } catch { hello = null; }
    if (hello?.t !== 'hello' || typeof hello.key !== 'string' || !/^[0-9a-f]{64}$/.test(hello.key)) return this.kick(link, 'broken');
    if (hello.v !== 4) return this.kick(link, 'version');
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
      if (!p.snake.alive) { p.snake.base = who.reared; this.field.fit(p.snake); } // có thể vừa nuôi thêm ở ngoài
    } else {
      let id = 1;
      while (this.field.snakes.has(id)) id++;
      p = { who: who.id, name: who.name, color, pattern, snake: this.field.add(id, who.reared, who) };
      p.kept = p.snake.arena;
      this.people.set(who.id, p);
    }
    const now = this.now();
    Object.assign(p, { line: link.line, link, heard: now, moved: now, told: null });
    p.snake.late = LATE;
    link.person = p;
    for (const q of this.people.values()) if (q !== p) this.tell(q, this.card(p, true));
    p.shown = p.snake.size;
    this.greet(p);
    if (!p.snake.alive && p.snake.back <= this.field.time) this.born(p);
  }

  /** Những luật mà máy người chơi cũng cần biết để đoán trước đường đi của rắn mình. */
  get rules() {
    const { rate, every, speed, dash, dashFor, rest, again, turn, wait, body } = RULES;
    return { rate, every, speed, dash, dashFor, rest, again, turn, wait, body };
  }

  /** Kể lại từ đầu cho một người: luật, ai đang ở đâu, hạt nào còn nằm đó. */
  greet(p) {
    this.tell(p, { t: 'hi', id: p.snake.id, tick: this.field.tick, radius: Math.round(this.field.radius), rules: this.rules });
    for (const q of this.people.values()) if (q !== p) this.tell(p, this.card(q, true));
    this.tell(p, this.card(p, true));
    this.tell(p, this.meal([...this.field.food.values()]));
    p.told = null;
    this.report(p);
    const s = p.snake;
    if (!s.alive && s.back > this.field.time) this.tell(p, { t: 'wait', for: +(s.back - this.field.time).toFixed(1) });
  }

  /** Đổi luật ngay giữa ván. Luật nào máy người chơi cũng dùng thì phải báo cho họ, không thì họ đoán sai đường đi. */
  retune(numbers) {
    const was = JSON.stringify(this.rules);
    if (!adopt(numbers)) return false;
    for (const s of this.field.snakes.values()) this.field.fit(s);
    if (JSON.stringify(this.rules) !== was) for (const p of this.people.values()) if (p.line) this.greet(p);
    return true;
  }

  /** Một người, kèm vệt thân nếu đang bò, để máy khác vẽ được ngay. */
  card(p, trail) {
    const s = p.snake, points = [];
    if (trail && s.alive) for (let i = s.trail.length - 1, last = Infinity; i >= 0 && s.far - s.trail[i].at <= s.length + 40; i--)
      if (last - s.trail[i].at > 16 || i === 0) { last = s.trail[i].at; points.push(Math.round(s.trail[i].x), Math.round(s.trail[i].y)); }
    return { t: 'in', id: s.id, name: p.name, size: +s.size.toFixed(3), color: p.color, pattern: p.pattern, score: s.score, alive: s.alive, trail: points };
  }

  /** Hạt trong sân: mỗi hạt sáu số là số của hạt, x, y, còn mấy giây, to cỡ nào (phần nghìn giờ), của con nào. */
  meal(bits) {
    return { t: 'food', bits: bits.flatMap(b => [b.id, b.x, b.y, +(b.till - this.field.time).toFixed(1), Math.round(b.worth * 1000), b.of]) };
  }

  /** Cho người chơi biết đấu trường đã cho hay lấy của rắn mình mấy giờ nuôi, để con ngoài desktop cũng đổi theo. */
  report(p) {
    const s = p.snake;
    if (p.told === s.arena) return;
    p.told = s.arena;
    this.tell(p, { t: 'me', arena: +s.arena.toFixed(5), grown: +this.field.hours(s).toFixed(3) });
  }

  /** Cỡ rắn đổi thấy được thì báo cho mọi người. */
  reveal(p, slack) {
    if (Math.abs(p.snake.size - p.shown) <= slack) return;
    p.shown = p.snake.size;
    this.all({ t: 'size', id: p.snake.id, size: +p.snake.size.toFixed(3) });
  }

  keep(p) {
    if (p.kept === p.snake.arena) return;
    p.kept = p.snake.arena;
    this.save(p.who, { arena: p.snake.arena, fed: p.snake.fed, day: p.snake.day });
  }

  born(p) {
    const s = p.snake;
    this.reveal(p, 0);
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
    this.keep(p);
  }

  kick(link, why) {
    if (link.gone) return;
    try { link.line.send(JSON.stringify({ t: 'bye', why })); link.line.close(1000, why); } catch { /* đường truyền đã đứt */ }
    this.lost(link);
  }

  forget(p) {
    this.keep(p);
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
    if (due - this.done > RULES.rate / 2) this.done = due - RULES.rate / 2;
    while (this.done < due) { this.done++; this.beat(); }
  }

  beat() {
    const now = this.now(), field = this.field;
    const day = this.day;
    for (const s of field.snakes.values()) if (s.day !== day) { s.day = day; s.fed = 0; }
    const deaths = field.step();
    for (const { id, by } of deaths) this.all({ t: 'die', id, by, score: by === null ? 0 : field.snakes.get(by).score });
    if (field.fallen.length > 0) this.all(this.meal(field.fallen));
    field.fallen = [];
    if (deaths.length > 0) for (const p of this.people.values()) if (deaths.some(d => d.id === p.snake.id)) { this.report(p); this.keep(p); }
    if (field.tick % RULES.every === 0) {
      this.all(this.snapshot());
      if (field.eaten.length > 0) this.all({ t: 'eat', bits: field.eaten.flatMap(e => [e.id, e.food]) });
      field.eaten = [];
    }
    if (field.tick % (RULES.rate / 5) !== 0) return;
    const store = field.tick % (60 * RULES.rate) === 0;
    for (const p of this.people.values()) {
      if (p.snake.alive) this.reveal(p, 0.01);
      this.report(p);
      if (store) this.keep(p);
    }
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

  /** Nhịp (4 byte), bán kính sân (2), số con (1), rồi mỗi con 12 byte: số của con rắn, x và y nhân 4, hướng, cờ (1 lao, 2 được che chở), sức, lần gửi mới nhất đã nhận được, hướng đang muốn quẹo tới (để máy khác tính trước đường đi). */
  snapshot() {
    const live = [...this.field.snakes.values()].filter(s => s.alive), bytes = new Uint8Array(7 + live.length * 12), view = new DataView(bytes.buffer);
    view.setUint32(0, this.field.tick, true);
    view.setUint16(4, Math.round(this.field.radius), true);
    bytes[6] = live.length;
    live.forEach((s, i) => {
      const at = 7 + i * 12;
      bytes[at] = s.id;
      view.setInt16(at + 1, Math.round(s.x * 4), true);
      view.setInt16(at + 3, Math.round(s.y * 4), true);
      view.setUint16(at + 5, Math.round((s.angle / TAU % 1 + 1) % 1 * 65536) & 65535, true);
      bytes[at + 7] = (s.dashing ? 1 : 0) | (s.shield > 0 ? 2 : 0);
      bytes[at + 8] = Math.round(s.power * 255);
      bytes[at + 9] = s.seen;
      view.setUint16(at + 10, Math.round((s.want / TAU % 1 + 1) % 1 * 65536) & 65535, true);
    });
    return bytes;
  }

  /** Mời mọi người ra, chẳng hạn vì sắp hết lượt miễn phí trong ngày. */
  shut(why) {
    for (const link of [...this.guests]) this.kick(link, why);
    for (const p of [...this.people.values()]) if (p.line) this.kick(p.link, why);
  }
}
