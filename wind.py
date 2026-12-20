"""清风连接层。导入导出走 CLI，卸载单独调用清风的主题删除接口。"""
import base64
import hashlib
import json
import os
from pathlib import Path
from queue import Queue, Empty
import re
import struct
import subprocess
import threading
import tomllib
import unicodedata
from wtm_data import PROFILE

ROOT = Path(__file__).resolve().parent
def machine_settings():
    try:
        value = json.loads((PROFILE / "machine.json").read_text("utf-8-sig"))
        return value if isinstance(value, dict) else {}
    except (OSError, ValueError):
        return {}

LOCAL = machine_settings()
PROGRAM = Path(os.environ.get("WTM_WIND") or LOCAL.get("program") or
               (Path(os.environ.get("ProgramFiles", "C:/Program Files")) / "WindInput/wind_input.exe"))
PROJECT = Path(LOCAL.get("project") or ROOT / "Workspace").resolve()
USER_THEMES = Path(LOCAL.get("user") or Path.home() / "AppData/Roaming/WindInput/themes")
PIPE = r"\\.\pipe\wind_input_ctrl"
ROW = re.compile(r"^\s*(\*?)\s*(.+?)\s+(内置|用户)\s+(.+?)\s*$")


def parse_list(output):
    items, selected = {}, []
    for line in output.splitlines():
        if not line.strip():
            continue
        match = ROW.fullmatch(line)
        if not match:
            raise ValueError("清风的主题列表格式已变化，请检查客户端版本。")
        star, key, source, label = match.groups()
        if key in items:
            raise ValueError("清风返回了重复的主题 ID。")
        items[key] = dict(name=key, display_name=label, builtin=source == "内置")
        if star:
            selected.append(key)
    if len(selected) != 1:
        raise ValueError("未能从清风在线列表确认当前主题。")
    return items, selected[0]


def _read_exact(stream, size):
    data = bytearray()
    while len(data) < size:
        part = stream.read(size - len(data))
        if not part:
            raise OSError("清风服务连接中断")
        data.extend(part)
    return data


def query(pipe, method, params):
    """管道有机会被正在退出的服务占用，设定读取期限，避免卡死窗口。"""
    if method not in ("theme.list", "theme.renderPreview"):
        raise ValueError("不支持的读取请求")
    return _exchange(pipe, method, params)


def _exchange(pipe, method, params, *, on_timeout=None):
    result = Queue()

    def worker():
        try:
            request = json.dumps(dict(version=1, id=1, method=method, params=params)).encode()
            frame = struct.pack(">I", len(request)) + request
            with open(pipe, "r+b", buffering=0) as stream:
                if stream.write(frame) != len(frame):
                    raise OSError("清风未接收完整请求")
                size, = struct.unpack(">I", _read_exact(stream, 4))
                if not 0 < size <= 16 * 1024**2:
                    raise ValueError("清风响应大小异常")
                response = json.loads(_read_exact(stream, size))
            if response.get("id") != 1 or response.get("error") or "result" not in response:
                raise ValueError(str(response.get("error") or "清风响应异常"))
            result.put(response["result"])
        except Exception as exc:
            result.put(exc)

    task = threading.Thread(target=worker, daemon=True)
    task.start()
    try:
        value = result.get(timeout=6)
    except Empty:
        if on_timeout:
            on_timeout(task)
        raise TimeoutError("清风服务响应超时") from None
    if isinstance(value, Exception):
        raise value
    return value


def slug(text):
    normalized = unicodedata.normalize("NFKD", text.casefold())
    return "".join(c for c in normalized if c.isalnum())


class Pinyin:
    def __init__(self, path):
        self.words = {}
        if path.exists():
            for line in path.read_text("utf-8-sig").splitlines():
                if line.startswith("U+") and ":" in line:
                    code, sounds = line.split(":", 1)
                    try:
                        char = chr(int(code[2:], 16))
                    except ValueError:
                        continue
                    self.words[char] = slug(sounds.split("#")[0].split(",")[0])

    def spell(self, text):
        words = [self.words.get(c, c) for c in text]
        return [slug("".join(words)), slug("".join(w[:1] for w in words))]


