# Packages

## Cắt release

1. Chạy tay **Release: Apps** (`packages.yml`) với phiên bản `X.Y.Z`: workflow dựng app Windows và Android, đưa file cài đặt, `SHA256SUMS.txt` và manifest `<slug>-latest.json` vào bản **Release draft** `vX.Y.Z` (không tự publish).
2. Mở bản Release draft, kiểm tra nội dung và tệp đính kèm, rồi bấm **Publish release** (tag `vX.Y.Z`). Lúc này người dùng mới tải được và app đã cài mới thấy `<slug>-latest.json` của bản **Latest**; **Release: Server images** (`images.yml`) tự build 6 image rồi deploy staging tự động. Bấm Publish không chạy lại **Release: Apps**.
3. Kiểm tra staging, sau đó chạy tay `deploy.yml` cho production.

Ghi chú phát hành do release-drafter viết từ các pull request đã merge, theo `.github/release-drafter.yml`, tính từ bản đã publish có phiên bản cao nhất (kể cả prerelease). Bản draft được cập nhật mỗi lần `master` đổi; bản nháp mà **Release: Apps** tạo mới (khi chưa có draft cùng tag) cũng dùng cấu hình đó.

## Build tay

Build tay không deploy. Mỗi phần một workflow, chạy riêng được; server và app phải cùng một phiên bản.

**Release: Server images** (Actions → Release: Server images → Run workflow):

| Ô | Mặc định | Ý nghĩa |
|:--|:--|:--|
| `version` | bắt buộc | `1.2.3` hoặc `v1.2.3`, cũng là phiên bản nhập khi chạy **Deploy** |
| `image` | `all` | Mọi image, hoặc chỉ một image |

Deploy cần đủ mọi image của phiên bản đó.

**Release: Apps** (Actions → Release: Apps → Run workflow):

| Ô | Mặc định | Ý nghĩa |
|:--|:--|:--|
| `version` | bắt buộc | `1.2.3` hoặc `v1.2.3` |
| `android`, `windows` | bật | App tương ứng |
| `brand` | rỗng | Một hoặc nhiều brand cách nhau bằng dấu phẩy (ví dụ `sto` hoặc `nx,sto`); rỗng là mọi brand |

Không chọn app nào thì lần chạy dừng ngay ở bước **Plan**.

Đưa app lên release:

- Mọi app được chọn phải dựng xong; một app hỏng thì không file nào được đưa lên.
- Chưa có Release `v<version>`: workflow tạo **bản nháp (draft)** mới, ghi chú như Release Drafter.
- Đã có bản nháp cùng tag: file được đưa lên và bản nháp **vẫn giữ ở trạng thái nháp** (giữ nguyên ghi chú, cập nhật commit mục tiêu), chờ chủ sở hữu tự kiểm tra rồi bấm **Publish release** trên GitHub (tự chọn **Latest** hay **Pre-release** lúc publish).
- Đã publish: file cùng tên được thay bằng bản dựng từ commit đang chạy, không đổi trạng thái publish/prerelease của release đó.
- `SHA256SUMS.txt` liệt kê digest của mọi file trên release.
- Manifest `<slug>-latest.json` luôn được tạo sẵn và đưa lên release (cả bản nháp lẫn bản đã publish), liệt kê mọi file app mà release của phiên bản đó đang có, nên dựng Android và Windows ở hai lần chạy vẫn đủ cả hai. Với bản nháp, app đã cài chưa thấy gì cho đến khi bạn bấm **Publish release** thành **Latest** (app hỏi `releases/latest/download/<slug>-latest.json`).
- Với bản đã publish, manifest chỉ được đưa lên sau khi job tải được các file mà không cần đăng nhập.
- Bản chính thức nên dựng đủ các thương hiệu đang dùng: thương hiệu nào không có trong bản Latest thì app của nó không thấy bản mới.
- Nếu một lần chạy cho phiên bản đã publish dừng giữa chừng, hãy chạy lại: cho đến lúc đó manifest vẫn ghi digest cũ.
- Hai lần chạy cùng một phiên bản không chạy song song. Trang của lần chạy có bản tóm tắt: phiên bản, commit và file.

