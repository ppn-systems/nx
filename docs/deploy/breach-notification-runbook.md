# Quy trình xử lý sự cố và thông báo vi phạm dữ liệu cá nhân

> **Không phải tư vấn pháp lý; cần luật sư/DPO xác nhận trước khi dùng.**
> Cơ sở tham chiếu: Luật Bảo vệ dữ liệu cá nhân 91/2025 và Nghị định 356/2025. Mọi chi tiết pháp lý (thời hạn, đầu mối, hình thức, biểu mẫu) đều **cần xác minh** với văn bản hiện hành trước khi áp dụng.

Tài liệu này là quy trình vận hành cho đội kỹ thuật. Nx đóng vai trò **bên xử lý** (processor); tổ chức khách hàng là **bên kiểm soát** (controller). Với self-host, tổ chức tự đảm nhiệm cả hai vai trò.

## Mục tiêu thời gian

| Mốc | Mục tiêu | Ghi chú |
|:--|:--|:--|
| Bên xử lý báo bên kiểm soát | **24 giờ** kể từ khi phát hiện | Mục tiêu nội bộ để bên kiểm soát kịp hạn 72 giờ (cần xác minh điều khoản hợp đồng). |
| Bên kiểm soát báo cơ quan có thẩm quyền (Bộ Công an, A05) | **72 giờ** kể từ khi phát hiện | Cần xác minh hình thức và kênh gửi. |
| Thông báo chủ thể dữ liệu | Khi có nguy cơ gây hại đáng kể | Cần xác minh điều kiện bắt buộc. |

## 1. Định nghĩa và mức độ nghiêm trọng

Sự cố là mọi trường hợp dữ liệu cá nhân bị truy cập, tiết lộ, thay đổi, mất hoặc phá hủy ngoài ý muốn hoặc trái phép. **Người chịu trách nhiệm: trưởng nhóm vận hành (on-call).**

| Mức | Ví dụ | Hành động |
|:--|:--|:--|
| Cao | Khóa máy chủ, mật khẩu cơ sở dữ liệu hoặc token kênh bị lộ; truy cập trái phép vào dữ liệu nhiều thành viên | Kích hoạt toàn bộ quy trình, báo bên kiểm soát ngay |
| Trung bình | Một tài khoản bị chiếm; một phiên bị tái sử dụng token | Cô lập tài khoản, đánh giá phạm vi theo mục 4 |
| Thấp | Nhiều lần đăng nhập sai bị tự động tạm khóa, không có đăng nhập thành công sau đó | Ghi nhận, theo dõi |

## 2. Giờ đầu tiên

**Người chịu trách nhiệm: trưởng nhóm vận hành. Mục tiêu: trong 1 giờ.**

1. Phát hiện: từ cảnh báo, báo cáo của quản trị viên tổ chức hoặc nhật ký hoạt động (mục 4).
2. Mở hồ sơ sự cố (ghi giờ theo UTC, định dạng YYYY-MM-DDThh:mm): mã sự cố, thời điểm phát hiện, người phát hiện, tổ chức bị ảnh hưởng.
3. Giữ bằng chứng trước khi sửa: xuất ảnh chụp nhật ký hoạt động của portal, không xóa log container, không ghi đè bản sao lưu liên quan (xem `restore.md`).
4. Chỉ định người trực và người ghi chép; ghi tên vào hồ sơ sự cố (không dán thông tin cá nhân vào kênh chung).

## 3. Ngăn chặn

**Người chịu trách nhiệm: trưởng nhóm vận hành cùng quản trị viên tổ chức.** Chỉ dùng các thao tác đang có:

| Việc cần làm | Cách làm | Tài liệu |
|:--|:--|:--|
| Thu hồi phiên đăng nhập của một thành viên hoặc thiết bị | Portal quản trị, trang `/sessions` | `admin-portal.md` |
| Vô hiệu hóa một tài khoản thành viên | Portal quản trị, trang thành viên (vô hiệu hóa) | `admin-portal.md` |
| Đặt lại mật khẩu thành viên | Portal quản trị, đặt lại mật khẩu (bắt buộc đổi ở lần đăng nhập kế tiếp) | `admin-portal.md` |
| Xoay vòng khóa và bí mật bị nghi lộ | Cập nhật Secret theo danh sách và triển khai lại | `secrets-and-variables.md`, `README.md` |
| Khôi phục dữ liệu từ bản sao lưu | Quy trình khôi phục vào máy mới | `restore.md` |

Ghi chú: hiện chưa có lệnh hoặc màn hình tạm ngưng toàn bộ một tổ chức; nếu cần, phải xử lý bằng thao tác hạ tầng (cần xác minh với đội vận hành). Không liệt kê thao tác nào khác ngoài bảng trên.

## 4. Xác định phạm vi theo từng tổ chức

**Người chịu trách nhiệm: quản trị viên tổ chức có quyền xem nhật ký tuân thủ, phối hợp với vận hành. Mục tiêu: trong 4 giờ đầu.**

