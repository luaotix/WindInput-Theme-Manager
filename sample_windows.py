"""仅在右侧需要显示时即时渲染。隔离客户端只处理固定测试码，不接收试打文字。"""
import base64
from contextlib import contextmanager, redirect_stdout
from itertools import count
import json
import re
import struct
import subprocess
import sys
import time
import tomllib

from examples import ROOT, MODES
from wind import PROJECT, USER_THEMES, installed_path

sys.path.insert(0, str(PROJECT / "tools"))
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
        overlay = None if hwnd == layers["WindInputCandidate"][0] else hwnd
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
            source = installed_path(USER_THEMES, key)
            key = "sample-" + item["revision"]
            if key not in self.imported:
                raw = (source / "theme.toml").read_bytes()
                package = self.client.root / "tmp" / (item["revision"] + ".wtheme")
                try:
                    write_package(source, tomllib.loads(raw.decode("utf-8-sig")), raw, package)
                    self.client.cli("theme", "import", str(package), "--id", key)
                finally:
                    package.unlink(missing_ok=True)
                self.imported.add(key)
        values = {
            "candidate.font_size": 28, "candidate.per_page": 5,
            "candidate.shadow": "off", "candidate.pager_in_preedit": True,
            "theme.animation": False, "candidate.layout": item["layout"],
            "theme.style": item["style"], "theme.name": key,
            "candidate.preedit_display": item["mode"],
        }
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

    def capture(self, item):
        if item["mode"] not in MODES:
            raise ValueError("无效的编码位置")
        self.select(item)
        try:
            for ch in "SHI":
                self.send(ord(ch))
            time.sleep(.075)
            for _ in range(14):
                layers = windows.visible_candidates(self.desk, self.client.pid)
                if "WindInputCandidate" in layers:
                    return png_from_windows(self.proc, layers)
                time.sleep(.05)
            raise RuntimeError("隔离清风没有显示候选窗")
        finally:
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
