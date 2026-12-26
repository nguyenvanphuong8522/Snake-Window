-- Mỗi người chơi một dòng. id là mã băm của khoá riêng, nên lộ bảng này cũng không ai mạo danh được.
CREATE TABLE IF NOT EXISTS players (
  id     TEXT PRIMARY KEY,
  name   TEXT NOT NULL,
  hours  REAL NOT NULL,     -- số giờ nuôi được máy chủ công nhận
  meals  INTEGER NOT NULL,
  size   REAL NOT NULL,     -- lớn được bao nhiêu, 0..1
  joined INTEGER NOT NULL,  -- giây, theo đồng hồ của máy chủ
  seen   INTEGER NOT NULL
) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS players_by_hours ON players (hours DESC);

-- Tài khoản: mỗi người một dòng. Mật khẩu và thẻ đăng nhập chỉ được giữ dưới dạng mã băm, không đọc ngược lại được.
CREATE TABLE IF NOT EXISTS accounts (
  user   TEXT PRIMARY KEY,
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
