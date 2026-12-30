# Packages

## Cắt release

1. Mở bản Release draft, kiểm tra nội dung, **Publish release** (tag `vX.Y.Z`).
2. **Server images** (`images.yml`) build 6 image rồi deploy staging tự động; **Apps** (`packages.yml`) dựng hai app. Hai workflow không đợi nhau.
3. Kiểm tra staging, sau đó chạy tay `deploy.yml` cho production.

Ghi chú phát hành do release-drafter viết từ các pull request đã merge, theo `.github/release-drafter.yml`, tính từ bản đã publish có phiên bản cao nhất (kể cả prerelease). Bản draft được cập nhật mỗi lần `master` đổi; release mà một lần chạy tay tạo mới cũng dùng cấu hình đó.

## Build tay

Build tay không deploy. Mỗi phần một workflow, chạy riêng được; server và app phải cùng một phiên bản.

**Server images** (Actions → Server images → Run workflow):

| Ô | Mặc định | Ý nghĩa |
|:--|:--|:--|
| `version` | bắt buộc | `1.2.3` hoặc `v1.2.3`, cũng là phiên bản nhập khi chạy **Deploy** |
| `image` | `all` | Mọi image, hoặc chỉ một image |

Deploy cần đủ mọi image của phiên bản đó.

**Apps** (Actions → Apps → Run workflow):

| Ô | Mặc định | Ý nghĩa |
|:--|:--|:--|
| `version` | bắt buộc | `1.2.3` hoặc `v1.2.3` |
| `android`, `windows` | bật | App tương ứng |
| `prerelease` | bật | Bản thử. Bỏ tick để ra bản chính thức. Phiên bản có dấu `-` luôn là prerelease |
| `brand` | rỗng | Chỉ dựng app của một brand; rỗng là mọi brand |

Không chọn app nào thì lần chạy dừng ngay ở bước **Plan**.

- **Bản thử** (mặc định): release mang nhãn *Pre-release*, không thành **Latest**, app đã cài không tự cập nhật lên.
- **Bản chính thức**: bỏ tick `prerelease` (và phiên bản không có `-`). Release thành **Latest**, và app đã cài được mời cập nhật.
- **Đưa bản thử thành bản chính thức**: chạy lại **Apps** cùng phiên bản, bỏ tick `prerelease`. App được dựng lại từ commit đang chạy.

Prerelease hay không được quyết định một lần cho cả release và manifest cập nhật; release đã có sẵn được sửa cờ prerelease cho khớp.

Đưa app lên release:

- Mọi app được chọn phải dựng xong; một app hỏng thì không file nào được đưa lên.
- Chưa có Release `v<version>`: workflow tạo mới, ghi chú như bản draft.
- Có bản draft cùng tag: file được đưa lên rồi draft được publish, giữ nguyên ghi chú. Lần publish này không khởi động thêm lần chạy nào và không deploy.
- Đã publish: file cùng tên được thay bằng bản dựng từ commit đang chạy.
- `SHA256SUMS.txt` liệt kê digest của mọi file trên release.
- Manifest `<slug>-latest.json` trên release chính thức liệt kê mọi file app mà release của phiên bản đó đang có, nên dựng Android và Windows ở hai lần chạy vẫn đủ cả hai.
- Manifest chỉ được đưa lên sau khi job tải được các file mà không cần đăng nhập. App hỏi `releases/latest/download/<slug>-latest.json`, tức là manifest của bản **Latest**.
- Bản chính thức nên dựng đủ các thương hiệu đang dùng: thương hiệu nào không có trong bản Latest thì app của nó không thấy bản mới.
- Phiên bản đã là bản chính thức thì không chạy bản thử được nữa: lần chạy dừng ngay ở bước **Plan**. Dùng phiên bản mới, hoặc bỏ tick `prerelease` để dựng lại.
- Nếu một lần chạy cho phiên bản đã publish dừng giữa chừng, hãy chạy lại: cho đến lúc đó manifest vẫn ghi digest cũ.
- Hai lần chạy cùng một phiên bản không chạy song song. Trang của lần chạy có bản tóm tắt: phiên bản, commit và file.

## App Windows & Bộ cài đặt theo brand

Mỗi lần **Apps** chạy có app Windows, CI dựng song song cho tất cả brand (`nx` và mọi folder trong `brands/`):

