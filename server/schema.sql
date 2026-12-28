-- Mỗi người chơi một dòng. id là mã băm của khoá riêng, nên lộ bảng này cũng không ai mạo danh được.
CREATE TABLE IF NOT EXISTS players (
  id     TEXT PRIMARY KEY,
  name   TEXT NOT NULL,
  hours  REAL NOT NULL,     -- số giờ nuôi được máy chủ công nhận
  meals  INTEGER NOT NULL,
  size   REAL NOT NULL,     -- mức trưởng thành, 0..1; chỉ còn để máy chủ bản cũ đọc được
  reared REAL NOT NULL DEFAULT 0,    -- lớn bằng nuôi mấy giờ, tính cả các bữa ăn, chưa kể đấu trường
  joined INTEGER NOT NULL,  -- giây, theo đồng hồ của máy chủ
  seen   INTEGER NOT NULL,
  arena  REAL NOT NULL DEFAULT 0,    -- đấu trường đã cho thêm (hay lấy bớt, số âm) mấy giờ nuôi
  fed    REAL NOT NULL DEFAULT 0,    -- hôm nay đã ăn mấy giờ hạt, và hôm nay là ngày nào
  day    INTEGER NOT NULL DEFAULT 0,
  owner  TEXT               -- mã băm của tên tài khoản; null là gửi từ hồi chưa bắt đăng nhập
) WITHOUT ROWID;
-- Xếp theo chiều dài; biểu thức này phải y như GROWN trong worker.js.
CREATE INDEX IF NOT EXISTS players_by_hours ON players (max(0, reared + arena));
CREATE INDEX IF NOT EXISTS players_by_owner ON players (owner);

-- Tài khoản: mỗi người một dòng. Mật khẩu và thẻ đăng nhập chỉ được giữ dưới dạng mã băm, không đọc ngược lại được.
CREATE TABLE IF NOT EXISTS accounts (
  user   TEXT PRIMARY KEY,  -- email; tài khoản lập ở bản 1.17.0 thì là tên đăng nhập
  salt   TEXT NOT NULL,
  pass   TEXT NOT NULL,
  token  TEXT,              -- máy đang đăng nhập; chỉ một máy, máy vào sau thay máy trước
  save   TEXT NOT NULL,     -- con rắn, dạng JSON
  hours  REAL NOT NULL,     -- tuổi và số bữa lúc con rắn được đưa lên, để biết từ đó nó lớn thêm được tối đa bao nhiêu
  meals  INTEGER NOT NULL,
  since  INTEGER NOT NULL,  -- giây, lúc con rắn được đưa lên
  seen   INTEGER NOT NULL,
  tries  INTEGER NOT NULL DEFAULT 0, -- số lần gõ sai liên tiếp, và lần thử gần nhất
  tried  INTEGER NOT NULL DEFAULT 0
) WITHOUT ROWID;

-- Mã 6 số gửi qua thư để xác nhận email khi đăng ký, hoặc để đặt mật khẩu mới. Mỗi người có nhiều nhất một mã, chỉ giữ bản băm.
CREATE TABLE IF NOT EXISTS codes (
  user  TEXT PRIMARY KEY,
  what  TEXT NOT NULL,     -- new hoặc reset
  code  TEXT,              -- null là đã dùng
  sent  INTEGER NOT NULL,
  tries INTEGER NOT NULL
) WITHOUT ROWID;

-- Đếm số thư đã gửi trong ngày: theo địa chỉ nhận và địa chỉ mạng (đều chỉ giữ bản băm, qua ngày là xoá), và tổng cộng.
CREATE TABLE IF NOT EXISTS mails (
  who   TEXT PRIMARY KEY,
  day   INTEGER NOT NULL,
  count INTEGER NOT NULL,
  last  INTEGER NOT NULL
) WITHOUT ROWID;
