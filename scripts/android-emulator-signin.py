#!/usr/bin/env python3
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
"""Signs in to a real Nx.Host with a published APK, closes the app and starts it again.

It fails unless the member is still signed in, the group and the message are on the screen, the encrypted local
database and the session vault are there, and no file was set aside as belonging to a lost key.

    android-emulator-signin.py <apk>

Run it after android-emulator-check.sh, on the device that one leaves running. It needs docker (a throwaway
PostgreSQL) and the .NET SDK (Nx.Host from source). Both passwords are made here and printed nowhere.

    NX_CHECK_PACKAGE   the application id of the APK (default com.ppnsys.nx)
    NX_CHECK_OUT       where screenshots and logs go (default: a new temporary directory)
    NX_CHECK_TIMEOUT   seconds to wait for each screen (default 120)
"""
import os
import re
import secrets
import socket
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ElementTree

PACKAGE = os.environ.get("NX_CHECK_PACKAGE") or "com.ppnsys.nx"
OUT = os.environ.get("NX_CHECK_OUT") or tempfile.mkdtemp()
TIMEOUT = int(os.environ.get("NX_CHECK_TIMEOUT") or 120)
SDK = os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT") or ""
ADB = os.path.join(SDK, "platform-tools", "adb") if SDK else "adb"
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# Below 32768: from there on the runner hands ports to outgoing connections, and one could already hold a port to listen on.
HOST_PORT = 17300
DATABASE_PORT = 15432
DATABASE_CONTAINER = "nx-signin-postgres"
ORGANIZATION = "nxcheck"
EMAIL = "owner@nxcheck.example"
GROUP = "phongthu"
MESSAGE = "xinchao646"
# The placeholder of the message box on a phone: it does not name the room.
COMPOSER = "Tin nhắn"

step = 0
# Texts that never leave the script: the password, which can land in a box that shows it.
hidden = []


class Stop(Exception):
    """The flow cannot go on; the message says why."""


def adb(*args, binary=False):
    try:
        done = subprocess.run([ADB, *args], capture_output=True, timeout=120)
    except subprocess.TimeoutExpired:
        # The arguments are not repeated: one of them can be the password.
        raise Stop("adb did not answer") from None
    return done.stdout if binary else done.stdout.decode(errors="replace").replace("\r", "")