def installed_path(root, key):
    if not key or Path(key).name != key or key in (".", "..") or ":" in key:
        raise ValueError("主题 ID 不能解析为单个目录名")
    place = (root / key).resolve()
    if place.parent != root.resolve():
        raise ValueError("主题路径超出了安装目录")
    return place


def stage_of(mine, version, builtin=False):
    if builtin:
        return "builtin"
    if not mine:
        return "other"
    if not re.fullmatch(r"\d+\.\d+(?:\.\d+)?", version):
        return "unknown"
    if version == "1.0.0":
        return "first"
    if int(version.split(".")[0]) >= 1:
        return "release"
    return "candidate" if version.startswith("0.99.") else "draft"


def project_index(layout):
    projects = {}
    for role in ("archive", "projects"):
        for folder, files, dirs in layout.walk(role):
            if "theme.toml" not in files:
                continue
            file = folder/"theme.toml"
            try:
                if file.resolve() != file:
                    continue
                meta = tomllib.loads(file.read_text("utf-8-sig"))["meta"]
                key = meta["name"]
                if not isinstance(key, str) or not key.strip():
                    continue
                projects[key] = dict(path=layout.relative(folder), editable=role=="projects",
                                     shelved=role=="archive", version=str(meta.get("version", "")),
                                     description=meta.get("description",""), tags=meta.get("tags",""))
                dirs.clear()
            except (OSError, ValueError, KeyError, TypeError):
                continue
    return projects


def theme_name(label, author):
    """按显示名识别系列，主题名中的后续中点原样保留。"""
    parts = [part.strip() for part in label.split("·")]
    if len(parts) < 2 or not all(parts):
        return "", label
    by_author = parts[0].casefold() == author.strip().casefold()
    if len(parts) == 2:
        return ("" if by_author else parts[0]), parts[1]
    if by_author:
        return parts[1], label.split("·", 2)[2].strip()
    return "", label


def describe(row, root, pinyin, engine, *, folder=None, metadata=None):
    key = row["name"]
    label = row.get("display_name") or key
    config, modified = {}, 0
    stamp = hashlib.sha256((engine + key + str(row.get("version"))).encode())
    try:
        place = folder or installed_path(root, key)
        if folder is not None and place.is_file():
            # 仅有成品包时复用已读元数据，不能把整个 dist 当作单款工程。
            modified = place.stat().st_mtime_ns
            stamp.update(str(modified).encode())
        else:
            file = place / "theme.toml"
            raw = file.read_bytes()
            modified = file.stat().st_mtime_ns
            stamp.update(raw)
            config = tomllib.loads(raw.decode("utf-8-sig"))
            for asset in sorted((place / "assets").rglob("*")):
                info = asset.stat()
                stamp.update(f"{asset.name}:{info.st_size}:{info.st_mtime_ns}".encode())
                modified = max(modified, info.st_mtime_ns)
    except (OSError, ValueError):
        pass  # 损坏的单款仍可展示在线名称
    meta = config.get("meta", metadata or {})
    author = str(row.get("author") or meta.get("author") or "")
    series, title = theme_name(label, author)
    tags = meta.get("tags") or []
    if isinstance(tags, str):
        tags = re.split("[,，、]", tags)
    tags = [t.strip() for t in tags if isinstance(t, str) and t.strip()]
    color = config.get("colors", {}).get("bg")
    if isinstance(color, dict):
        color = color.get("light")
    if not isinstance(color, str) or not re.fullmatch("#[0-9a-fA-F]{6}", color):
        color = "#ccd9e6"
    version = str(row.get("version") or meta.get("version") or "")
    return dict(id=key, label=label, title=title, series=series, mine=False,
                author=author,
                version=version, stage=stage_of(False, version, row["builtin"]),
                bytes=row.get("size_bytes", 0),
                builtin=row["builtin"], description=str(meta.get("description") or ""),
                tags=tags, bg=color, updated=modified // 1_000_000,
                spelling=pinyin.spell(label), revision=stamp.hexdigest()[:24])


