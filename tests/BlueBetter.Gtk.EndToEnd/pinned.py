"""Drives the app on Sway with a real Waybar: the protocols Hyprland also uses. Needs test.sh. Usage: pinned.py <app>"""
import glob
import importlib
import os
import pathlib
import shutil
import subprocess
import sys
import time

APP = sys.argv[1]
TRAY = (984, 15)
INSIDE, OUTSIDE = (760, 600), (200, 400)
LEFT_BUTTON = 0x110
runtime = os.environ["XDG_RUNTIME_DIR"]
home = pathlib.Path.home()
failed = []


def check(name, is_true):
    print(f"[{'PASS' if is_true else 'FAIL'}] {name}", flush=True)
    failed.extend([] if is_true else [name])


def until(condition, limit=15):
    end = time.monotonic() + limit
    while not condition() and time.monotonic() < end:
        time.sleep(0.2)
    return condition()


def is_drawn(place):
    shot = subprocess.run(["grim", "-t", "ppm", "-g", "%d,%d 1x1" % place, "-"], capture_output=True, check=True)
    return shot.stdout[-3:] != b"\0\0\0"


def is_open():
    return is_drawn(INSIDE) and not is_drawn(OUTSIDE)


def is_closed():
    return not is_drawn(INSIDE)


def sockets():
    return [p for p in glob.glob(f"{runtime}/wayland-*") if not p.endswith(".lock")]


def log_text():
    return "".join(p.read_text() for p in (home / ".local/share/BlueBetter/logs").glob("*.log"))


class Pointer:
    """Headless Sway has no mouse."""

    def __init__(self):
        xml = ["/usr/share/wayland/wayland.xml", "/usr/share/wlr-protocols/unstable/wlr-virtual-pointer-unstable-v1.xml"]
        subprocess.run([sys.executable, "-m", "pywayland.scanner", "-i", *xml, "-o", f"{runtime}/pointer_protocol"],
                       check=True, capture_output=True)
        pathlib.Path(runtime, "pointer_protocol", "__init__.py").touch()
        sys.path.insert(0, runtime)
        from pywayland.client import Display
        manager = importlib.import_module("pointer_protocol.wlr_virtual_pointer_unstable_v1").ZwlrVirtualPointerManagerV1
        seat = importlib.import_module("pointer_protocol.wayland").WlSeat
        wanted, self.found = {"zwlr_virtual_pointer_manager_v1": manager, "wl_seat": seat}, {}

        def on_global(registry, number, name, version):
            if name in wanted:
                self.found[name] = registry.bind(number, wanted[name], 1)

        self.display = Display()
        self.display.connect()
        self.registry = self.display.get_registry()
        self.registry.dispatcher["global"] = on_global
        self.display.roundtrip()
        self.device = self.found["zwlr_virtual_pointer_manager_v1"].create_virtual_pointer(self.found["wl_seat"])
        self.display.roundtrip()

    def send(self, request, *arguments):
        request(int(time.monotonic() * 1000) & 0xFFFFFFFF, *arguments)
        self.device.frame()
        self.display.roundtrip()

    def move(self, place):
        self.send(self.device.motion_absolute, *place, 1000, 800)
        time.sleep(1)

    def click(self, place):
        self.move(place)
        for state in (1, 0):
            self.send(self.device.button, LEFT_BUTTON, state)
            time.sleep(0.1)


os.environ.pop("DISPLAY", None)
fake = subprocess.Popen([sys.executable, pathlib.Path(__file__).parents[1] / "BlueBetter.Linux.Tests" / "fake_bluez.py"],
                        stdout=subprocess.PIPE)
fake.stdout.readline()
(home / ".config/waybar").mkdir(parents=True)
(home / ".config/waybar/config").write_text(
    '{"position": "top", "height": 30, "modules-right": ["tray"], "tray": {"icon-size": 22, "spacing": 8}}')
(home / ".config/waybar/style.css").write_text("* { font-size: 13px; }")
(home / "sway").write_text("output HEADLESS-1 resolution 1000x800\nfocus_follows_mouse yes\nexec waybar\n")
# The packaged binary asks for a capability that containers do not grant.
sway = shutil.copy("/usr/bin/sway", f"{runtime}/sway")
headless = {"WLR_BACKENDS": "headless", "WLR_RENDERER": "pixman", "WLR_LIBINPUT_NO_DEVICES": "1"}
log = open(f"{runtime}/sway.log", "w")
pointer = None
running = [fake, subprocess.Popen([sway, "--unsupported-gpu", "-c", home / "sway"],
                                  env={**os.environ, **headless}, stdout=log, stderr=log)]
try:
    if not until(sockets):
        raise SystemExit(pathlib.Path(log.name).read_text())
    os.environ["WAYLAND_DISPLAY"] = os.path.basename(sockets()[0])
    os.environ.update(GSK_RENDERER="cairo", LIBGL_ALWAYS_SOFTWARE="1", WEBKIT_DISABLE_COMPOSITING_MODE="1",
                      WEBKIT_DISABLE_SANDBOX_THIS_IS_DANGEROUS="1")
    pointer = Pointer()
    check("the bar is up and the panel is not", until(lambda: is_drawn((500, 15))) and is_closed())

    app = subprocess.Popen([APP], stderr=subprocess.DEVNULL)
    running.append(app)
    check("opens pinned to the right", until(is_open))
    time.sleep(2)
    check("below the bar, with a margin",
          not is_drawn((760, 34)) and not is_drawn((996, 400)) and is_drawn((988, 400)))
    children = subprocess.run(["pgrep", "-P", str(app.pid)], capture_output=True, text=True).stdout.split()
    inherited = [c for c in children if b"LD_PRELOAD" in pathlib.Path(f"/proc/{c}/environ").read_bytes()]
    check("its children do not inherit the preload", bool(children) and not inherited)

    pointer.move(INSIDE)
    pointer.move(OUTSIDE)
    check("moving the mouse away does not close it", is_open())
    pointer.click(TRAY)
    check("the Waybar icon closes it", until(is_closed))
    pointer.click(TRAY)
    check("and opens it", until(is_open))
    subprocess.run([APP, "--toggle"], check=True, timeout=20)
    check("the shortcut closes it", until(is_closed))
    subprocess.run([APP, "--toggle"], check=True, timeout=20)
    check("and opens it again", until(is_open))
    pointer.click(INSIDE)
    subprocess.run(["wtype", "-s", "600", "-k", "Escape"], check=True)
    check("Esc closes it", until(is_closed))
    app.terminate()
    app.wait(10)

    for library in glob.glob("/usr/lib/libgtk4-layer-shell.so*"):
        os.rename(library, library.replace("libgtk4", "away-libgtk4"))
    running.append(subprocess.Popen([APP], stderr=subprocess.DEVNULL))
    check("without the library it is a plain window",
          until(lambda: "corner: false" in log_text()) and until(lambda: is_drawn((500, 400))))
finally:
    # Before the compositor goes: the client library crashes when its server is gone.
    if pointer is not None:
        pointer.display.disconnect()
    for process in running:
        process.kill()

print(len(failed), "failed", failed)
sys.exit(len(failed) > 0)