## App Windows & Bộ cài đặt theo brand

Mỗi lần **Release: Apps** chạy có app Windows, CI chỉ dựng **một lần vỏ `Nx.Desktop`** (`x64` và `x86` song song trên 2 runner qua `scripts/publish-windows-shell.ps1`), sau đó chạy song song từng brand được chọn (`scripts/prepare-windows-brand.ps1` + `scripts/brand-windows.ps1`) để đóng icon, `VersionInfo` và cấu hình brand vào Win32 PE resource trước khi ký số, dựng bộ cài đặt và ghép thành một `.msi`:

- `<Brand>-<version>-windows.msi`: **file Windows duy nhất cho người dùng tải**, 32-bit và 64-bit dùng chung. MSI là gói 32-bit mang cả hai bộ cài đặt; trên Windows chạy được x64 nó đặt bộ x64, còn lại đặt bộ x86 (`VersionNT64`). Sau khi người dùng chấp nhận điều khoản tiếng Anh, MSI đặt `<Brand>-Install.exe` vào `%ProgramFiles(x86)%\<Brand> Setup` (trên Windows 32-bit là `%ProgramFiles%\<Brand> Setup`) rồi mở bộ cài đặt khi bấm Finish. MSI không có mục riêng trong Installed apps và chỉ để đưa bộ cài tới máy: cài xong app, bộ cài tự gỡ nó (xem «Thư mục trong Program Files»). Windows cũ hơn Windows 10 1607 (build 14393) thì MSI dừng trước khi đổi gì và hiện thông báo tiếng Việt và tiếng Anh; sửa chữa và gỡ bản đã cài thì không bị chặn.
- `<Brand>-Install.exe`: cửa sổ cài đặt tiếng Việt và tiếng Anh, chọn phiên bản và lối tắt. Không phát hành riêng file này (xem mục 32-bit). App luôn nằm ở `%ProgramFiles%\<Brand>`, không chọn được thư mục khác. Cửa sổ chạy bằng quyền người dùng; chỉ tiến trình chép tệp xin quyền quản trị. Cài hay cập nhật không xong thì bản cũ được khôi phục; nếu khôi phục không đủ tệp, bộ cài báo thư mục giữ bản sao (`%ProgramFiles%\<Brand>.backup`) và lần cài sau khôi phục tiếp. Mỗi lúc chỉ một lượt cài hoặc gỡ chạy trên máy. Chưa có máy nào kiểm tra hộp xin quyền quản trị và SmartScreen.
- `<Brand>-<version>-windows-x64.zip` và `-windows-x86.zip`: gói mà bộ cài đặt và bản cập nhật trong app tải về, kèm `<Brand>-Install.exe`. Không dành cho người dùng.
- Cài âm thầm (cho IT), từ dấu nhắc đã nâng quyền, hai lệnh:

  ```powershell
  msiexec /i <Brand>-<version>-windows.msi /qn
  & "${env:ProgramFiles(x86)}\<Brand> Setup\<Brand>-Install.exe" --install --silent   # Windows 32-bit: $env:ProgramFiles
  ```

  Thêm `--version <phiên bản>` để chọn phiên bản. Gỡ, bằng bộ cài nằm cạnh app: `& "$env:ProgramFiles\<Brand>\<Brand>-Install.exe" --uninstall --silent` (bản x86 trên Windows 64-bit: `${env:ProgramFiles(x86)}`). `msiexec /qn` một mình chỉ đặt bộ cài đặt, không cài app; nếu máy còn MSI đầy đủ cũ thì MSI mới gỡ app đó, nên phải chạy tiếp lệnh cài âm thầm.