class Wind:
    def __init__(self, program=None):
        self.program = Path(program or PROGRAM)
        self.data = self.program.parent / "data"
        self.user = USER_THEMES
        self.pinyin = Pinyin(self.data / "pinyin_map.txt")
        self.pipe = PIPE
        self.engine = str(self.program.stat().st_mtime_ns) if self.program.is_file() else "unknown"

    def cli(self, *args):
        env = {k: v for k, v in os.environ.items() if not k.upper().startswith("WIND_")}
        env["WIND_INPUT_CLI_PIPED"] = "1"
        if not self.program.is_file() or self.program.name.lower() != "wind_input.exe":
            raise ValueError("请启动清风或在设置中选择 wind_input.exe。")
        proc = subprocess.run([self.program, *args], cwd=self.program.parent, env=env,
                              capture_output=True, encoding="utf-8", errors="replace",
                              timeout=35 if args[:2] in (("theme", "import"), ("theme", "export")) else 10,
                              creationflags=subprocess.CREATE_NO_WINDOW)
        if proc.returncode:
            raise RuntimeError((proc.stderr or proc.stdout or "无法连接清风").strip()[:500])
        return proc.stdout.strip()

    def listing(self):
        return parse_list(self.cli("theme", "list"))

    def installed_info(self, key):
        return next((r for r in query(self.pipe, "theme.list", {}) if r["name"] == key), None)

    def room_rpc(self, method, params):
        if method not in ("config.getItem", "config.setItems"):
            raise ValueError("不支持的试打操作。")
        # 写入超时并不代表请求被取消。旧请求结束前不可用读回的旧值清除恢复记录。
        pending = getattr(self, "_pending_room_write", None)
        if pending and pending.is_alive():
            raise RuntimeError("清风仍在处理上一次试打写入，请稍后重试。")
        track = self._track_room_write if method == "config.setItems" else None
        return _exchange(self.pipe, method, params, on_timeout=track)

    def _track_room_write(self, task):
        self._pending_room_write = task

    def phrase(self, method, params):
        if method not in ("phrase.listUser", "phrase.add", "phrase.update"):
            raise ValueError("不支持的短语操作。")
        return _exchange(self.pipe, method, params)

    def remove_theme(self, key):
        installed_path(self.user, key)
        if not _exchange(self.pipe, "theme.delete", {"name": key}).get("ok"):
            raise RuntimeError("清风未确认卸载。")

    def scan(self):
        rows, current = self.listing()
        try:
            details = query(self.pipe, "theme.list", {})
            for row in details:
                if row["name"] in rows:
                    rows[row["name"]].update(row)
        except (OSError, ValueError, KeyError, TypeError):
            pass
        items = []
        for row in rows.values():
            root = self.data / "themes" if row["builtin"] else self.user
            if row.get("dir") and Path(row["dir"]).name == row["name"]:
                root = Path(row["dir"]).parent
                if not row["builtin"]:
                    self.user = root
            item = describe(row, root, self.pinyin, self.engine)
            item.update(installed=True, project=None)
            items.append(item)
        return items, current

    def render(self, key, layout, style, count=None):
        prefs = getattr(self, "font", {})
        candidate = {"font_size": prefs.get("points", 28)}
        ui = {"candidate": candidate}
        font = {}
        if prefs.get("candidate"):
            font["family"] = prefs["candidate"]
        if prefs.get("weight"):
            font["weight"] = prefs["weight"]
        if font:
            ui["font"] = font
        if count is not None:
            candidate["per_page"] = count
        result = query(self.pipe, "theme.renderPreview", {
            "name": key, "style": style, "layout": layout, "kind": "candidate",
            "inline": True, "ui": ui,
        })
        data = base64.b64decode(result["png"], validate=True)
        if not data.startswith(b"\x89PNG\r\n\x1a\n"):
            raise ValueError("清风未返回有效预览")
        return data

    def switch(self, key, expected):
        rows, before = self.listing()
        if before != expected:
            raise RuntimeError("当前主题已在其他窗口更改，请重新选择。")
        if key not in rows:
            raise ValueError("目标主题已不在清风列表中。")
        if key == before:
            return before
        reply = self.cli("config", "set", "ui.theme.name", key)
        if "下次启动" in reply or "未运行" in reply:
            raise RuntimeError("清风在切换时离线，配置可能已写入，未确认生效。")
        if self.listing()[1] != key:
            raise RuntimeError("清风未确认切换成功，请检查正在使用的主题。")
        return before
