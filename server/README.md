# Máy chủ xếp hạng và tài khoản

| File | Để làm gì |
|---|---|
| `worker.js` | Máy chủ, chạy trên Cloudflare Workers |
| `schema.sql` | Bảng dữ liệu trong D1 |
| `wrangler.toml` | Cấu hình khi đưa lên mạng |
| `local.mjs` | Chạy thử trên máy, không cần tài khoản |
| `test.mjs` | Bài thử tự động |

## Chạy thử trên máy (cần Node 24)

    node server/local.mjs
    dotnet run -c Tune

Bản Tune luôn gọi tới `http://localhost:8787`, không bao giờ gửi số thử lên bảng thật. Chạy bài thử: `node --test server/test.mjs`.

## Trên mạng

Đang chạy ở https://ran.nvphuong.io.vn (`GET /top` để xem bảng). Sửa `worker.js` xong thì chạy trong thư mục `server`:

    npx wrangler deploy

Nếu `schema.sql` có bảng mới thì chạy lệnh này trước (chỉ thêm bảng còn thiếu, không đụng dữ liệu đang có):

    npx wrangler d1 execute nuoi-ran --remote --file=./schema.sql

Dựng lại từ đầu ở tài khoản khác: `npx wrangler login`, `npx wrangler d1 create nuoi-ran` rồi dán `database_id` vào
`wrangler.toml`, `npx wrangler d1 execute nuoi-ran --remote --file=./schema.sql`, sửa `routes` thành tên miền của mình,
`npx wrangler deploy`, cuối cùng điền địa chỉ vào `RankServer` trong `src/Config.cs` và build lại bộ cài.

## Xoá một cái tên không hợp

    npx wrangler d1 execute nuoi-ran --remote --command "DELETE FROM players WHERE name = 'Tên cần xoá'"

Người đó vẫn vào lại được bằng tên khác.

## Luật tính điểm

Số giờ được công nhận không quá 24 giờ cộng thời gian thật từ lúc tham gia. Nếu đổi `GrowHours` hay `MealHours` trong
`src/Config.cs` thì sửa `GROW_HOURS`, `BEST_MEAL` ở đầu `worker.js` cho khớp.

## Tài khoản

- Mật khẩu được băm chậm ngay trên máy người chơi, máy chủ băm thêm lần nữa rồi mới cất. Không ai đọc lại được, kể cả chủ máy chủ.
- Mỗi tài khoản chỉ có một máy đang đăng nhập; máy vào sau thay máy trước, để một con rắn không lớn ở hai nơi.
- Gõ sai 10 lần liền thì tài khoản bị khoá đăng nhập 10 phút; máy đang đăng nhập vẫn lưu bình thường.
- Không có cách lấy lại mật khẩu. Máy nào còn đăng nhập thì đổi được mật khẩu mới.
- Cột `save` có cả khoá xếp hạng của người chơi, để sang máy khác vẫn giữ chỗ trên bảng.

Xoá một tài khoản khi người chơi yêu cầu:

    npx wrangler d1 execute nuoi-ran --remote --command "DELETE FROM accounts WHERE user = 'ten_dang_nhap'"