def nodes():
    """Every node of the screen as (class, text, description, x, y); empty while the screen still moves."""
    adb("shell", "rm", "-f", "/sdcard/nx-signin.xml")
    adb("shell", "uiautomator", "dump", "/sdcard/nx-signin.xml")
    xml = adb("exec-out", "cat", "/sdcard/nx-signin.xml")
    if "<hierarchy" not in xml:
        return []
    root = ElementTree.fromstring(xml[xml.index("<hierarchy"):])
    # Avalonia gives the places of its own nodes as seen from its view, which starts below the status bar.
    left = top = 0
    for node in root.iter("node"):
        if node.get("resource-id") == "android:id/content":
            left, top = [int(v) for v in re.findall(r"\d+", node.get("bounds"))][:2]
    found = []
    for node in root.iter("node"):
        box = [int(v) for v in re.findall(r"\d+", node.get("bounds"))]
        x, y = (left, top) if node.get("package") == PACKAGE else (0, 0)
        found.append((node.get("class", "").split(".")[-1], node.get("text", ""), node.get("content-desc", ""),
                      (box[0] + box[2]) // 2 + x, (box[1] + box[3]) // 2 + y))
    return found


def masked(seen):
    """The nodes with every hidden text masked; all that is written or printed goes through here."""
    def clean(text):
        for secret in hidden:
            text = text.replace(secret, "***")
        return text
    return [(n[0], clean(n[1]), clean(n[2]), n[3], n[4]) for n in seen]


def texts(seen):
    return [n[1] or n[2] for n in masked(seen) if n[1] or n[2]]


def snap(label):
    """Keeps the list of what is on the screen, and a screenshot unless the screen shows or may show a hidden text."""
    global step
    step += 1
    name = os.path.join(OUT, f"{step:02d}-{label}")
    for _ in range(5):
        seen = nodes()
        if seen:
            break
        time.sleep(1)
    # A screen that cannot be read cannot be checked, so it is not pictured either.
    if seen and masked(seen) == seen:
        with open(name + ".png", "wb") as file:
            file.write(adb("exec-out", "screencap", "-p", binary=True))
    with open(name + ".txt", "w", encoding="utf-8") as file:
        file.write("\n".join(repr(n) for n in masked(seen) if n[1] or n[2] or n[0] == "TextBox"))


def find(what, match, timeout=TIMEOUT):
    """The nodes that match, waited for; a flow that cannot find its place stops with a screenshot."""
    end = time.time() + timeout
    while True:
        seen = nodes()
        waiting = [n for n in seen if n[1] == "Wait"]
        if waiting and any("isn't responding" in n[1] for n in seen):
            print("::warning::a not-responding dialog showed", flush=True)
            tap_at(waiting[0][3], waiting[0][4])
        found = [n for n in seen if match(n)]
        if found:
            return found
        if time.time() > end:
            snap("stopped-here")
            print("On the screen: " + " | ".join(texts(seen)), flush=True)
            raise Stop(f"{what} did not appear within {timeout}s")
        time.sleep(1)


def named(text):
    return lambda n: text in (n[1], n[2])


def box(description):
    """A text box by its placeholder, which stays its description once it holds text."""
    return lambda n: n[0] == "TextBox" and n[2].startswith(description)


def tap_at(x, y):
    adb("shell", "input", "tap", str(x), str(y))
    time.sleep(1)


def tap(text):
    node = find(f"'{text}'", named(text))[-1]
    tap_at(node[3], node[4])


def keyboard():
    return "mInputShown=true" in adb("shell", "dumpsys", "input_method")


def hide_keyboard():
    if keyboard():
        adb("shell", "input", "keyevent", "KEYCODE_BACK")
        time.sleep(2)


def focus(description):
    """Taps a text box until the keyboard opens."""
    end = time.time() + TIMEOUT
    while True:
        node = find(f"the text box '{description}'", box(description))[0]
        tap_at(node[3], node[4])
        for _ in range(5):
            if keyboard():
                return node
            time.sleep(1)
        if time.time() > end:
            snap("no-keyboard")
            raise Stop(f"the keyboard did not open for '{description}'")


def fill(description, value):
    focus(description)
    adb("shell", "input", "text", value)
    # A password shows as dots, so the length is what can be compared.
    find(f"the text typed into '{description}'", lambda n: box(description)(n) and len(n[1]) == len(value))
    hide_keyboard()


def files():
    """The app's own files, listed in the log; their names say nothing about a person."""
    listed = adb("shell", f"find /data/data/{PACKAGE}/files -type f -exec ls -l {{}} +")
    print(listed, flush=True)
    return [line.split()[-1] for line in listed.splitlines() if line.strip()]


def check_files(when):
    print(f"== the app's files {when}", flush=True)
    end = time.time() + 30
    while True:
        paths = files()
        names = [os.path.basename(path) for path in paths]
        missing = [name for name in ("sessions.bin", "db.key") if name not in names]
        # The store is a folder; its vault is there from the first opening.
        if not any(path.endswith("/store-1/db.vault") for path in paths):
            missing.append("store-1/db.vault")
        lost = [name for name in names if "lost-key" in name]
        if not missing and not lost:
            return
        if lost or time.time() > end:
            raise Stop(f"{when}: missing {missing}, set aside as lost {lost}")
        time.sleep(3)


def start():
    activity = adb("shell", "cmd", "package", "resolve-activity", "--brief", PACKAGE).split()[-1]
    adb("shell", "am", "start", "-W", "-n", activity)


def restart():
    adb("shell", "am", "force-stop", PACKAGE)
    time.sleep(3)
    start()


def open_workspace_or_say_what():
    """Waits for what a start ends in; only the workspace counts."""
    bottom_bar = named("Tin nhắn")
    signed_out = lambda n: n[1] in ("Tên máy chủ", "Mật khẩu")
    first = find("the workspace", lambda n: bottom_bar(n) or signed_out(n))
    if any(signed_out(n) for n in first):
        snap("signed-out")
        raise Stop("the session was lost: the app asks to sign in again")


def device_ready():
    if adb("get-state").strip() != "device":
        raise Stop("no device: run android-emulator-check.sh first")
    adb("root")
    adb("wait-for-device")
    if adb("shell", "id", "-u").strip() != "0":
        raise Stop("adb has no root here, so the app's files cannot be listed (use a default system image)")
    adb("reverse", f"tcp:{HOST_PORT}", f"tcp:{HOST_PORT}")


def install(apk, *flags):
    if "Success" not in adb("install", "-g", *flags, apk):
        raise Stop("the APK does not install")


def sign_in(password):
    """From the server screen to the workspace."""
    fill("chat.congty.vn", f"localhost:{HOST_PORT}")
    tap("Tiếp tục")
    find("the server key", named("Tin cậy & Tiếp tục"))
    snap("confirm-key")
    tap("Tin cậy & Tiếp tục")
    find("the sign-in screen", named("Đăng nhập"))
    fill_sign_in(password)


def fill_sign_in(password):
    fill("ví dụ: cong-ty-abc", ORGANIZATION)
    fill("ten@congty.vn", EMAIL)
    fill("Nhập mật khẩu", password)
    tap("Đăng nhập")


def accept_notice():
    find("the privacy notice", named("Tôi đã đọc và đồng ý"))
    tap("Tôi đã đọc và đồng ý")
    tap("Tiếp tục")


def close_update_banner():
    """A newer version in the release channel puts a banner over the top row of the list."""
    seen = nodes()
    if any(text.startswith("Đã có phiên bản ") for n in seen for text in (n[1], n[2])):
        tap("Đóng")


def make_group():
    find("the empty conversation list", named("Bạn chưa có hội thoại nào."))
    close_update_banner()
    snap("workspace")
    # By place: the top row of the conversation list (search and the plus button) is drawn but has no node in the
    # accessibility tree. The place is the plus button on the 1080x2340 screen of the pixel_5 device.
    tap_at(999, 224)
    tap("Tạo nhóm")
    find("the dialog for a new group", named("Tạo nhóm mới"))
    # A menu that stayed would lie over the box of the group's name; a tap would only close it and hide the fault.
    time.sleep(2)
    if any("Nhắn tin riêng mới" in (n[1], n[2]) for n in nodes()):
        snap("menu-over-the-dialog")
        raise Stop("the plus menu stayed open over the dialog for a new group")
    fill("Nhập tên nhóm", GROUP)
    snap("group-named")
    tap("Tạo nhóm")
    end = time.time() + TIMEOUT
    while any(n[1] == "Tạo nhóm mới" for n in nodes()):
        if time.time() > end:
            snap("group-not-made")
            raise Stop("the group was not made")
        time.sleep(1)


def on_screen(text):
    return lambda n: n[0] != "TextBox" and (text in n[1] or text in n[2])


def taken_by_the_host(n):
    """The delivery mark of an accepted message; a waiting or failed one reads otherwise."""
    return n[1] in ("Đã gửi", "Đã xem")


def open_group():
    composer = box(COMPOSER)
    first = find("the group", lambda n: composer(n) or on_screen(GROUP)(n))
    if not any(composer(n) for n in first):
        tap_at(first[0][3], first[0][4])
    find("the message box", composer)


def send_message():
    closed = find("the message box", box(COMPOSER))[0]
    focus(COMPOSER)
    adb("shell", "input", "text", MESSAGE)
    raised = find("the message box above the keyboard", lambda n: box(COMPOSER)(n) and n[4] < closed[4])
    time.sleep(2)
    snap("message-box-above-the-keyboard")
    if not raised or not keyboard():
        raise Stop("the message box is not above the open keyboard")
    tap("Gửi tin nhắn")
    hide_keyboard()
    find("the sent message", on_screen(MESSAGE))
    find("the sign that the Host took the message", taken_by_the_host)
    snap("sent")


def expect_conversation():
    open_workspace_or_say_what()
    snap("restarted")
    open_group()
    find("the group's name", on_screen(GROUP))
    find("the message", on_screen(MESSAGE))
    find("the sign that the Host took the message", taken_by_the_host)
    snap("restarted-conversation")


def flow(apk, password):
    device_ready()
    adb("uninstall", PACKAGE)
    install(apk)
    adb("logcat", "-c")
    start()
    sign_in(password)
    accept_notice()
    make_group()
    open_group()
    send_message()
    check_files("before the app is closed")
    restart()
    expect_conversation()
    check_files("after the app was started again")


class Server:
    """A throwaway PostgreSQL in docker and Nx.Host from source, both gone when the block ends."""

    def __init__(self):
        self.password = "Aa1" + secrets.token_hex(12)
        hidden.append(self.password)
        self.database_password = secrets.token_hex(16)
        self.host = None

    def __enter__(self):
        try:
            self._start()
        except BaseException:
            self.__exit__()
            raise
        return self

    def _start(self):
        subprocess.run(["docker", "rm", "-f", DATABASE_CONTAINER], capture_output=True)
        # The password goes through the environment, so that no command line holds it.
        subprocess.run(
            ["docker", "run", "-d", "--name", DATABASE_CONTAINER, "-e", "POSTGRES_PASSWORD", "-e", "POSTGRES_DB=nx",
             "-p", f"127.0.0.1:{DATABASE_PORT}:5432", "postgres:18-alpine"],
            check=True, capture_output=True, env={**os.environ, "POSTGRES_PASSWORD": self.database_password})
        self._wait("PostgreSQL", lambda: subprocess.run(
            ["docker", "exec", DATABASE_CONTAINER, "pg_isready", "-h", "127.0.0.1", "-U", "postgres"],
            capture_output=True).returncode == 0)
        work = tempfile.mkdtemp()
        built = subprocess.run(
            ["dotnet", "build", os.path.join(ROOT, "server", "Nx.Host", "Nx.Host.csproj"), "-c", "Release",
             "-o", os.path.join(work, "host")], capture_output=True, text=True, timeout=600)
        if built.returncode != 0:
            print(built.stdout[-6000:], flush=True)
            raise Stop("Nx.Host does not build")
        environment = {
            **os.environ,
            "NALIX_BASE_PATH": os.path.join(work, "nalix"),
            "NX_ENVIRONMENT": "Development",
            "NX_CERT_PATH": os.path.join(work, "host.cert"),
            "NX_AUTO_MIGRATE": "true",
            "NX_WS_HOST": "127.0.0.1",
            "NX_WS_PORT": str(HOST_PORT),
            "NX_POSTGRES_CONNECTION_STRING":
                f"Host=127.0.0.1;Port={DATABASE_PORT};Database=nx;Username=postgres;Password={self.database_password}",
            "NX_BOOTSTRAP_ORGANIZATION_SLUG": ORGANIZATION,
            "NX_BOOTSTRAP_ORGANIZATION_NAME": "NxCheck",
            "NX_BOOTSTRAP_OWNER_EMAIL": EMAIL,
            "NX_BOOTSTRAP_OWNER_NAME": "Owner",
            "NX_BOOTSTRAP_OWNER_PASSWORD": self.password,
        }
        with open(os.path.join(OUT, "host.log"), "wb") as log:
            self.host = subprocess.Popen(["dotnet", os.path.join(work, "host", "Nx.Host.dll")],
                                         stdout=log, stderr=subprocess.STDOUT, env=environment)
        self._wait("Nx.Host", self._listening)

    def _listening(self):
        if self.host.poll() is not None:
            raise Stop("Nx.Host ended; see host.log")
        with socket.socket() as probe:
            return probe.connect_ex(("127.0.0.1", HOST_PORT)) == 0

    def _wait(self, what, ready):
        end = time.time() + 180
        while not ready():
            if time.time() > end:
                raise Stop(f"{what} did not start")
            time.sleep(2)

    def __exit__(self, *_):
        if self.host is not None:
            self.host.terminate()
            try:
                self.host.wait(30)
            except subprocess.TimeoutExpired:
                self.host.kill()
            self.host = None
        subprocess.run(["docker", "rm", "-f", DATABASE_CONTAINER], capture_output=True)


def keep_logs():
    with open(os.path.join(OUT, "logcat.txt"), "wb") as file:
        file.write(adb("logcat", "-d", binary=True))


def main():
    if len(sys.argv) != 2 or not os.path.isfile(sys.argv[1]):
        sys.exit("usage: android-emulator-signin.py <apk>")
    os.makedirs(OUT, exist_ok=True)
    try:
        with Server() as server:
            try:
                flow(sys.argv[1], server.password)
            finally:
                keep_logs()
    except Stop as stop:
        print(f"::error::Android sign-in check: {stop}. Screenshots and logs: {OUT}", flush=True)
        sys.exit(1)
    print("Android sign-in check passed", flush=True)


if __name__ == "__main__":
    main()
