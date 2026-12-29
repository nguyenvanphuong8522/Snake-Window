// Trang quyền riêng tư, Microsoft Store bắt buộc phải có. Đổi những gì máy chủ lưu (schema.sql) thì phải sửa cả trang này.
const safe = s => String(s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);

/** contact là email nhận yêu cầu, đặt bằng: npx wrangler secret put CONTACT. */
export const privacy = (contact, english) => english ? inEnglish(contact) : `<!doctype html>
<html lang="vi"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Quyền riêng tư - Iconda (Nuôi rắn)</title>
<style>body{font:17px/1.6 "Segoe UI",system-ui,sans-serif;max-width:680px;margin:40px auto;padding:0 20px;color:#26302a;background:#fbfaf5}h1{font-size:28px}h2{font-size:20px;margin-top:32px}a{color:#2c6e49}</style></head><body>
<h1>Quyền riêng tư của Iconda (Nuôi rắn)</h1>
<p>Cập nhật ngày 29/12/2026. <a href="/privacy">English</a></p>
<h2>Không đăng nhập thì sao?</h2>
<p>Con rắn chỉ nằm trên máy bạn. Game chỉ tải vài con số cân bằng trò chơi từ GitHub, và hỏi máy chủ của game bảng xếp hạng cùng số người trong đấu trường khi cần hiện. Bản không cài từ Microsoft Store còn hỏi GitHub xem có bản mới không. Không có quảng cáo hay công cụ theo dõi.</p>
<h2>Icon trên desktop</h2>
<p>Khi bạn cho rắn ăn icon, game chỉ tạm che icon đó. File không bị xoá, dời hay mở ra, và tên file không được gửi đi đâu.</p>
<h2>Khi bạn tạo tài khoản, máy chủ lưu</h2>
<ul><li>Email của bạn, để đăng nhập và gửi mã xác nhận.</li><li>Mật khẩu và thẻ đăng nhập dưới dạng mã băm. Máy chủ không bao giờ thấy mật khẩu thật.</li><li>Con rắn: tên, màu, vân, số giờ nuôi, số bữa ăn, kết quả đấu trường.</li><li>Thời điểm tham gia và lần dùng gần nhất.</li></ul>
<h2>Người khác thấy gì?</h2>
<p>Tên con rắn và số liệu của nó trên bảng xếp hạng; trong đấu trường thì thêm hình dáng và vị trí con rắn. Email không bao giờ được hiện ra.</p>
<h2>Địa chỉ mạng</h2>
<p>Địa chỉ mạng (IP) được dùng để chặn việc gọi máy chủ dồn dập. Khi bạn xin mã qua email, một mã băm của địa chỉ được giữ để đếm số thư trong ngày, và bị xoá khi máy chủ gửi thư vào ngày sau.</p>
<h2>Bên thứ ba</h2>
<p>Máy chủ và dữ liệu đặt tại Cloudflare. Thư chứa mã được gửi qua Resend. Các con số cân bằng trò chơi đặt trên GitHub. Dữ liệu không được bán hay dùng để quảng cáo.</p>
<h2>Xoá dữ liệu</h2>
<p>Dữ liệu tài khoản được giữ tới khi bạn yêu cầu xoá. Hãy gửi thư từ đúng email đã đăng ký tới <a href="mailto:${safe(contact)}">${safe(contact)}</a>. Mọi câu hỏi khác về quyền riêng tư cũng gửi về địa chỉ này.</p>
</body></html>`;


const inEnglish = contact => `<!doctype html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Privacy - Iconda</title>
<style>body{font:17px/1.6 "Segoe UI",system-ui,sans-serif;max-width:680px;margin:40px auto;padding:0 20px;color:#26302a;background:#fbfaf5}h1{font-size:28px}h2{font-size:20px;margin-top:32px}a{color:#2c6e49}</style></head><body>
<h1>Iconda privacy policy</h1>
<p>Updated December 29, 2026. <a href="/quyen-rieng-tu">Tiếng Việt</a></p>
<h2>If you don't sign in</h2>
<p>Your snake stays on your PC only. The game downloads a few game balance numbers from GitHub, and asks the game's server for the ranking and the number of arena players when it needs to show them. If you didn't install it from Microsoft Store, it also asks GitHub whether there is a new version. There are no ads and no tracking tools.</p>
<h2>Desktop icons</h2>
<p>When you feed an icon to the snake, the game only covers that icon for a while. The file is not deleted, moved or opened, and its name is not sent anywhere.</p>
<h2>If you create an account, the server stores</h2>
<ul><li>Your email, for signing in and sending confirmation codes.</li><li>Your password and sign-in token, as hashes. The server never sees your real password.</li><li>Your snake: name, color, pattern, hours raised, meals eaten and arena results.</li><li>When you joined and when you last used it.</li></ul>
<h2>What others can see</h2>
<p>Your snake's name and numbers on the ranking; in the arena, also its looks and position. Your email is never shown.</p>
<h2>Network address</h2>
<p>Your network (IP) address is used to stop floods of requests to the server. When you ask for an email code, a hash of the address is kept to count that day's emails, and is deleted when the server sends an email on a later day.</p>
<h2>Third parties</h2>
<p>The server and its data are hosted by Cloudflare. Emails with codes are sent through Resend. The game balance numbers are hosted on GitHub. Your data is not sold or used for advertising.</p>
<h2>Deleting your data</h2>
<p>Account data is kept until you ask us to delete it. Write from the email you signed up with to <a href="mailto:${safe(contact)}">${safe(contact)}</a>. Any other privacy questions can go to the same address.</p>
</body></html>`;