- Build lại một phiên bản đã phát hành: sau khi đưa MSI mới lên, `publish` xóa `<Brand>-<version>-windows-x64.msi` và `<Brand>-<version>-Install.exe` cũ của đúng phiên bản đó khỏi release và khỏi `SHA256SUMS.txt`, và cảnh báo nếu lời release còn nhắc tên chúng (sửa lời bằng tay).
- Cài đè lên bản cài theo người dùng ở `%LocalAppData%\Programs\<Brand>` thì bản cũ được gỡ.
- Gỡ cài đặt giữ lại dữ liệu ở `%LocalAppData%\<Company>\<Product>`, trừ khi người dùng đánh dấu ô xóa dữ liệu.
- CI tự tạo manifest `<slug>-latest.json` và đưa lên chính release đó (ngay từ lúc còn là bản nháp) để client kiểm tra cập nhật không bị giới hạn rate limit của GitHub API khi release được publish thành **Latest**.
- Để ký manifest bằng ECDSA P-256: chạy `python scripts/build-release-manifest.py --keygen`, lưu private key PEM vào secret `RELEASE_MANIFEST_SIGNING_KEY_PEM` và public key SPKI base64 vào `releasePublicKeySpkiBase64` trong `brands/<slug>/brand.json`.
- Để ký số Authenticode cho file Windows `.exe`: thêm cặp secret tùy chọn `WINDOWS_PFX_B64` (file `.pfx` dạng base64) và `WINDOWS_PFX_PASSWORD`.

### Thư mục trong Program Files

| Lúc nào | Người dùng thấy trong Program Files |
|:--|:--|
| Đã chạy MSI, chưa cài app | `<Brand> Setup` (trên Windows 64-bit nằm trong `Program Files (x86)`) |
| Cài hay cập nhật không xong, hoặc đã hủy | `<Brand> Setup` còn nguyên để thử lại, cùng thư mục app nếu trước đó đã có |
| Đang cài, đang cập nhật | Thêm `<Brand>.work`, `<Brand>.backup`, `<Brand>.backup.needed`, `<Brand>.lock` cạnh thư mục app |
| Cài hoặc cập nhật xong | Chỉ còn `<Brand>` |
| Đã gỡ | Không còn gì của brand |

- **MSI tự gỡ sau khi cài xong.** Khi app đã được đặt, chạy được (lúc cập nhật) và đã đăng ký, bộ cài gỡ sản phẩm MSI và xóa `<Brand> Setup` ở cả hai Program Files. Bộ cài nằm cạnh app lo việc cập nhật và gỡ; nếu thiếu file đó thì MSI được giữ. Bước này lỗi (ví dụ Windows Installer đang bận) thì lần cài vẫn thành công và lần chạy thành công sau làm lại.
- **Phần mềm phân phối (SCCM, Intune, GPO…) phải nhận biết app bằng mục của chính app**, `HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\PPNSystems.<brand>` (bản x86 trên Windows 64-bit: dưới `WOW6432Node`), **không bằng mã sản phẩm MSI**: mã đó biến mất sau khi cài, nên công cụ dựa vào nó sẽ tưởng chưa cài và chạy lại MSI.
- Mở lại file MSI trên máy đã cài app thì nó đặt lại bộ cài và mở ra trên app đang cài; lần cài hay cập nhật thành công sau đó lại gỡ nó.
- Bộ cài đang chạy không xóa được, nên nó được chuyển vào một thư mục tên ngẫu nhiên trong `%SystemRoot%\Temp` và Windows xóa ở lần khởi động lại. Không chuyển được (ví dụ Program Files ở ổ khác) thì nó nằm trong `<Brand>.work` cho đến lúc khởi động lại.

### Windows 32-bit

Cả hai bản cần Windows 10 phiên bản 1607 (build 14393) trở lên.

Người dùng Windows 32-bit tải cùng file `<Brand>-<version>-windows.msi` như mọi người. `<Brand>-<version>-windows-x86.zip` (khóa `win-x86` trong manifest) là gói mà bộ cài đặt x86 và bản cập nhật trong app x86 tải về. Bộ cài đặt x86 chỉ đến máy qua MSI, đặt trong thư mục chỉ quản trị viên ghi được.

