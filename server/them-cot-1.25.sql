-- Chạy đúng một lần trên cơ sở dữ liệu lập trước bản 1.25.0, trước khi đưa worker.js mới lên. Chỉ thêm cột, không đụng dữ liệu đang có.
ALTER TABLE players ADD COLUMN arena REAL NOT NULL DEFAULT 0;
ALTER TABLE players ADD COLUMN fed REAL NOT NULL DEFAULT 0;
ALTER TABLE players ADD COLUMN day INTEGER NOT NULL DEFAULT 0;
