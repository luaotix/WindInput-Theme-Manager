"""仅在右侧需要显示时即时渲染。隔离客户端只处理固定测试码，不接收试打文字。"""
import base64
from contextlib import contextmanager, redirect_stdout
from itertools import count
from pathlib import Path
import json
import re
import struct
import subprocess
import sys
import time
import tomllib

ROOT = Path(__file__).resolve().parent
TOOLS = ROOT / "preview-tools.txt"
MODES = ("candidate_top", "candidate_inline", "app_inline")
sys.path.insert(0, TOOLS.read_text(encoding="utf-8-sig").strip() if TOOLS.exists()
                else str(ROOT.parents[1] / "tools"))
import isolated_theme_test as harness
import isolated_windows as windows
from theme_package import write_package

point_window = windows.bind(windows.U, "WindowFromPoint", windows.W.HWND, windows.W.POINT)
black_run = re.compile(b"(?:\x00\x00\x00\xff)+")


def clear_background(rect, width, height, pixels, overlay=None):
    # 部分系统的 PrintWindow 会把透明区合成到纯黑上，并把整层的 alpha 置为 255。
    # 装饰窗透明处命中的是下方主窗。判断当前层的归属，避免把整块装饰窗涂黑。
    if pixels[3::4].count(255) != width * height or b"\x00\x00\x00\xff" not in pixels:
        return pixels
    result = bytearray(pixels)
    stride = 4 * width
    def belongs(x, y):
        owner = point_window(windows.W.POINT(x, y))
        return owner == overlay if overlay else bool(owner)

    for y in range(height):
        offset = y * stride
        for run in black_run.finditer(pixels, offset, offset + stride):
            start, end = run.span()
            px = rect.left + (start - offset) // 4
            py = rect.top + y
            length = (end - start) // 4
            if not belongs(px, py) and (length == 1 or not belongs(px + length - 1, py)):
                result[start + 3:end:4] = bytes(length)
            elif length > 1:
                for i in range(length):
                    if not belongs(px + i, py):
                        result[start + i * 4 + 3] = 0
    return result


@contextmanager
def encoder():
    with subprocess.Popen([ROOT / "desktop" / "SceneEncoder.exe"], stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, creationflags=subprocess.CREATE_NO_WINDOW) as process:
        try:
            yield process
        finally:
            process.stdin.close()


def png_from_windows(proc, layers):
    entries = list(reversed(layers.values()))
    left = min(r.left for _, r in entries)
    top = min(r.top for _, r in entries)
    width = max(r.right for _, r in entries) - left
    height = max(r.bottom for _, r in entries) - top
    proc.stdin.write(struct.pack("<iii", len(entries), width, height))
    for hwnd, r in entries:
        w, h, pixels = windows.capture_bgra(hwnd, r)
        proc.stdin.write(struct.pack("<iiii", r.left - left, r.top - top, w, h))
        # 提示窗下方常有候选窗，透明边角必须按本窗句柄判断。
        overlay = None if "WindInputCandidate" in layers and hwnd == layers["WindInputCandidate"][0] else hwnd
        proc.stdin.write(clear_background(r, w, h, pixels, overlay))
    proc.stdin.flush()
    size, = struct.unpack("<i", proc.stdout.read(4))
    image = proc.stdout.read(size)
    if len(image) != size or not image.startswith(b"\x89PNG\r\n\x1a\n"):
        raise RuntimeError("候选窗采集失败")
    return image


