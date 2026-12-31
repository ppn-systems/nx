# App iPhone (iOS)

Workflow **iOS app** (`.github/workflows/ios.yml`) dựng app iPhone trên máy Mac của GitHub, mở nó trong máy iPhone giả lập (simulator) và chụp màn hình đầu tiên. Đây là workflow **duy nhất** cần máy Mac, và không việc gì khác chờ nó: CI, lần chạy hằng ngày và việc phát hành vẫn xong như thường khi máy Mac đang bận.

Nó tự chạy mỗi tuần một lần (03:23 sáng Chủ nhật, giờ Việt Nam) với thương hiệu `sto`, để app iOS không hỏng mà không ai biết.

## Chạy bằng tay

1. Mở trang repository → **Actions** → **iOS app** (cột bên trái).
2. Bấm **Run workflow**, chọn nhánh, gõ thương hiệu (`sto` mặc định, hoặc `nx`), bấm **Run workflow**. Nút này chỉ hiện khi file đã có trên `master`.
3. Job **Plan** chạy vài giây trên Linux. Gõ sai thương hiệu thì dừng ngay ở đây, không phải chờ máy Mac.
4. Job **Build and start in a simulator** chờ máy Mac, rồi chạy (khoảng 5–15 phút, giới hạn 45 phút).

**Khi phải chờ:** máy Mac của GitHub hay bận, job đứng ở trạng thái *Queued* có khi rất lâu. Bạn đóng trang được. Muốn bỏ thì bấm **Cancel workflow**: không hỏng gì cả. Chạy lại một lần mới trên cùng nhánh thì lần cũ tự bị hủy.

## Xem kết quả

Mở lần chạy → mục **Artifacts** ở cuối trang → tải `ios-simulator` (giữ 7 ngày). Trong đó có `first-screen-light.png` (máy giả lập ở chế độ sáng) và `first-screen-dark.png` (chế độ tối). App mặc định dùng giao diện tối, nên hai ảnh thường giống nhau. Ảnh là màn hình trước khi đăng nhập: app chỉ hỏi quyền gửi thông báo sau khi đã đăng nhập.

Lần chạy **đỏ** ở bước *Start it in a simulator* nghĩa là app không chạy được đủ 30 giây hoặc đã để lại báo cáo sập (crash report). Cuối log có phần cuối của báo cáo đó; artifact giữ cả file báo cáo, `device.log` và `failure.png`.

Workflow không đăng nhập vào server nào. Nó chỉ chứng minh app mở lên được.

## Chạy trên máy Mac của mình

Cần máy Mac chip Apple, Xcode 26.6 (đã tải simulator iOS) và .NET 10 SDK. Hai phiên bản Xcode và workload đi theo cặp, ghi ở đầu `ios.yml`: khi file đổi thì làm theo file.

```bash
sudo xcode-select -s /Applications/Xcode_26.6.app
sudo dotnet workload install ios --version 10.0.401
dotnet build app/Nx.iOS/Nx.iOS.csproj -c Release -p:RuntimeIdentifier=iossimulator-arm64 -p:MtouchLink=None -p:UseInterpreter=true -p:Brand=sto
bash scripts/ios.sh simulator artifacts/ios
```

Ảnh nằm trong `artifacts/ios/`. `bash scripts/ios.test.sh` kiểm tra chính script đó và chạy được cả trên máy không phải Mac.

## Chưa cài được lên iPhone thật

Bản dựng này **chỉ chạy trong simulator**: nó không được ký, nên không iPhone nào cài được. Vì vậy workflow không xuất file `.ipa` và không đưa gì về iOS lên trang Release.

Muốn đưa app tới iPhone thật (qua TestFlight) thì cần:

- tài khoản **Apple Developer Program** (99 USD mỗi năm);
- một **App ID** trùng với `BrandApplicationId` của thương hiệu (file `brands/<slug>/brand.props`), bật **Push Notifications**;
- một **distribution certificate** (chứng chỉ phân phối);
- một **provisioning profile loại App Store Connect** và một **API key của App Store Connect**;
- trả lời các câu hỏi của Apple về **mã hóa** (export compliance).

Khi đã có tài khoản, việc ký và gửi TestFlight là một thay đổi riêng.