Mọi dòng nhật ký đều gắn với một tổ chức, nên phạm vi được xác định riêng cho từng tổ chức. Trong portal quản trị, mở trang **Nhật ký hoạt động** (`/audit`) và lọc theo:

- hành động **Đăng nhập thất bại** và **Tạm khóa đăng nhập (quá nhiều lần thử)**: dấu hiệu dò mật khẩu;
- hành động **Đăng nhập thành công** sau một chuỗi thất bại: dấu hiệu bị chiếm tài khoản;
- hành động **Phiên bị thu hồi** và **Phát hiện tái sử dụng token**: dấu hiệu token bị lộ;
- hành động **Cập nhật vai trò**, **Cập nhật vai trò thành viên**, **Đặt lại mật khẩu**: thay đổi quyền bất thường;
- người thực hiện, thành viên bị tác động và khoảng thời gian.

Giới hạn cần nêu rõ trong hồ sơ:

- Nhật ký chỉ chứa mã định danh, không chứa địa chỉ IP, thiết bị, e-mail hay mật khẩu; một lần đăng nhập thất bại với địa chỉ không tồn tại có thể không gắn với thành viên nào.
- Đăng nhập thất bại với tên tổ chức không tồn tại không được ghi.
- Thời gian lưu giữ các dòng nhật ký theo chính sách lưu giữ của hệ thống (xem `restore.md`).

## 5. Đánh giá

**Người chịu trách nhiệm: DPO hoặc quản trị viên tổ chức. Mục tiêu: trước mốc 24 giờ.**

- Có dữ liệu cá nhân bị ảnh hưởng không? Của ai (thành viên, khách hàng của tổ chức)?
- Loại dữ liệu nào (tài khoản, tin nhắn, tệp, thông tin liên hệ khách hàng)?
- Ước lượng số chủ thể dữ liệu và mức độ gây hại có thể xảy ra.
- Dữ liệu có được mã hóa hay không; khóa có bị lộ không.

## 6. Thông báo

**Người chịu trách nhiệm: DPO của bên kiểm soát (bên xử lý chỉ báo bên kiểm soát).**

1. Bên xử lý báo bên kiểm soát trong vòng **24 giờ** (mục tiêu).
2. Bên kiểm soát báo cơ quan có thẩm quyền (Bộ Công an, A05) trong vòng **72 giờ** kể từ khi phát hiện (cần xác minh biểu mẫu và kênh).
3. Thông báo chủ thể dữ liệu khi cần (cần xác minh điều kiện).

Mẫu thông báo (chỉ điền các trường giữ chỗ, không dán dữ liệu thật vào tài liệu này):

```text
Mã sự cố: <INCIDENT-ID>
Thời điểm phát hiện (UTC): <YYYY-MM-DDThh:mm>
Bản chất sự cố: <mô tả ngắn>
Loại dữ liệu và số lượng chủ thể ước tính: <loại> / <số lượng>
Hậu quả có thể xảy ra: <mô tả>
Biện pháp đã thực hiện: <danh sách>
Đầu mối liên hệ: <tên vai trò> / <kênh liên hệ>
```

## 7. Bảng đầu mối theo từng tổ chức (khung)

| Tổ chức | Vai trò | Đầu mối (điền khi triển khai) | Kênh liên hệ ưu tiên |
|:--|:--|:--|:--|
| <ORGANIZATION-SLUG> | DPO hoặc quản trị viên | <điền> | <điền> |
| <ORGANIZATION-SLUG> | Người đại diện bên kiểm soát | <điền> | <điền> |
| Nx | Trưởng nhóm vận hành (on-call) | <điền> | <điền> |

Không ghi tên, địa chỉ thư điện tử hay số điện thoại thật vào tệp này; lưu bản điền đầy đủ ở nơi có kiểm soát truy cập.

## 8. Rà soát sau sự cố và lưu hồ sơ

**Người chịu trách nhiệm: trưởng nhóm vận hành. Mục tiêu: trong 5 ngày làm việc sau khi đóng sự cố.**

- Họp rà soát: nguyên nhân gốc, điều đã hiệu quả, điều cần sửa.
- Mở issue cho từng hành động khắc phục; gắn nhãn phù hợp.
- Lưu hồ sơ sự cố, các thông báo đã gửi và bằng chứng theo thời hạn lưu giữ của tổ chức (cần xác minh).

## 9. Diễn tập

Diễn tập bàn giấy (tabletop) **hằng quý**, cùng nhịp với diễn tập khôi phục trong `restore.md`: chọn một kịch bản (ví dụ lộ token kênh, chiếm tài khoản quản trị), đi hết các bước 2 đến 6 và đo thời gian đạt mốc 24 giờ và 72 giờ. Ghi kết quả (ngày, người tham gia, thời lượng, điểm cần sửa) vào issue. Diễn tập thất bại là sự cố cần sửa trước bản phát hành kế tiếp.
