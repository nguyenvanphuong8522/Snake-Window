-- Chạy đúng một lần trên cơ sở dữ liệu lập trước bản 1.27.0, trước khi đưa worker.js mới lên. Chỉ thêm cột và chỉ mục, không đụng dữ liệu đang có.
ALTER TABLE players ADD COLUMN owner TEXT;
CREATE INDEX IF NOT EXISTS players_by_length ON players (min(1, (1 - size) * exp(-arena / 100.0)));
CREATE INDEX IF NOT EXISTS players_by_owner ON players (owner);
