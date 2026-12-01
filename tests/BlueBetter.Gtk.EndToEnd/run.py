"""Drives the real Linux app, with fake Bluetooth and a real audio server. Runs through build/linux/test.sh."""

import base64
import json
import os
import pathlib
import re
import shutil
import signal
import socket
import struct
import subprocess
import sys
import time
import urllib.request

import dbus

HERE = pathlib.Path(__file__).parent
APP = sys.argv[1]
SHOTS = pathlib.Path(os.environ.get("SHOTS", "/tmp/shots"))
SHOTS.mkdir(parents=True, exist_ok=True)
PORT = 9222
HEADSET, MOUSE, NEARBY = "AA:BB:CC:00:00:01", "AA:BB:CC:00:00:02", "AA:BB:CC:00:00:03"
CONFIG = pathlib.Path(os.environ["HOME"]) / ".config"
DATA = pathlib.Path(os.environ["HOME"]) / ".local/share/BlueBetter"
failures = []


def check(name, ok, detail=""):
    print("[PASS]" if ok else "[FAIL]", name, detail, flush=True)
    if not ok:
        failures.append(name)


def until(condition, limit=12):
    end = time.time() + limit
    while time.time() < end:
        try:
            if condition():
                return True
        except Exception as error:
            last = error
        time.sleep(0.1)
    return False


def start(script):
    process = subprocess.Popen(["python3", str(script)], stdout=subprocess.PIPE, text=True)
    assert process.stdout.readline().strip() == "ready"
    return process


