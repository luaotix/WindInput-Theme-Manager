"""仅在右侧需要显示时即时渲染。隔离客户端只处理固定测试码，不接收试打文字。"""
import base64
from contextlib import contextmanager, redirect_stdout
from itertools import chain, count
from pathlib import Path
import json
import re
import struct
import subprocess
import sys
import time
import tomllib
from zipfile import ZipFile, ZIP_DEFLATED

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


def read_png(proc):
    proc.stdin.flush()
    size, = struct.unpack("<i", proc.stdout.read(4))
    image = proc.stdout.read(size)
    if len(image) != size or not image.startswith(b"\x89PNG\r\n\x1a\n"):
        raise RuntimeError("候选窗采集失败")
    return image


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
    return read_png(proc)


# 状态、通知和菜单的字号由清风单独决定，候选字号只控制候选提示。
# 只派生隔离测试的显示节点，保持日用主题和安装目录不变。
PANELS = ("menu", "status", "tooltip", "toast")
WHITE = re.compile(r"#[0-9a-fA-F]{6}([0-9a-fA-F]{2})?")


def inline_value(value):
    # 这里写入的是已解析的 TOML 子集，所有键名和字符串都重新转义。
    if isinstance(value, dict):
        return "{" + ", ".join(json.dumps(k, ensure_ascii=False) + "=" + inline_value(v)
                                for k, v in value.items()) + "}"
    if isinstance(value, list):
        return "[" + ", ".join(map(inline_value, value)) + "]"
    return json.dumps(value, ensure_ascii=False, allow_nan=False)


def white_mask(value):
    if isinstance(value, dict):
        return {k: white_mask(v) for k, v in value.items()}
    if isinstance(value, list):
        return list(map(white_mask, value))
    if isinstance(value, str) and (match := WHITE.fullmatch(value)):
        return "#FFFFFF" + (match[1] or "")
    return value


def panel_themes(client, proc, item, badge=False):
    from copy import deepcopy
    from theme_package import asset_file, check_path
    from tempfile import TemporaryDirectory
    builtins = client.root / "data" / "themes"
    folder = client.root / "userdata" / "themes" / ("sample-" + item["revision"])
    if item["builtin"]:
        check_path(item["key"])
        folder = builtins / item["key"]
        if folder.resolve().parent != builtins.resolve():
            raise ValueError("内置主题路径无效")
    source = tomllib.loads((folder / "theme.toml").read_text("utf-8-sig"))
    base = source.get("base", "_base")
    colors = {}
    for theme in ("_base", "_qingfeng") if base == "_qingfeng" else ("_base",):
        colors.update(tomllib.loads((builtins / theme / "theme.toml").read_text("utf-8-sig"))["colors"])
    colors.update(source.get("colors", {}))
    config = dict(base=base, meta=dict(name="WTM 预览", author="WTM", version="1.0.0"), colors=colors)
    assets = {}

    def prepare(node):
        if isinstance(node, list):
            return list(map(prepare, node))
        if not isinstance(node, dict):
            return node
        result = {}
        for k, v in node.items():
            if k == "ref" and isinstance(v, str):
                v = source.get("resources", {}).get(v, v)
                if isinstance(v, str) and v.startswith("assets/"):
                    check_path(v)
                    path = asset_file(folder, v)
                    if not 0 < path.stat().st_size <= 32 * 1024 * 1024:
                        raise ValueError("辅助窗口素材尺寸无效")
                    data = path.read_bytes()
                    filename = f"assets/part{len(assets)}"
                    if path.suffix.lower() == ".svg":
                        # 矢量图由清风绘制，保留原有透明属性。
                        mask = re.sub(rb"#[0-9a-fA-F]{6}\b", b"#ffffff", data)
                        filename += ".svg"
                    else:
                        proc.stdin.write(struct.pack("<ii", -3, len(data)))
                        proc.stdin.write(data)
                        mask = read_png(proc)
                        filename += path.suffix
                    assets[filename] = (data, mask)
                    v = filename
            result[k] = prepare(v)
        return result

    sections = ("window", "mode_label", "preedit_bar", "behavior") if badge else (*PANELS, "behavior")
    for name in sections:
        if name in source:
            config[name] = prepare(source[name])
    if badge:
        passes = [config, white_mask(config)]
    else:
        # 先采原始大小的底图和蒙版。字单独采，原字号确定位置，大字号提供笔画细节。
        background = deepcopy(config)
        text = deepcopy(config)
        text.pop("menu", None)
        for name in ("status", "tooltip", "toast"):
            bg = background.setdefault(name, {})
            bg["color"] = "transparent"
            if name == "tooltip":
                roles = set(bg.get("roles", {})) | {"full_text", "code_source", "word_code", "readings"}
                bg["roles"] = dict.fromkeys(roles, "transparent")
            fg = text.setdefault(name, {})
            fg.update(background="transparent", border=dict(color="transparent", width=0),
                      shadow=dict(color="transparent", blur=0, offset=[0, 0]), layers=[])
        native = white_mask(text)
        for name in ("status", "tooltip", "toast"):
            text[name]["font_size"] = 2 * text[name].get("font_size", 0) + 28
        passes = [background, white_mask(background), native, text, white_mask(text)]
        for layer in passes[2:]:
            for name in ("status", "tooltip", "toast"):
                layer[name]["background"] = "#000000"

    result = []
    with TemporaryDirectory(dir=client.root / "tmp") as tmp:
        work = Path(tmp)
        (work / "assets").mkdir()
        for i, obj in enumerate(passes):
            if i < 2:
                for filename, pair in assets.items():
                    (work / filename).write_bytes(pair[i])
            key = f"{'badge' if badge else 'panel'}-{i}-{item['revision']}"
            package = work / (key + ".wtheme")
            raw = "\n".join(k + " = " + inline_value(v) for k, v in obj.items()).encode("utf-8")
            write_package(work, obj, raw, package)
            client.cli("theme", "import", str(package), "--id", key)
            result.append(key)
    return result