- `<Brand>-<version>-windows-x64.msi`: MSI nhỏ, chỉ đặt `<Brand>-Install.exe` vào `%ProgramFiles%\<Brand> Setup` sau khi người dùng chấp nhận điều khoản tiếng Anh, rồi mở bộ cài đặt khi bấm Finish. MSI không có mục riêng trong Installed apps.
- `<Brand>-Install.exe`: cửa sổ cài đặt tiếng Việt và tiếng Anh, chọn phiên bản và lối tắt. App luôn nằm ở `%ProgramFiles%\<Brand>`, không chọn được thư mục khác. Cửa sổ chạy bằng quyền người dùng; chỉ tiến trình chép tệp xin quyền quản trị. Cài hay cập nhật không xong thì bản cũ được khôi phục; nếu khôi phục không đủ tệp, bộ cài báo thư mục giữ bản sao (`%ProgramFiles%\<Brand>.backup`) và lần cài sau khôi phục tiếp. Mỗi lúc chỉ một lượt cài hoặc gỡ chạy trên máy. Chưa có máy nào kiểm tra hộp xin quyền quản trị và SmartScreen.
- `<Brand>-<version>-windows-x64.zip`: gói mà bộ cài đặt và bản cập nhật trong app tải về, kèm `<Brand>-Install.exe`.
- Cài âm thầm từ dấu nhắc đã nâng quyền: `<Brand>-Install.exe --install --silent [--version <phiên bản>]` và `<Brand>-Install.exe --uninstall --silent`. `msiexec /qn` một mình chỉ đặt bộ cài đặt, không cài app; nếu máy còn MSI đầy đủ cũ thì MSI mới gỡ app đó, nên phải chạy tiếp lệnh cài âm thầm.
- Cài đè lên bản cài theo người dùng ở `%LocalAppData%\Programs\<Brand>` thì bản cũ được gỡ.
- Gỡ cài đặt giữ lại dữ liệu ở `%LocalAppData%\<Company>\<Product>`, trừ khi người dùng đánh dấu ô xóa dữ liệu.
- Khi release không phải prerelease, CI tự tạo manifest `<slug>-latest.json` và đưa lên chính release đó để client kiểm tra cập nhật không bị giới hạn rate limit của GitHub API.
- Để ký manifest bằng ECDSA P-256: chạy `python scripts/build-release-manifest.py --keygen`, lưu private key PEM vào secret `RELEASE_MANIFEST_SIGNING_KEY_PEM` và public key SPKI base64 vào `releasePublicKeySpkiBase64` trong `brands/<slug>/brand.json`.
- Để ký số Authenticode cho file Windows `.exe`: thêm cặp secret tùy chọn `WINDOWS_PFX_B64` (file `.pfx` dạng base64) và `WINDOWS_PFX_PASSWORD`.

### Windows 32-bit

Cả hai bản cần Windows 10 phiên bản 1607 (build 14393) trở lên.

**Chưa có file tải về cho Windows 32-bit.** Release chỉ có `<Brand>-<version>-windows-x86.zip` (khóa `win-x86` trong manifest), là gói mà bộ cài đặt x86 và bản cập nhật trong app x86 tải về. Bộ cài đặt x86 sẽ chỉ đến máy qua MSI (đặt trong thư mục chỉ quản trị viên ghi được), khi MSI đó có.