class Inspector:
    """Just enough of the WebKit inspector protocol to run JavaScript in the page."""

    def __init__(self):
        page = until_value(lambda: re.search(r"/socket/\d+/\d+/\w+", urllib.request.urlopen(f"http://127.0.0.1:{PORT}/", timeout=2).read().decode()))
        self.socket = socket.create_connection(("127.0.0.1", PORT), timeout=15)
        key = base64.b64encode(os.urandom(16)).decode()
        self.socket.sendall((f"GET {page.group(0)} HTTP/1.1\r\nHost: 127.0.0.1:{PORT}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                             f"Sec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n").encode())
        head = b""
        while b"\r\n\r\n" not in head:
            head += self.socket.recv(1)
        assert b" 101 " in head.split(b"\r\n")[0], head
        self.count = 0
        self.target = None
        while self.target is None:
            self.handle(json.loads(self.receive()))

    def handle(self, message):
        if message.get("method") == "Target.targetCreated" and message["params"]["targetInfo"]["type"] == "page":
            self.target = message["params"]["targetInfo"]["targetId"]
        elif message.get("method") == "Target.dispatchMessageFromTarget":
            return json.loads(message["params"]["message"])
        return None

    def send(self, text):
        data, mask = text.encode(), os.urandom(4)
        size = len(data)
        head = bytes([0x81]) + (bytes([0x80 | size]) if size < 126 else bytes([0xFE]) + struct.pack(">H", size) if size < 65536 else bytes([0xFF]) + struct.pack(">Q", size))
        self.socket.sendall(head + mask + bytes(b ^ mask[i % 4] for i, b in enumerate(data)))

    def read(self, size):
        data = b""
        while len(data) < size:
            part = self.socket.recv(size - len(data))
            assert part, "inspector closed"
            data += part
        return data

    def receive(self):
        payload = b""
        while True:
            first, second = self.read(2)
            size = second & 0x7F
            size = struct.unpack(">H", self.read(2))[0] if size == 126 else struct.unpack(">Q", self.read(8))[0] if size == 127 else size
            payload += self.read(size)
            if first & 0x80:
                return payload.decode()

    def js(self, expression):
        self.count += 1
        wanted = self.count
        inner = {"id": wanted, "method": "Runtime.evaluate", "params": {"expression": expression, "returnByValue": True}}
        self.send(json.dumps({"id": 100000 + wanted, "method": "Target.sendMessageToTarget", "params": {"targetId": self.target, "message": json.dumps(inner)}}))
        while True:
            reply = self.handle(json.loads(self.receive()))
            if reply and reply.get("id") == wanted:
                return reply["result"]["result"].get("value")


def until_value(read, limit=25):
    found = []

    def attempt():
        value = read()
        if value:
            found.append(value)
        return bool(value)

    assert until(attempt, limit), "nothing to inspect"
    return found[0]


def run_app(*arguments):
    environment = {**os.environ, "WEBKIT_INSPECTOR_HTTP_SERVER": f"127.0.0.1:{PORT}", "BLUEBETTER_INSPECT": "1",
                   "GDK_BACKEND": "x11", "GSK_RENDERER": "cairo", "LIBGL_ALWAYS_SOFTWARE": "1",
                   "WEBKIT_DISABLE_COMPOSITING_MODE": "1", "WEBKIT_DISABLE_SANDBOX_THIS_IS_DANGEROUS": "1"}
    return subprocess.Popen([APP, *arguments], env=environment)


def visible():
    found = subprocess.run(["xdotool", "search", "--onlyvisible", "--name", "^BlueBetter$"], capture_output=True, text=True).stdout.split()
    return found[0] if found else None


def shot(name):
    time.sleep(0.6)
    subprocess.run(["import", "-window", "root", str(SHOTS / f"{name}.png")], check=False)


def pactl(*arguments):
    return subprocess.run(["pactl", *arguments], capture_output=True, text=True, check=True).stdout.strip()


def log():
    return "".join(f.read_text() for f in sorted((DATA / "logs").glob("*.log")))


system, session = dbus.SystemBus(), dbus.SessionBus()
bluez = start(HERE.parent / "BlueBetter.Linux.Tests/fake_bluez.py")
tray = start(HERE / "fake_tray.py")
fake = dbus.Interface(system.get_object("org.bluez", "/org/bluez", introspect=False), "org.bluebetter.Fake")


def add(address, name, icon, paired, connected, nearby):
    fake.Add(address, name, icon, dbus.Boolean(paired), dbus.Boolean(connected), dbus.Boolean(nearby), signature="sssbbb")


add(HEADSET, "Aurora H1", "audio-headset", True, False, False)
add(MOUSE, "Swift Mouse", "input-mouse", True, True, False)
fake.Battery(MOUSE, dbus.Byte(15), signature="sy")
pactl("set-default-sink", "one")

app = run_app()
try:
    inspector = Inspector()
    js = inspector.js
    check("panel loads and reads the system", until(lambda: js("!!document.querySelector('.patchbay')"), 20))
    check("it is not the demo", not js("!!document.querySelector('.demo')"))
    window = visible()
    check("window is on screen", bool(window))
    text = js("document.body.innerText")
    check("devices, with battery", "Aurora H1" in text and "Battery at 15%" in text)
    check("a single cable, no calls", js("document.querySelectorAll('.plug').length") == 1 and "Calls" not in text)
    check("no button focused on open", js("document.activeElement.tagName") == "BODY")
    check("theme colors apply", js("getComputedStyle(document.body).backgroundColor") == "rgb(19, 35, 58)", js("getComputedStyle(document.body).backgroundColor"))
    check("font is served", js("[...document.fonts].some(f=>f.status==='loaded')"))
    shot("1-home-dark")

    js("[...document.querySelectorAll('.jack')].find(j=>j.ariaLabel.includes('Output two')).click()")
    check("switching output really switches it", until(lambda: pactl("get-default-sink") == "two"))
    check("and the panel confirms", until(lambda: js("[...document.querySelectorAll('.jack')].find(j=>j.ariaLabel.includes('Output two')).checked")))
    pactl("set-default-sink", "one")
    check("a change made elsewhere shows up", until(lambda: js("[...document.querySelectorAll('.jack')].find(j=>j.ariaLabel.includes('Output one')).checked")))

    js("document.querySelector('button[aria-label=\"Disconnect Swift Mouse\"]').click()")
    check("disconnects", until(lambda: fake.State(f"/org/bluez/hci0/dev_{MOUSE.replace(':', '_')}", "Connected", signature="ss") == "0"))
    check("and says so", until(lambda: js("!!document.querySelector('button[aria-label=\"Connect Swift Mouse\"]')")))
    js("document.querySelector('button[aria-label=\"Connect Swift Mouse\"]').click()")
    check("reconnects", until(lambda: js("!!document.querySelector('button[aria-label=\"Disconnect Swift Mouse\"]')")))

    js("[...document.querySelectorAll('[role=tab]')][1].click()")
    js("[...document.querySelectorAll('button')].find(b=>b.textContent==='Search').click()")
    add(NEARBY, "New Keyboard", "input-keyboard", False, False, True)
    fake.Mode(NEARBY, "confirm", signature="ss")
    check("search finds a device", until(lambda: js("!!document.querySelector('button[aria-label=\"Pair New Keyboard\"]')")))
    js("document.querySelector('button[aria-label=\"Pair New Keyboard\"]').click()")
    check("pairing asks to compare the code", until(lambda: js("document.querySelector('.pin')?.textContent") == "001234"))
    shot("2-pairing")
    js("[...document.querySelectorAll('button')].find(b=>b.textContent==='It matches').click()")
    check("pairs", until(lambda: js("!!document.querySelector('button[aria-label=\"Remove New Keyboard\"]')")))
    js("document.querySelector('button[aria-label=\"Remove New Keyboard\"]').click()")
    check("removing asks first", until(lambda: js("!!document.querySelector('.confirm')")) and "New Keyboard" in js("document.body.innerText"))
    js("document.querySelector('.confirm .action').click()")
    check("removes only that one", until(lambda: "New Keyboard" not in js("document.body.innerText")) and "Swift Mouse" in js("document.body.innerText"))

    for target in ("https://example.com/", "file:///etc/passwd", "bluebetter://elsewhere/index.html", "data:text/html,x"):
        js(f"location.href='{target}'")
        time.sleep(0.5)
        check("blocks leaving to " + target, js("location.origin+location.pathname") == "bluebetter://panel/index.html", js("location.href"))
    js("window.open('https://example.com/')")
    js("window.__r=[];for(const p of ['../appsettings.json','..%2f..%2f..%2f..%2fetc%2fpasswd','%2e%2e/%2e%2e/%2e%2e/%2e%2e/etc/passwd','//etc/passwd','nothing.js','../bluebetter.dll'])"
       "{const i=document.createElement('script');i.src='bluebetter://panel/'+p;i.onload=()=>__r.push('loaded '+p);i.onerror=()=>__r.push('refused');document.head.append(i)} 0")
    check("serves nothing outside the panel folder", until(lambda: js("__r.length") == 6) and set(json.loads(js("JSON.stringify(__r)"))) == {"refused"}, js("JSON.stringify(window.__r)"))
    check("exactly one window", len(subprocess.run(["xdotool", "search", "--onlyvisible", "--name", "BlueBetter|example"], capture_output=True, text=True).stdout.split()) == 1)
    js("window.webkit.messageHandlers.bluebetter.postMessage('{\"type\":\"eraseEverything\",\"requestId\":\"1\"}')")
    check("an invalid request does not take it down", until(lambda: "Invalid request" in log()) and app.poll() is None)

    js("[...document.querySelectorAll('[role=tab]')][2].click()")
    time.sleep(0.4)
    check("only settings that work here", "Hide in full screen" not in js("document.body.innerText") and "Calls color" not in js("document.body.innerText"))
    shot("3-customize")
    js("[...document.querySelectorAll('input[role=switch]')].find(i=>i.closest('label').textContent.includes('Start at login')).click()")
    entry = CONFIG / "autostart/bluebetter.desktop"
    check("start at login writes the entry", until(lambda: f'Exec="{APP}" --background' in entry.read_text()), entry.read_text() if entry.exists() else "")
    js("[...document.querySelectorAll('input[name=theme]')][1].click()")
    check("light theme applies and is saved", until(lambda: js("getComputedStyle(document.body).backgroundColor") == "rgb(246, 241, 230)")
          and until(lambda: json.loads((DATA / "preferences.json").read_text())["theme"] == "light"))
    js("[...document.querySelectorAll('[role=tab]')][0].click()")
    shot("4-home-light")

    item = until_value(lambda: next((str(n) for n in session.list_names() if n.startswith("org.kde.StatusNotifierItem")), None))
    icon = session.get_object(item, "/StatusNotifierItem", introspect=False)
    properties = dbus.Interface(icon, "org.freedesktop.DBus.Properties").GetAll("org.kde.StatusNotifierItem", signature="s")
    check("tray tooltip names the device", "Swift Mouse: 15%" in str(properties["ToolTip"][3]), str(properties["ToolTip"][3]))
    width, height, pixels = properties["IconPixmap"][0]
    pixels = bytes(pixels)
    (SHOTS / "icon.rgba").write_bytes(b"".join(pixels[i + 1:i + 4] + pixels[i:i + 1] for i in range(0, len(pixels), 4)))
    subprocess.run(["magick", "-size", f"{width}x{height}", "-depth", "8", f"rgba:{SHOTS}/icon.rgba", str(SHOTS / "icon.png")], check=False)
    red = bytes([255, 0xFF, 0x6B, 0x66])
    middle = (16 * int(width) + 17) * 4
    check("a low battery is drawn in red", pixels[middle:middle + 4] == red, pixels[middle:middle + 4].hex())
    number = [pixels[(y * int(width) + x) * 4:(y * int(width) + x) * 4 + 4] for y in range(38, 62) for x in range(int(width))]
    check("with the number drawn under it", number.count(red) > 100, number.count(red))

    activate = dbus.Interface(icon, "org.kde.StatusNotifierItem")
    activate.Activate(0, 0, signature="ii")
    check("clicking the icon hides the panel", until(lambda: visible() is None))
    activate.Activate(0, 0, signature="ii")
    check("and shows it again", until(lambda: visible() is not None))
    activate.Activate(0, 0, signature="ii")
    until(lambda: visible() is None)

    menu = dbus.Interface(session.get_object(item, "/MenuBar", introspect=False), "com.canonical.dbusmenu")
    revision, layout = menu.GetLayout(0, -1, dbus.Array([], signature="s"), signature="iias")
    labels = [str(child[1]["label"]) for child in layout[2]]
    check("menu lists Open and Exit", labels == ["Open BlueBetter", "Exit"], labels)
    menu.Event(1, "clicked", dbus.Int32(0), dbus.UInt32(0), signature="isvu")
    check("menu opens the panel", until(lambda: visible() is not None))

    subprocess.run(["xdotool", "windowfocus", visible(), "key", "Escape"], check=False)
    check("Esc hides the panel", until(lambda: visible() is None))

    second = run_app()
    check("a second launch exits", until(lambda: second.poll() == 0), second.poll())
    check("and opens the running one", until(lambda: visible() is not None))
    activate.Activate(0, 0, signature="ii")
    until(lambda: visible() is None)
    shortcut = run_app("--toggle")
    check("the shortcut opens the panel", until(lambda: shortcut.poll() == 0 and visible() is not None))
    shortcut = run_app("--toggle")
    check("and closes it", until(lambda: shortcut.poll() == 0 and visible() is None))
    quiet = run_app("--background")
    check("a second background launch exits quietly", until(lambda: quiet.poll() == 0) and visible() is None)

    tray.kill(); tray.wait()
    tray = start(HERE / "fake_tray.py")
    check("the icon comes back when the tray restarts", tray.stdout.readline().startswith("registered org.kde.StatusNotifierItem"))

    bluez.kill(); bluez.wait()
    activate.Activate(0, 0, signature="ii")
    check("survives bluetoothd going away", until(lambda: "No paired devices" in js("document.body.innerText")) and app.poll() is None)
    bluez = start(HERE.parent / "BlueBetter.Linux.Tests/fake_bluez.py")
    fake = dbus.Interface(system.get_object("org.bluez", "/org/bluez", introspect=False), "org.bluebetter.Fake")
    add(MOUSE, "Swift Mouse", "input-mouse", True, True, False)
    check("and coming back", until(lambda: "Swift Mouse" in js("document.body.innerText")))

    pactl("exit") if "PipeWire" not in pactl("info") else subprocess.run(["pkill", "-x", "pipewire-pulse"], check=False)
    js("[...document.querySelectorAll('[role=tab]')][0].click()")
    fake.Battery(MOUSE, dbus.Byte(80), signature="sy")
    check("without an audio server, Bluetooth still works", until(lambda: "Battery at 80%" in js("document.body.innerText")
          and "No active device" in js("document.body.innerText")))

    menu.Event(2, "clicked", dbus.Int32(0), dbus.UInt32(0), signature="isvu")
    check("menu exits cleanly", until(lambda: app.poll() == 0), app.poll())
    check("no unexpected errors in the log", not [l for l in log().splitlines() if "[FTL]" in l or ("[ERR]" in l and "Invalid request" not in l)],
          [l for l in log().splitlines() if "[FTL]" in l or "[ERR]" in l][:4])

    app = run_app("--background")
    time.sleep(4)
    check("starts hidden with the session", app.poll() is None and visible() is None)
    app.send_signal(signal.SIGTERM)
    until(lambda: app.poll() is not None)

    shutil.rmtree(CONFIG / "autostart", ignore_errors=True)
    blocked = subprocess.run([APP], env={**os.environ, "DBUS_SYSTEM_BUS_ADDRESS": "unix:path=/nowhere"}, capture_output=True, text=True, timeout=30)
    check("without a system bus it fails loudly", blocked.returncode == 1 and "BlueBetter ran into an error" in blocked.stderr, blocked.stderr[:120])
finally:
    for process in (app, tray, bluez):
        if process.poll() is None:
            process.kill()

print(f"\n{len(failures)} failed", failures)
if failures:
    print(log()[-3000:])
sys.exit(bool(failures))
