-- Chạy đúng một lần trên cơ sở dữ liệu lập trước bản 1.29.0, ngay trước khi đưa worker.js mới lên. Chỉ thêm cột và chỉ mục; cột size giữ nguyên.
ALTER TABLE players ADD COLUMN reared REAL NOT NULL DEFAULT 0;
UPDATE players SET reared = min(hours + meals * 0.3, -100.0 * ln(max(0.0001, 1 - size)));
CREATE INDEX IF NOT EXISTS players_by_hours ON players (max(0, reared + arena));
