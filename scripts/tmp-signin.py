# TEMPORARY: one run of sign-in, send, kill and start again against a real Nx.Host. Removed after that run.
import os, re, subprocess, sys, time
import xml.etree.ElementTree as E

ADB = os.environ["ANDROID_HOME"] + "/platform-tools/adb"
OUT = os.environ["OUT"]
PKG = "com.ppnsys.nx"
step = 0

def adb(*args, binary=False):
    r = subprocess.run([ADB, *args], capture_output=True, timeout=120)
    return r.stdout if binary else r.stdout.decode(errors="replace")

def nodes():
    adb("shell", "rm", "-f", "/sdcard/s.xml")
    adb("shell", "uiautomator", "dump", "/sdcard/s.xml")
    xml = adb("exec-out", "cat", "/sdcard/s.xml")
    if "<hierarchy" not in xml:
        return []
    root = E.fromstring(xml[xml.index("<hierarchy"):])
    ox = oy = 0
    for n in root.iter("node"):
        if n.get("resource-id") == "android:id/content":
            ox, oy = [int(v) for v in re.findall(r"\d+", n.get("bounds"))][:2]
    out = []
    for n in root.iter("node"):
        a = [int(v) for v in re.findall(r"\d+", n.get("bounds"))]
        x, y = (ox, oy) if n.get("package") == PKG else (0, 0)
        out.append((n.get("class", "").split(".")[-1], n.get("text", ""), n.get("content-desc", ""),
                    (a[0] + a[2]) // 2 + x, (a[1] + a[3]) // 2 + y))
    return out

def snap(label):
    global step
    step += 1
    name = f"{OUT}/{step:02d}-{label}"
    with open(name + ".png", "wb") as f:
        f.write(adb("exec-out", "screencap", "-p", binary=True))
    seen = [n for n in nodes() if n[1] or n[2] or "TextBox" in n[0]]
    open(name + ".txt", "w").write("\n".join(map(repr, seen)))
    print(f"--- {step:02d} {label}: " + " | ".join(filter(None, (n[1] or n[2] for n in seen)))[:900], flush=True)

def find(match, timeout=90, required=True):
    end = time.time() + timeout
    while True:
        all_nodes = nodes()
        waiting = [n for n in all_nodes if n[1] == "Wait"]
        if any("isn't responding" in n[1] for n in all_nodes) and waiting:
            print("::warning::a not-responding dialog showed")
            adb("shell", "input", "tap", str(waiting[0][3]), str(waiting[0][4]))
        found = [n for n in all_nodes if match(n)]
        if found:
            return found
        if time.time() > end:
            if required:
                snap("stopped-here")
                sys.exit("the flow stopped here")
            return []
        time.sleep(2)

def named(text):
    return lambda n: text in (n[1], n[2])

def tap(n):
    adb("shell", "input", "tap", str(n[3]), str(n[4]))
    time.sleep(2)

def keyboard():
    return "mInputShown=true" in adb("shell", "dumpsys", "input_method")

def hide_keyboard():
    if keyboard():
        adb("shell", "input", "keyevent", "KEYCODE_BACK")
        time.sleep(2)

def edit(index):
    end = time.time() + 60
    while True:
        boxes = find(lambda n: "TextBox" in n[0])
        if len(boxes) > index or time.time() > end:
            return boxes[index]
        time.sleep(2)

def fill(index, value):
    tap(edit(index))
    adb("shell", "input", "text", value)
    time.sleep(2)
    hide_keyboard()

def start():
    activity = adb("shell", "cmd", "package", "resolve-activity", "--brief", PKG).split()[-1]
    print(adb("shell", "am", "start", "-W", "-n", activity))

adb("shell", "pm", "clear", PKG)
adb("shell", "pm", "grant", PKG, "android.permission.POST_NOTIFICATIONS")
adb("reverse", "tcp:57300", "tcp:57300")
adb("logcat", "-c")
start()
find(named("Tiếp tục")); snap("first")
fill(0, "localhost:57300")
tap(find(named("Tiếp tục"))[0]); find(named("Tin cậy & Tiếp tục")); snap("confirm-key")
tap(find(named("Tin cậy & Tiếp tục"))[0]); find(named("Đăng nhập")); snap("sign-in")
fill(0, "nxcheck")
fill(1, "owner@nxcheck.example")
fill(2, os.environ["PASSWORD"])
snap("filled")
tap(find(named("Đăng nhập"))[-1])
consent = find(named("Tôi đã đọc và đồng ý"), timeout=60, required=False)
snap("after-sign-in")
if consent:
    tap(consent[-1]); snap("notice-ticked")
    tap(find(named("Tiếp tục"))[-1])
# Any other first-run dialog is closed by its own button, and kept in a screenshot.
end = time.time() + 90
while not find(named("Bạn chưa có hội thoại nào."), timeout=5, required=False):
    other = [n for name in ("Allow", "Cho phép", "Đã hiểu", "Để sau", "Bỏ qua", "OK", "Đóng") for n in nodes() if name in (n[1], n[2])]
    snap("first-run")
    if other:
        tap(other[0])
    if time.time() > end:
        sys.exit("the workspace did not open")
snap("workspace")

def files(label):
    adb("root"); adb("wait-for-device")
    print(f"== app files {label}\n" + adb("shell", "find /data/data/com.ppnsys.nx/files -type f -exec ls -l {} +"), flush=True)
    adb("reverse", "tcp:57300", "tcp:57300")

def restart():
    files("before the restart")
    adb("shell", "am", "force-stop", PKG)
    time.sleep(3)
    start()
    time.sleep(20); snap("restarted")
    seen = " ".join(n[1] for n in nodes())
    print("RESULT", os.path.basename(OUT), "after restart:", "SERVER SCREEN, session lost" if "Tên máy chủ" in seen
          else "SIGN-IN SCREEN, session lost" if "Mật khẩu" in seen else "session kept" if "Tin nhắn" in seen else "unknown")
    files("after the restart")

if os.environ.get("QUICK"):
    restart()
    sys.exit(0)
def at(x, y):
    adb("shell", "input", "tap", str(x), str(y))
    time.sleep(3)

def maybe(match, timeout=15):
    return find(match, timeout=timeout, required=False)

at(999, 223); snap("plus-menu")
item = maybe(named("Tạo nhóm"))
if item:
    tap(item[-1])
else:
    print("the plus menu is not in the accessibility tree; tapping its first item by place"); at(780, 340)
snap("create-dialog")
boxes = maybe(lambda n: "TextBox" in n[0] and "Nhập tên nhóm" in n[2])
if boxes:
    tap(boxes[0])
else:
    print("no text box in the tree"); at(600, 700)
adb("shell", "input", "text", "phongthu"); time.sleep(2); hide_keyboard(); snap("named")
confirm = maybe(named("Tạo nhóm"))
if confirm:
    tap(confirm[-1])
time.sleep(8); snap("after-create")

def message(n):
    return "xinchao644" in n[1] + n[2] and "TextBox" not in n[0]

def open_room():
    if not maybe(named("Gửi tin nhắn"), 8):
        row = maybe(lambda n: "phongthu" in n[1] + n[2], 8)
        if row:
            tap(row[0])
        else:
            at(540, 480)
        time.sleep(4)

open_room(); snap("room")
composer = [n for n in nodes() if "TextBox" in n[0] and "Tin nhắn" in n[2]] or maybe(lambda n: "TextBox" in n[0])
if composer:
    tap(composer[-1])
else:
    print("the composer is not in the tree; tapping by place"); at(450, 2140)
adb("shell", "input", "text", "xinchao644")
time.sleep(3)
print("keyboard open:", keyboard()); snap("composer-with-keyboard")
send = maybe(named("Gửi tin nhắn"))
if send:
    tap(send[0])
else:
    print("the send button is not in the tree"); hide_keyboard(); at(1010, 2140)
time.sleep(5); snap("sent-keyboard-open")
hide_keyboard(); snap("sent")
print("message seen after sending:", bool(maybe(message)))

restart()
open_room(); snap("restarted-room")
print("message seen after restart:", bool(maybe(message)))