class Sampler:
    def __init__(self, client, desk, pipe, proc):
        self.client = client
        self.desk, self.pipe, self.proc = desk, pipe, proc
        self.sequence = count(1)
        self.caret = struct.pack("<iiiii", 40, 115, 24, 40, 115)
        self.settings = {}
        self.imported = set()
        client.rpc("schema.setActive", {"id": "pinyin"})
        client.cli("ime", "set", "cn-en", "zh")
        windows.message(pipe, 0x0201, self.caret + struct.pack("<QQBBB", 1, 0, 0, 0, 1))

    def select(self, item):
        key = item["key"]
        if not item["builtin"]:
            if not re.fullmatch("[0-9a-f]{24}", item["revision"]):
                raise ValueError("主题版本无效")
            source = Path(item["source"])
            key = "sample-" + item["revision"]
            if key not in self.imported:
                package = self.client.root / "tmp" / (item["revision"] + ".wtheme")
                try:
                    if source.is_dir():
                        raw = (source / "theme.toml").read_bytes()
                        write_package(source, tomllib.loads(raw.decode("utf-8-sig")), raw, package)
                    elif source.suffix.lower() != ".wtheme":
                        raise ValueError("主题源文件不可用")
                    self.client.cli("theme", "import", str(package if source.is_dir() else source), "--id", key)
                finally:
                    package.unlink(missing_ok=True)
                self.imported.add(key)
        values = {
            "candidate.font_size": item.get("size", 28), "candidate.per_page": item.get("count", 5),
            "candidate.grid_expand": True, "candidate.grid_expand_advance": False,
            "tooltip.enabled": True, "tooltip.delay": 200,
            "status.enabled": True, "status.duration": 850,
            "toolbar.items": ["mode", "punct", "full_width", "s2t", "settings"],
            "toolbar.visible": True, "toolbar.hide_in_english": False,
            "candidate.shadow": "off", "candidate.pager_in_preedit": True,
            "theme.animation": False, "candidate.layout": item["layout"],
            "theme.style": item["style"], "theme.name": key,
            "candidate.preedit_display": item["mode"] if item["mode"] in MODES else "candidate_top",
        }
        if "family" in item:
            values.update({"font.family": item["family"], "font.weight": item["weight"]})
        changes = [dict(key="ui." + k, value=v) for k, v in values.items() if self.settings.get(k) != v]
        if not changes:
            return
        # 仅使用项目工具已验证 PID 的 dev 管道，日用清风不参与配置和输入。
        result = self.client.rpc("config.setItems", {"items": changes})
        if result.get("skipped") or result.get("needsRestart") or result.get("applied") != len(changes):
            self.settings.clear()
            raise RuntimeError("隔离清风未接受预览参数，请核对客户端版本。")
        if self.settings.get("theme.name") != key:
            if not any(line.lstrip().startswith("* " + key + " ") for line in self.client.cli("theme", "list").splitlines()):
                self.settings.clear()
                raise RuntimeError("未能在隔离实例选中该主题")
        self.settings = values

    def send(self, vk):
        windows.key(self.pipe, vk, next(self.sequence))
        windows.message(self.pipe, 0x0301, self.caret + struct.pack("<i", 1))

    def find(self, kind, timeout=1.4):
        u, c, w = windows.U, windows.C, windows.W
        found = []

        @windows.VISIT
        def visit(hwnd, _):
            pid = w.DWORD()
            u.GetWindowThreadProcessId(hwnd, c.byref(pid))
            if pid.value == self.client.pid and u.IsWindowVisible(hwnd):
                name, rect = c.create_unicode_buffer(128), w.RECT()
                u.GetClassNameW(hwnd, name, len(name))
                if name.value == "WindInput" + kind and u.GetWindowRect(hwnd, c.byref(rect)):
                    found.append((hwnd, rect))
            return True

        deadline = time.monotonic() + timeout
        while True:
            u.EnumDesktopWindows(self.desk, visit, 0)
            if found:
                return found[0]
            if time.monotonic() >= deadline:
                raise RuntimeError("隔离清风未显示 " + kind)
            time.sleep(.04)

    def post(self, hwnd, event, x=0, y=0, button=0):
        owner = windows.W.DWORD()
        windows.U.GetWindowThreadProcessId(hwnd, windows.C.byref(owner))
        if owner.value != self.client.pid or not windows.U.PostMessageW(hwnd, event, button, (y << 16) | x):
            raise RuntimeError("隔离窗口已关闭")

    def snapshot(self, kind):
        self.find(kind)
        time.sleep(.2)
        return png_from_windows(self.proc, {kind: self.find(kind)})

    def menu(self):
        self.client.cli("ime", "set", "toolbar", "on")
        hwnd, r = self.find("Toolbar")
        x = r.right - r.left - round(windows.U.GetDpiForWindow(hwnd) / 96 * 17)
        y = (r.bottom - r.top) // 2
        self.post(hwnd, 0x200, x, y)
        time.sleep(.08)
        self.post(hwnd, 0x201, x, y, 1)
        self.post(hwnd, 0x202, x, y)
        popup, _ = self.find("PopupMenu")
        try:
            return self.snapshot("PopupMenu")
        finally:
            self.post(popup, 0x204, 10, 10, 2)
            time.sleep(.09)

    def capture(self, item):
        mode = item["mode"]
        self.select(item)
        if mode == "menu":
            return self.menu()
        if mode == "toolbar":
            return self.snapshot("Toolbar")
        if mode == "toast":
            self.client.cli("ui", "toast", "已切换到中文输入", "--kind", "info", "--ms", "850")
            return self.snapshot("Toast")
        if mode == "status":
            self.client.cli("ime", "set", "cn-en", "en")
            time.sleep(.12)
            self.client.cli("ime", "set", "cn-en", "zh")
            return self.snapshot("StatusTip")
        if mode not in (*MODES, "expanded", "tooltip"):
            raise ValueError("无效的预览场景")
        try:
            for ch in ("HAO" if mode == "tooltip" else "SHI"):
                self.send(ord(ch))
            time.sleep(.1)
            _, original = self.find("Candidate")
            if mode == "tooltip":
                windows.message(self.pipe, 0x020E, struct.pack("<i", 0))
                return self.snapshot("Tooltip")
            if mode == "expanded":
                self.send(0x22)
                time.sleep(.14)
            for _ in range(14):
                layers = windows.visible_candidates(self.desk, self.client.pid)
                if "WindInputCandidate" in layers:
                    current = layers["WindInputCandidate"][1]
                    if mode == "expanded" and current.bottom - current.top <= original.bottom - original.top:
                        time.sleep(.05)
                        continue
                    return png_from_windows(self.proc, layers)
                time.sleep(.05)
            raise RuntimeError("隔离清风没有显示候选窗")
        finally:
            if mode == "expanded":
                self.send(0x1b)
            self.send(0x1b)
            time.sleep(.015)


def main():
    with harness.isolated_client() as client, encoder() as proc:
        with windows.isolated_desktop(client.desktop) as desk, windows.composition_pipe(client.pid) as pipe:
            sampler = Sampler(client, desk, pipe, proc)
            for line in sys.stdin:
                try:
                    frame = sampler.capture(json.loads(line))
                    answer = {"frame": "data:image/png;base64," + base64.b64encode(frame).decode("ascii")}
                except Exception as error:
                    answer = {"error": str(error)[:240] or "未能取得候选窗，请重试。"}
                print(json.dumps(answer), file=sys.__stdout__, flush=True)


if __name__ == "__main__":
    with redirect_stdout(sys.stderr):
        try:
            main()
        except (OSError, RuntimeError, subprocess.SubprocessError) as error:
            reason = str(error)
            if "已有一轮" in reason or "管道已被占用" in reason:
                reason = "隔离清风正用于另一项测试，稍后可重试。"
            print(json.dumps({"error": reason[:240]}), file=sys.__stdout__, flush=True)
