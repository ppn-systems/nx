# TEMPORARY (prompt 646): what the old APK leaves, and what the fixed one installed over it does. Removed before review.
import importlib.util, os, sys, time

spec = importlib.util.spec_from_file_location("s", os.path.join(os.path.dirname(os.path.abspath(__file__)), "android-emulator-signin.py"))
s = importlib.util.module_from_spec(spec)
spec.loader.exec_module(s)

old, new, mode = sys.argv[1], sys.argv[2], sys.argv[3]

def state(label):
    s.find("a screen", lambda n: n[1] in ("Tin nhắn", "Tên máy chủ", "Mật khẩu"))
    time.sleep(5)
    seen = [n[1] for n in s.nodes()]
    result = "SERVER SCREEN, session lost" if "Tên máy chủ" in seen else "SIGN-IN SCREEN, session lost" if "Mật khẩu" in seen else "session kept"
    s.snap(label)
    print(f"RESULT {label}: {result}", flush=True)
    print(f"== the app's files: {label}", flush=True)
    s.files()
    return result

def left_aside(label):
    """What the old APK set aside, with its times: the fixed one may add nothing and change nothing."""
    listed = s.adb("shell", f"find /data/data/{s.PACKAGE}/files -type f -name '*lost-key*' -exec ls -l {{}} +").strip()
    print(f"== set aside as lost, {label}\n{listed}", flush=True)
    return listed

def check_upgraded(before, label):
    print(f"== the app's files: {label}", flush=True)
    names = [os.path.basename(path) for path in s.files()]
    missing = [name for name in ("sessions.bin", "db.key", "workspace.db") if name not in names]
    if missing or left_aside(label) != before:
        raise s.Stop(f"{label}: missing {missing}, or something new was set aside")

def clear_and_fill(description, value):
    s.focus(description)
    s.adb("shell", "input", "keyevent", "KEYCODE_MOVE_END")
    s.adb("shell", "input", "keyevent", *["KEYCODE_DEL"] * 64)
    s.adb("shell", "input", "text", value)
    time.sleep(2)
    s.hide_keyboard()

def sign_in_again(password):
    first = s.find("server or sign-in", lambda n: n[1] in ("Tên máy chủ", "Mật khẩu"))
    if any(n[1] == "Tên máy chủ" for n in first):
        s.tap("Tiếp tục")
        nxt = s.find("key or sign-in", lambda n: n[1] in ("Tin cậy & Tiếp tục", "Mật khẩu"))
        if any(n[1] == "Tin cậy & Tiếp tục" for n in nxt):
            s.tap("Tin cậy & Tiếp tục")
    s.find("the sign-in screen", s.box("Nhập mật khẩu"))
    clear_and_fill("ví dụ: cong-ty-abc", s.ORGANIZATION)
    clear_and_fill("ten@congty.vn", s.EMAIL)
    clear_and_fill("Nhập mật khẩu", password)
    s.tap("Đăng nhập")
    time.sleep(15)
    if any(n[1] == "Tôi đã đọc và đồng ý" for n in s.nodes()):
        s.accept_notice()

def first_sign_in(password):
    s.adb("uninstall", s.PACKAGE)
    s.install(old)
    s.adb("logcat", "-c")
    s.start()
    s.sign_in(password)
    s.accept_notice()

with s.Server() as server:
    try:
        s.device_ready()
        first_sign_in(server.password)
        state("old-signed-in")
        s.restart()
        state("old-restarted")
        if mode == "upgrade":
            sign_in_again(server.password)
            state("old-signed-in-again")
            s.restart()
            state("old-restarted-again")
            s.adb("shell", "am", "force-stop", s.PACKAGE)
            before = left_aside("before the upgrade")
            print("== the app's files: before the upgrade", flush=True)
            s.files()
            s.install(new, "-r")
            s.start()
            asked = 0
            if "lost" in state("upgraded-first-start"):
                sign_in_again(server.password)
                asked = 1
                state("upgraded-signed-in")
            print(f"RESULT sign-ins asked after the upgrade: {asked}", flush=True)
            s.make_group()
            s.open_group()
            s.send_message()
            check_upgraded(before, "after the upgrade")
            s.restart()
            s.expect_conversation()
            state("upgraded-restarted")
            check_upgraded(before, "after the upgrade and a restart")
            s.restart()
            s.expect_conversation()
            state("upgraded-restarted-again")
            check_upgraded(before, "after a second restart")
    finally:
        s.keep_logs()
