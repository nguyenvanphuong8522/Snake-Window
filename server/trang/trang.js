// Con rắn của trò chơi bò quanh khung giới thiệu. Hình là con rắn duỗi thẳng do chính trò chơi vẽ (hinh/ran-*.png, dòng trên ngậm miệng, dòng dưới thè lưỡi);
// ở đây cắt nó thành từng lát mỏng rồi đặt dọc theo đường bò.
const desk = document.querySelector('.desk'), box = desk.querySelector('.window'), prey = desk.querySelector('.prey'), canvas = desk.querySelector('.snake');
const g = canvas.getContext('2d'), button = desk.querySelector('.go'), calm = matchMedia('(prefers-reduced-motion: reduce)');
const TALL = 84, BELLY = 80, FACE = 1280; // trong hình: cao một dòng, bụng ở hàng nào, mũi ở cột nào
let moving = !calm.matches, way = [], total = 0, k = 0.5, head = 0, last = 0, seen = true, running = false, picture = null, top = 0;

/** Đường bò: thanh tác vụ, leo cạnh trái cửa sổ, qua nóc, xuống cạnh phải, rồi đi tiếp. Cứ một điểm ảnh ghi một chỗ kèm hướng đi. */
function lay() {
  const w = desk.clientWidth, h = desk.clientHeight, r = box.getBoundingClientRect(), d = desk.getBoundingClientRect(), ratio = Math.min(devicePixelRatio || 1, 2);
  (canvas.width = Math.round(w * ratio), canvas.height = Math.round(h * ratio));
  g.ratio = ratio;
  k = w < 760 ? 0.33 : 0.5;
  const floor = h - parseFloat(getComputedStyle(desk).paddingBottom), left = r.left - d.left, right = r.right - d.left, roof = r.top - d.top, long = FACE * k + 40, inner = 64 * k, outer = 14;
  way = [];
  let x = -long, y = floor, a = 0;
  const go = far => { for (let i = 0; i < far; i++) { way.push([x, y, a]); x += Math.cos(a); y += Math.sin(a); } };
  const turn = (by, radius) => { const n = Math.round(Math.abs(by) * radius); for (let i = 0; i < n; i++) { way.push([x, y, a]); a += by / n; x += Math.cos(a); y += Math.sin(a); } };
  const Q = Math.PI / 2;
  go(left - inner + long); turn(-Q, inner);
  go(y - roof - outer); turn(Q, outer);
  top = way.length;
  go(right - outer - x); turn(Q, outer);
  go(floor - inner - y); turn(-Q, inner);
  go(w - x + long);
  total = way.length;
}

function draw(time) {
  const ratio = g.ratio, row = (time / 1000) % 4 < 0.5 ? TALL : 0; // cứ bốn giây thè lưỡi một lần
  g.setTransform(1, 0, 0, 1, 0, 0);
  g.clearRect(0, 0, canvas.width, canvas.height);
  if (!picture?.complete || !picture.naturalWidth) return;
  for (let sx = 0, step; sx < picture.naturalWidth; sx += step) {
    const here = Math.round(head - (FACE - sx) * k), at = way[here], bent = way[here + 3]?.[2] !== at?.[2] || way[here - 1]?.[2] !== at?.[2];
    step = (bent ? 1 : 3) / k; // chỗ gập thì cắt thật mỏng và vẽ lấn sang lát sau, cho lưng khỏi hở và khỏi răng cưa
    if (!at || at[0] < -20 || at[0] > desk.clientWidth + 20) continue;
    const c = Math.cos(at[2]) * ratio, s = Math.sin(at[2]) * ratio, wide = Math.min(bent ? step * 3.4 : step, picture.naturalWidth - sx);
    g.setTransform(c, s, -s, c, at[0] * ratio, at[1] * ratio);
    g.drawImage(picture, sx, row, wide, TALL, 0, -BELLY * k, wide * k + 0.7, TALL * k);
  }
}

function frame(now) {
  if (!seen || !moving) { running = false; return; }
  head += Math.min(now - last, 50) * 0.085;
  last = now;
  if (head > total) head = 0;
  const nose = way[Math.floor(head)];
  prey.classList.toggle('eaten', head > top && nose?.[0] > prey.offsetLeft - 6); // vòng sau thì icon lại hiện, như trong trò chơi
  draw(now);
  requestAnimationFrame(frame);
}

function start() {
  if (!moving) { draw(1000); return; }
  if (running || !seen) return;
  running = true;
  last = performance.now();
  requestAnimationFrame(frame);
}

function wear(kind) {
  const next = new Image();
  next.src = `/hinh/ran-${kind}.png`;
  next.onload = () => { picture = next; start(); };
  document.querySelector('.model').style.backgroundImage = `url(/hinh/ran-${kind}.png)`;
  for (const b of document.querySelectorAll('.choices button')) b.setAttribute('aria-pressed', b.value === kind);
}

for (const b of document.querySelectorAll('.choices button')) b.addEventListener('click', () => wear(b.value));
lay();
head = top + box.offsetWidth * 0.62; // mở trang ra là thấy ngay con rắn trên nóc cửa sổ
new ResizeObserver(() => { const part = head / total; lay(); head = part * total; if (!moving) start(); }).observe(desk);
new IntersectionObserver(([e]) => { seen = e.isIntersecting; start(); }).observe(desk); // cuộn qua rồi thì thôi vẽ
function go(on) { moving = on; button.textContent = on ? button.dataset.stop : button.dataset.go; start(); }
button.addEventListener('click', () => go(!moving)); // máy tắt hiệu ứng chuyển động thì rắn nằm yên, ai muốn xem thì bấm
calm.addEventListener('change', () => go(!calm.matches));
go(moving);
wear('diamond');