Không có bộ cài x86 rời vì .NET nạp `kernel32.dll` nằm cạnh bộ cài trước khi code của bộ cài chạy (issue #948): một file cùng tên trong thư mục Downloads sẽ chạy bên trong nó. **Không gửi riêng file `<Brand>-Install.exe` bản x86 cho ai**, kể cả file lấy từ zip hay từ máy đã cài. Giải nén zip x86 không phải là cách cài đặt.

Bộ cài x86 còn nạp thư viện được chỉ định trong biến môi trường (`CORECLR_PROFILER_PATH`, `DOTNET_GCPath`): một chương trình đang chạy bằng quyền người dùng có thể lợi dụng điều này để lấy quyền quản trị khi thành viên chấp nhận hộp xin quyền. Bản x64 không bị. Chủ sở hữu đã chấp nhận rủi ro này cho bản 32-bit ngày 30/12/2026 (issue #949), đến khi bản x86 dùng được Native AOT.

Bộ cài x86 chỉ xin quyền quản trị cho file nằm trong thư mục cài đặt hoặc thư mục của MSI; chạy từ nơi khác thì nó dùng bộ cài đã cài, và nếu chưa có thì không xin quyền mà bảo cài từ MSI.

App 32-bit cập nhật bằng bộ cài nằm cạnh nó hoặc trong thư mục của MSI; nếu không có, app báo không tìm thấy bộ cài và không tải bộ cài nào. Chương trình 32-bit chỉ nhận bản x86. Một máy chỉ cài một bản: trên Windows 64-bit, bộ cài của bản kia từ chối và yêu cầu gỡ bản đang cài. App nằm ở `Program Files (x86)\<Brand>`.

Bản x86 chạy trên CoreCLR (tự chứa, đã trim và ReadyToRun), không phải Native AOT, vì Native AOT cho x86 chưa an toàn (dotnet/runtime#138481). Bản x64 vẫn là Native AOT. .NET 10 hỗ trợ x86 trên Windows 11 và Windows 10 Enterprise/IoT 1607, 1809, 21H2; Windows 10 bản phổ thông 22H2 không được nêu tên.

**Build x86 lỗi thì cả đợt phát hành bị giữ lại**, kể cả bản x64 và APK.

`packages.yml` và CI dùng chung hai script, việc ký số nằm giữa: `scripts/publish-windows.ps1` (publish và kiểm tra các hàm Windows được gọi đều có ở build 14393) rồi `scripts/pack-windows.ps1` (chỉ đóng gói file đã đưa vào, không build lại; bộ cài x86 được để ở `for-msi/`, release không lấy). Chạy trên Windows:

```powershell
foreach ($arch in 'x64', 'x86') { ./scripts/publish-windows.ps1 -Arch $arch -Version 1.2.3 -OutDir out }
foreach ($arch in 'x64', 'x86') { ./scripts/pack-windows.ps1 -Arch $arch -Version 1.2.3 -OutDir out }
```

Kiểm tra báo một hàm mới hơn build 14393 hoặc không có trong dữ liệu Windows thì chỉ thêm vào `scripts/check-windows-imports.exceptions.txt` khi có lý do chắc chắn là app không gọi nó trên Windows cũ, và ghi lý do đó.

**Những điều không có kiểm tra nào chứng minh.** Runner của CI là Windows Server 64-bit không có hộp xin quyền quản trị: driver, không gian địa chỉ 2 GB, phông chữ, registry chỉ có một view của Windows 32-bit và những gì hộp xin quyền chuyển sang tiến trình mới đều chưa được thử. Kiểm tra hàm Windows không chứng minh app chạy trên 1607, cũng không thấy được những gì Skia và ANGLE tìm lúc chạy. **Trước khi công bố bản 32-bit (cùng với MSI của nó), một người phải thử trên máy Windows 10 32-bit thật**: chữ hiện ra, đăng nhập được, mở được ảnh, khởi động lại vẫn còn đăng nhập, và cài được một bản cập nhật.

## File APK cho Android

Mỗi lần **Apps** chạy có app Android, file `Nx-<version>-android.apk` được đưa lên trang Release `v<version>`:

- Muốn dựng lại thì **bắt đầu một lần chạy mới**, không bấm *Re-run* một lần chạy cũ: bản dựng lại mang số thứ tự cũ, điện thoại đã cập nhật sẽ từ chối.

Cần làm một lần:

1. **Settings → Environments → New environment**, tên `release`. Ở *Deployment branches and tags* chọn *Selected branches and tags*, thêm nhánh `master` và tag `v*`. Nhờ vậy một nhánh khác không đọc được khóa ký.
2. Trong environment đó, thêm các secret:

| Secret | Bắt buộc | Nội dung |
|:--|:--|:--|
| `ANDROID_KEYSTORE_B64` | Có; thiếu thì không có APK, các phần khác vẫn chạy | File khóa ký, dạng base64 |
| `ANDROID_KEYSTORE_PASSWORD` | Có | Mật khẩu của file khóa |
| `GOOGLE_SERVICES_JSON_B64` | Không; thiếu thì APK không nhận được thông báo đẩy | `google-services.json` từ Firebase, dạng base64 (xem `push-providers.md`) |

Tạo khóa ký ở **một thư mục ngoài bản clone của repo** (tên khóa phải là `nx`). `keytool` có trong thư mục `bin` của JDK:

```bash
keytool -genkeypair -keystore nx-release.keystore -alias nx -keyalg RSA -keysize 4096 -validity 10000 -dname "CN=Nx"
```

Đổi file thành base64, trên Linux hoặc macOS:

```bash
base64 < nx-release.keystore | tr -d '\n'
```

Trên Windows (PowerShell):

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes("$PWD/nx-release.keystore"))
```

**Cất file khóa và mật khẩu ở nơi an toàn, ngoài GitHub.** Mất khóa hoặc đổi khóa thì điện thoại từ chối bản cập nhật: mọi người phải gỡ app cũ, và mất dữ liệu trên máy.

APK chỉ dành cho điện thoại ARM 64-bit, Android 7 trở lên. Ai xem được trang Release thì tải được file.

### Kiểm tra trước khi phát hành

APK được trim và biên dịch sẵn (AOT) toàn bộ, theo cấu hình Release trong `app/Nx.Android/Nx.Android.csproj`, nên điện thoại không phải biên dịch khi mở app.

Song song với job ký, job **Android APK starts** dựng cùng app đó cho máy ảo x86_64 và chạy `scripts/android-emulator-check.sh`. Job này chạy một lần cho mỗi thương hiệu được phát hành (`brand`), mỗi lần dựng đúng thương hiệu đó. Job này không có secret nào. Nó chỉ đạt khi:

- màn hình đầu được vẽ ra, có đủ tiếng Việt và tiếng Anh;
- bấm vào ô tên máy chủ thì bàn phím mở, gõ được, và nối tới một tên không tồn tại thì báo lỗi mạng;
- app vẫn chạy sau khi ra nền rồi quay lại;
- log không có lỗi làm sập app, và app không ghi lỗi nào vào `faults.log`;
- Firebase khởi động (dùng một `google-services.json` giả), và APK có thư viện SQLite.

Riêng CI (`ci.yml`) còn chạy tiếp `scripts/android-emulator-signin.py` trên cùng máy ảo: đăng nhập vào một `Nx.Host` chạy từ mã nguồn với PostgreSQL dùng một lần, tạo nhóm, gửi tin, buộc dừng app rồi mở lại. Bước này chỉ đạt khi vẫn còn đăng nhập, nhóm và tin nhắn còn trên màn hình, có `db.key`, `workspace.db` và `sessions.bin`, và không có tệp `.lost-key`. Khi phát hành (`packages.yml`) không chạy bước này.

Không đạt thì không app nào được đưa lên release; các image vẫn phát hành. Ảnh chụp màn hình và log nằm trong artifact của lần chạy (giữ 3 ngày): `android-emulator-check-<thương hiệu>` khi phát hành, `android-emulator-check` ở CI.

Những phần cần máy chủ hoặc điện thoại thật nên lần kiểm tra này **không** có: ghim khóa máy chủ, đăng nhập, gói tin Nalix, kho dữ liệu SQLite, Android Keystore, nhận thông báo đẩy. CI kiểm các phần này trên máy ảo, trừ thông báo đẩy; Android Keystore chỉ được kiểm như máy ảo x86_64 có (không có StrongBox). Sau khi đổi Avalonia, Nalix, SQLite hoặc Firebase, hãy thử thông báo đẩy trên một điện thoại.

CI chạy cùng việc kiểm tra này khi `app/Nx.Android`, `app/Nx.Shell/Platform`, `socket/Nx.Socket.Sessions`, hai script, `ci.yml`, `packages.yml` hoặc `Directory.Packages.props` thay đổi.

Thời gian trên runner Linux của GitHub (đo ngày 28/12/2026): job kiểm tra mất khoảng 6 phút (cài workload dưới 1 phút, dựng khoảng 3 phút, máy ảo và kiểm tra khoảng 2 phút). Job ký APK chạy cùng lúc, khoảng 4–5 phút; file chỉ lên release khi cả hai đạt. Mỗi job này bị giới hạn 40 phút. Job của CI có thêm bước đăng nhập: khoảng 10 phút, giới hạn 25 phút.

## Tên image và tag

`ghcr.io/<owner>/nx-<service>` với tag `<version>` và `sha-<12 ký tự>`, chỉ cho `linux/amd64`. Không có tag `latest`.

## Rollback production

Actions → **Deploy** → `target: production`, `version:` bản cũ (cần phê duyệt reviewer).

## Thêm service mới

Thêm tên vào `ALL_SERVICES` và danh sách chọn `image` trong `images.yml`, thêm `deploy/docker/<name>.Dockerfile`, bỏ comment khối service trong `deploy/docker-compose.yml`.