class Sampler:
    def __init__(self, client, desk, pipe, proc):
        self.client = client
        self.desk, self.pipe, self.proc = desk, pipe, proc
        self.sequence = count(1)
        self.caret = struct.pack("<iiiii", 40, 115, 24, 40, 115)
        self.settings = {}
        self.imported = set()
        self.mattes = {}
        self.panels = {}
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

    def snapshot(self, kind, matte=False):
        self.find(kind)
        time.sleep(.065 if matte and kind in ('Toast', 'Tooltip') else .16)
        hwnd, rect = self.find(kind)
        if matte:
            w, h = rect.right - rect.left, rect.bottom - rect.top
            if not (0 < w <= 8192 and 0 < h <= 8192 and w * h <= 12_000_000):
                return None
            return windows.capture_bgra(hwnd, rect)
        return png_from_windows(self.proc, {kind: (hwnd, rect)})

    def menu(self, matte=False):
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
            return self.snapshot("PopupMenu", matte)
        finally:
            self.post(popup, 0x204, 10, 10, 2)
            time.sleep(.09)

    def matte_themes(self, item):
        # 只改隔离实例内的临时副本。底片放在窗框和已有装饰之后，由清风自己完成缩放、叠色。
        layout = item["layout"]
        cache_key = (item["revision"], layout)
        if cache_key in self.mattes:
            return self.mattes[cache_key]
        self.mattes[cache_key] = None
        folder = self.client.root / "userdata" / "themes" / ("sample-" + item["revision"])
        raw = (folder / "theme.toml").read_bytes()
        config = tomllib.loads(raw.decode("utf-8-sig"))
        skin = config.get("skin", {})
        section = skin.get(layout, {})
        decor = section.get("decor", [])
        if not section.get("frame") or not isinstance(decor, list):
            return None
        order = min([0] + [int(d.get("z", 0)) for d in decor]) - 1
        density = float(skin.get("density", 1))
        if not 0 < density <= 16:
            return None
        width, height = (1080, 560) if layout == "horizontal" else (620, 950)
        path = "assets/wtm-matte-" + item["revision"] + ".png"
        extra = f"""
[[skin.{layout}.decor]]
image = "{path}"
anchor = "frame.center"
pivot = "center"
size = [{round(width*density)}, {round(height*density)}]
hit = "block"
z = {order}
"""
        tmp = self.client.root / "tmp"
        result = []
        for value in (0, 255):
            key = f"matte-{layout[0]}-{value}-{item['revision']}"
            package = tmp / (key + ".wtheme")
            tile = tmp / (key + ".png")
            try:
                write_package(folder, config, raw + extra.encode(), package)
                windows.save_png(tile, 16, 16, bytes([value]) * (16 * 16 * 3))
                with ZipFile(package, "a", ZIP_DEFLATED) as archive:
                    archive.write(tile, path)
                self.client.cli("theme", "import", str(package), "--id", key)
                result.append(key)
            finally:
                package.unlink(missing_ok=True)
                tile.unlink(missing_ok=True)
        self.mattes[cache_key] = result
        return result

    def panel(self, item):
        badge = item["mode"] == "mode_label"
        rev = (item["revision"], badge)
        if rev not in self.panels:
            self.select(item)
            self.panels[rev] = None
            self.panels[rev] = panel_themes(self.client, self.proc, item, badge)
        keys = self.panels[rev]
        if not keys:
            return None
        text = item["mode"] in ("status", "tooltip", "toast")
        layers = [self.capture_one(dict(item, builtin=True, key=k), matte=True) for k in (keys if text else keys[:2])]
        if not all(layers):
            return None
        w, h = layers[0][:2]
        if any(layer[:2] != (w, h) for layer in layers[1:3]):
            return None
        if text and (layers[3][:2] != layers[4][:2] or max(w, h)>4096 or w*h>3000000):
            return None
        self.proc.stdin.write(struct.pack("<iii", -4 if text else -2, w, h))
        for i, (width, height, data) in enumerate(layers):
            if i == 3:
                self.proc.stdin.write(struct.pack("<ii", width, height))
            self.proc.stdin.write(data)
        self.proc.stdin.flush()
        if self.proc.stdout.read(1) == b"\x01":
            return read_png(self.proc)

    def capture(self, item):
        if item["mode"] == "mode_label":
            item = dict(item, size=min(item.get("size", 28) * 2, 72))
        if item["mode"] in PANELS or (item["mode"] == "mode_label" and item["builtin"]):
            try:
                image = self.panel(item)
                if image:
                    return image
            except (ValueError, KeyError, TypeError, AttributeError, OverflowError, OSError, RuntimeError, subprocess.SubprocessError):
                self.settings.clear()
            return self.capture_one(item)
        if not item["builtin"] and item["mode"] in (*MODES, "expanded", "mode_label"):
            if (item["revision"], item["layout"]) not in self.mattes:
                self.select(item)
            try:
                keys = self.matte_themes(item)
                if not keys and item["mode"] == "mode_label":
                    return self.panel(item) or self.capture_one(item)
                if keys:
                    pair = [self.capture_one(dict(item, builtin=True, key=k), matte=True) for k in keys]
                    if all(pair) and pair[0][:2] == pair[1][:2]:
                        w, h, black = pair[0]
                        self.proc.stdin.write(struct.pack("<iii", -1, w, h))
                        self.proc.stdin.write(black)
                        self.proc.stdin.write(pair[1][2])
                        self.proc.stdin.flush()
                        if self.proc.stdout.read(1) == b"\x01":
                            return read_png(self.proc)
            except (ValueError, KeyError, TypeError, AttributeError, OverflowError, OSError, RuntimeError, subprocess.SubprocessError):
                # 不支持底片的主题仍用原始窗口。合成失败时不猜测透明度。
                self.settings.clear()
        return self.capture_one(item)

    def capture_one(self, item, matte=False):
        mode = item["mode"]
        self.select(item)
        if mode == "menu":
            return self.menu(matte)
        if mode == "toolbar":
            key = item["key"] if item["builtin"] else "sample-" + item["revision"]
            result = self.client.rpc("theme.renderPreview", dict(name=key, style=item["style"],
                layout="horizontal", inline=True, kind="toolbar", scale=4))
            return base64.b64decode(result["png"], validate=True)
        if mode == "toast":
            self.client.cli("ui", "toast", "已切换到中文输入", "--kind", "info", "--ms", "850")
            return self.snapshot("Toast", matte)
        if mode == "status":
            self.client.cli("ime", "set", "cn-en", "en")
            time.sleep(.12)
            self.client.cli("ime", "set", "cn-en", "zh")
            return self.snapshot("StatusTip", matte)
        if mode not in (*MODES, "expanded", "tooltip", "mode_label"):
            raise ValueError("无效的预览场景")
        try:
            if mode == "mode_label":
                self.send(0x75)  # F6，输入首码后徽标便会消失。
            else:
                for ch in ("HAO" if mode == "tooltip" else "SHI"):
                    self.send(ord(ch))
            time.sleep(.1)
            _, original = self.find("Candidate")
            if mode == "tooltip":
                windows.message(self.pipe, 0x020E, struct.pack("<i", 0))
                return self.snapshot("Tooltip", matte)
            if mode == "expanded":
                self.send(0x22)
                time.sleep(.14)
            for _ in range(14):
                layers = windows.visible_candidates(self.desk, self.client.pid)
                if "WindInputCandidate" in layers:
                    current = layers["WindInputCandidate"][1]
                    if mode == "expanded" and not matte and current.bottom - current.top <= original.bottom - original.top:
                        time.sleep(.05)
                        continue
                    if matte:
                        if len(layers) != 1:
                            return None
                        w, h = current.right - current.left, current.bottom - current.top
                        if max(w, h) > 8192 or w * h > 12_000_000:
                            return None
                        return windows.capture_bgra(*layers["WindInputCandidate"])
                    return png_from_windows(self.proc, layers)
                time.sleep(.05)
            raise RuntimeError("隔离清风没有显示候选窗")
        finally:
            if mode in ("expanded", "mode_label"):
                self.send(0x1b)
            self.send(0x1b)
            time.sleep(.015)


def main():
    # The parent attaches this process to a private job before sending the
    # first request. Do not start either child if setup fails or the host exits.
    first = sys.stdin.readline()
    if not first:
        return
    # 仅写入隔离客户端的临时配置。空编码时由清风绘制 mode_label，无需个人拆字码表。
    harness.CONFIG += """
[keys.key_actions]
f6 = "mix:badge"
[[schema.mix_modes]]
candidate_layout = "horizontal"
free_input = "off"
id = "badge"
members = ["wubi86"]
name = "测试拆字"
short_name = "拆"
"""
    with harness.isolated_client() as client, encoder() as proc:
        with windows.isolated_desktop(client.desktop) as desk, windows.composition_pipe(client.pid) as pipe:
            sampler = Sampler(client, desk, pipe, proc)
            for line in chain((first,), sys.stdin):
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