Không có bộ cài x86 rời vì .NET nạp `kernel32.dll` nằm cạnh bộ cài trước khi code của bộ cài chạy (issue #948): một file cùng tên trong thư mục Downloads sẽ chạy bên trong nó. **Không gửi riêng file `<Brand>-Install.exe` bản x86 cho ai**, kể cả file lấy từ zip hay từ máy đã cài. Giải nén zip x86 không phải là cách cài đặt.

Bộ cài x86 còn nạp thư viện được chỉ định trong biến môi trường (`CORECLR_PROFILER_PATH`, `DOTNET_GCPath`): một chương trình đang chạy bằng quyền người dùng có thể lợi dụng điều này để lấy quyền quản trị khi thành viên chấp nhận hộp xin quyền. Bản x64 không bị. Chủ sở hữu đã chấp nhận rủi ro này cho bản 32-bit ngày 30/12/2026 (issue #949), đến khi bản x86 dùng được Native AOT.

Bộ cài x86 chỉ xin quyền quản trị cho file nằm trong thư mục cài đặt hoặc thư mục của MSI; chạy từ nơi khác thì nó dùng bộ cài đã cài, và nếu chưa có thì không xin quyền mà bảo cài từ MSI.

App (cả hai bản) cập nhật bằng bộ cài nằm cạnh nó hoặc trong thư mục của MSI; nếu không có, app báo thiếu tệp cài đặt, không tải bộ cài nào, và người dùng cài lại từ MSI. Chương trình 32-bit chỉ nhận bản x86. Một máy chỉ cài một bản: trên Windows 64-bit, bộ cài của bản kia từ chối và yêu cầu gỡ bản đang cài. Đổi bản gồm ba bước: gỡ bản đang cài (việc gỡ cũng gỡ MSI và bộ cài nó đặt, nếu còn), mở lại file MSI vừa tải, rồi cài đặt. App nằm ở `Program Files (x86)\<Brand>`.

Bản x86 chạy trên CoreCLR (tự chứa, đã trim và ReadyToRun), không phải Native AOT, vì Native AOT cho x86 chưa an toàn (dotnet/runtime#138481). Bản x64 vẫn là Native AOT. .NET 10 hỗ trợ x86 trên Windows 11 và Windows 10 Enterprise/IoT 1607, 1809, 21H2; Windows 10 bản phổ thông 22H2 không được nêu tên.

**Build x86 lỗi thì cả đợt phát hành bị giữ lại**, kể cả bản x64 và APK.

`packages.yml` và CI dùng chung hai script, việc ký số nằm giữa: `scripts/publish-windows.ps1` (publish và kiểm tra các hàm Windows được gọi đều có ở build 14393) rồi `scripts/pack-windows.ps1` (chỉ đóng gói file đã đưa vào, không build lại; hai bộ cài được để ở `for-msi/`, release không lấy), rồi `scripts/pack-windows-msi.ps1` dựng một MSI từ hai bộ cài đó, ký sau cùng. Chạy trên Windows:

```powershell
foreach ($arch in 'x64', 'x86') { ./scripts/publish-windows.ps1 -Arch $arch -Version 1.2.3 -OutDir out }
foreach ($arch in 'x64', 'x86') { ./scripts/pack-windows.ps1 -Arch $arch -Version 1.2.3 -OutDir out }
./scripts/pack-windows-msi.ps1 -Version 1.2.3 -OutDir out
```

Kiểm tra báo một hàm mới hơn build 14393 hoặc không có trong dữ liệu Windows thì chỉ thêm vào `scripts/check-windows-imports.exceptions.txt` khi có lý do chắc chắn là app không gọi nó trên Windows cũ, và ghi lý do đó.

**Những điều không có kiểm tra nào chứng minh.** Runner của CI là Windows Server 64-bit không có hộp xin quyền quản trị: driver, không gian địa chỉ 2 GB, phông chữ, registry chỉ có một view của Windows 32-bit và những gì hộp xin quyền chuyển sang tiến trình mới đều chưa được thử. Kiểm tra hàm Windows không chứng minh app chạy trên 1607, cũng không thấy được những gì Skia và ANGLE tìm lúc chạy. **Trước khi công bố bản 32-bit, một người phải thử trên máy Windows 10 32-bit thật**: chữ hiện ra, đăng nhập được, mở được ảnh, khởi động lại vẫn còn đăng nhập, và cài được một bản cập nhật.

### Hỗ trợ người dùng khi cài trên Windows

Trước hết xin ba thứ: **ảnh chụp lỗi**, **cửa sổ `winver`** (bấm Win+R, gõ `winver`), và dòng **System type** (Settings → System → About).

| Người dùng thấy | Nghĩa là | Cách xử lý |
|:--|:--|:--|
| «Máy này dùng Windows quá cũ nên không cài được …. Cần Windows 10 phiên bản 1607 trở lên. Hãy cập nhật Windows hoặc dùng máy khác.» | Windows cũ hơn build 14393. MSI và bộ cài không đổi gì trên máy. | Cập nhật Windows, hoặc dùng máy khác. |
| Cửa sổ xanh «Windows protected your PC» | Các file chưa được ký số, SmartScreen chưa biết chúng. | Kiểm tra file tải từ đúng trang Release, rồi bấm *More info* → *Run anyway*. |
| Smart App Control chặn file, không có nút cho chạy (Windows 11) | Các file chưa được ký số. | Không có cách bỏ qua cho riêng một file: dùng máy khác, hoặc người quản máy tự quyết định tắt Smart App Control. |
| Bộ cài: «Không kết nối được máy chủ tải về. Kiểm tra mạng rồi thử lại.» | Bộ cài không tải được bản phát hành từ GitHub. | Kiểm tra mạng, proxy, tường lửa có chặn `github.com` không, rồi bấm *Thử lại*. |
| Bộ cài: «Máy đã cài … bản khác. …» | Máy đang có bản 32-bit và đang cài bản 64-bit, hoặc ngược lại. | Gỡ bản đang cài, mở lại file MSI, cài đặt. |
| App báo thiếu tệp cài đặt khi cập nhật | Không còn `<Brand>-Install.exe` cạnh app hay trong thư mục của MSI. | Tải file `-windows.msi` mới nhất và cài lại; dữ liệu được giữ. |
| App mở ra cửa sổ trống | Phần vẽ đồ họa của máy không dùng được. | Thoát app từ biểu tượng ở khay hệ thống rồi mở lại; chỉ khi app thật sự không phản hồi mới kết thúc tiến trình trong Task Manager. Từ phiên bản này, Windows 10 tự vẽ bằng phần mềm; chỉ Windows 11 còn cần chạy app với `--drawing=software` (thêm vào cuối dòng *Target* của lối tắt). |

### Những điều chưa được kiểm tra về MSI

- Việc chọn bản trên Windows 32-bit thật và Windows 10 on ARM dựa vào mô tả `VersionNT64` của Microsoft; runner của CI là 64-bit.
- Thông báo Windows quá cũ được thử trên Windows mới với số build bị đổi, không phải trên Windows 7 hay 8.1. Windows Installer 5.0 có từ Windows 7; hệ cũ hơn hiện lời của chính nó.
- Ai chạy `Install.exe` của bản cũ hay file zip trên Windows 7, 8.1, hoặc file x64 trên Windows 32-bit vẫn thấy lỗi của Windows, vì không có code nào của ta chạy. Vì vậy lời release chỉ nhắc file MSI.
- Windows 10 on ARM không được hứa hỗ trợ: .NET không liệt kê nó.
- Bộ cài của v0.1.1 nằm cạnh app chỉ đọc registry 64-bit: nếu nó chạy bản cập nhật sau khi MSI mới được cài mà chưa chạy bộ cài mới, nó gỡ sản phẩm MSI mới và thư mục của nó. App, dữ liệu và bản cập nhật không bị ảnh hưởng; bộ cài mới nằm cạnh app sau lần cập nhật đó. Trường hợp này chấm dứt từ lần chạy thành công đầu tiên của bộ cài mới, vì khi đó không còn sản phẩm MSI nào.

## File APK cho Android

Mỗi lần **Release: Apps** chạy có app Android, file `Nx-<version>-android.apk` được đưa lên trang Release `v<version>`:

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

### Điện thoại chỉ báo có bản mới

Trên Android và iPhone, app chỉ báo số của phiên bản mới (banner và **Cài đặt**), không có nút, liên kết hay địa chỉ tải; thành viên tự cập nhật. App hỏi cùng manifest `<slug>-latest.json` như Windows và báo khi `version` trong đó cao hơn phiên bản của chính app (`-p:Version` lúc dựng; không truyền thì là `1.0.0`), manifest không cần có file cho điện thoại. Banner tắt được cho đến khi có phiên bản mới hơn; khi máy chủ từ chối app hoặc app thấp hơn `minimumSupportedVersion` thì không tắt được.

### Kiểm tra trước khi phát hành

APK được trim và biên dịch sẵn (AOT) toàn bộ, theo cấu hình Release trong `app/Nx.Android/Nx.Android.csproj`, nên điện thoại không phải biên dịch khi mở app.

Song song với job ký, job **Android APK starts** dựng cùng app đó cho máy ảo x86_64 và chạy `scripts/android-emulator-check.sh`. Job này chạy một lần cho mỗi thương hiệu được phát hành (`brand`), mỗi lần dựng đúng thương hiệu đó. Job này không có secret nào. Nó chỉ đạt khi:

- màn hình đầu được vẽ ra, có đủ tiếng Việt và tiếng Anh;
- bấm vào ô tên máy chủ thì bàn phím mở, gõ được, và nối tới một tên không tồn tại thì báo lỗi mạng;
- app vẫn chạy sau khi ra nền rồi quay lại;
- log không có lỗi làm sập app, và app không ghi lỗi nào vào `faults.log`;
- Firebase khởi động (dùng một `google-services.json` giả), và APK không chứa thư viện cơ sở dữ liệu gốc (native) nào.

Riêng CI (`ci.yml`) còn chạy tiếp `scripts/android-emulator-signin.py` trên cùng máy ảo: đăng nhập vào một `Nx.Host` chạy từ mã nguồn với PostgreSQL dùng một lần, tạo nhóm, gửi tin, buộc dừng app rồi mở lại. Bước này chỉ đạt khi vẫn còn đăng nhập, nhóm và tin nhắn còn trên màn hình, có `db.key`, kho dữ liệu `store-1` và `sessions.bin`, và không có tệp `.lost-key`. Khi phát hành (`packages.yml`) không chạy bước này.

Không đạt thì không app nào được đưa lên release; các image vẫn phát hành. Ảnh chụp màn hình và log nằm trong artifact của lần chạy (giữ 3 ngày): `android-emulator-check-<thương hiệu>` khi phát hành, `android-emulator-check` ở CI.

Những phần cần máy chủ hoặc điện thoại thật nên lần kiểm tra này **không** có: ghim khóa máy chủ, đăng nhập, gói tin Nalix, kho dữ liệu trên máy, Android Keystore, nhận thông báo đẩy. CI kiểm các phần này trên máy ảo, trừ thông báo đẩy; Android Keystore chỉ được kiểm như máy ảo x86_64 có (không có StrongBox). Sau khi đổi Avalonia, Nalix hoặc Firebase, hãy thử thông báo đẩy trên một điện thoại.

CI chạy cùng việc kiểm tra này khi `app/Nx.Android`, `app/Nx.Shell/Platform`, `socket/Nx.Socket.Sessions`, hai script, `ci.yml`, `packages.yml` hoặc `Directory.Packages.props` thay đổi.

Thời gian trên runner Linux của GitHub (đo ngày 28/12/2026): job kiểm tra mất khoảng 6 phút (cài workload dưới 1 phút, dựng khoảng 3 phút, máy ảo và kiểm tra khoảng 2 phút). Job ký APK chạy cùng lúc, khoảng 4–5 phút; file chỉ lên release khi cả hai đạt. Mỗi job này bị giới hạn 40 phút. Job của CI có thêm bước đăng nhập: khoảng 10 phút, giới hạn 25 phút.

## App iPhone

**Release: Apps** không dựng gì cho iOS và trang Release không có file nào cho iPhone. Workflow **iOS app** chỉ dựng và mở thử app trong simulator: [ios.md](ios.md).

## Tên image và tag

`ghcr.io/<owner>/nx-<service>` với tag `<version>` và `sha-<12 ký tự>`, chỉ cho `linux/amd64`. Không có tag `latest`.

## Rollback production

Actions → **Deploy** → `target: production`, `version:` bản cũ (cần phê duyệt reviewer).

## Thêm service mới

Thêm tên vào `ALL_SERVICES` và danh sách chọn `image` trong `images.yml`, thêm `deploy/docker/<name>.Dockerfile`, bỏ comment khối service trong `deploy/docker-compose.yml`.
