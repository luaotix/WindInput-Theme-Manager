"""本地主题库。桌面程序通过标准输入输出收发逐行 JSON。"""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import sqlite3
import subprocess
import sys
import time
import threading
import tomllib
from zipfile import BadZipFile, ZipFile

from wind import Wind, PROJECT, PIPE, LOCAL, PROGRAM
import works
import typography
from examples import Examples

ROOT = Path(__file__).resolve().parent
PROFILE = ROOT / "Profile"
ONE_COMMANDER = Path(LOCAL.get("fileManager") or "OneCommander.exe")
ERRORS = (OSError, ValueError, RuntimeError, BadZipFile, subprocess.TimeoutExpired)


def dumps(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"))


class Library:
    def __init__(self, profile, wind, *, preview=False):
        self.wind = wind
        self.profile = profile
        profile.mkdir(parents=True, exist_ok=True)
        self.db = sqlite3.connect(profile / "library.sqlite3", timeout=4)
        self.db.executescript("""
            PRAGMA foreign_keys=ON;
            CREATE TABLE IF NOT EXISTS prefs(key TEXT PRIMARY KEY,value TEXT);
            CREATE TABLE IF NOT EXISTS favorites(theme TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS groups(id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT UNIQUE NOT NULL COLLATE NOCASE);
            CREATE TABLE IF NOT EXISTS members(gid INTEGER REFERENCES groups(id) ON DELETE CASCADE,
                theme TEXT, PRIMARY KEY(gid,theme));
            CREATE TABLE IF NOT EXISTS recent(theme TEXT PRIMARY KEY, seen INTEGER NOT NULL, uses INTEGER NOT NULL);
        """)
        self.preview_mode = preview
        self.creator = self.get("creator", False) is True
        self.project = Path(self.get("workspace", str(PROJECT)) or PROJECT)
        self.author = self.get("author", LOCAL.get("author",""))
        self.font = self.get("font",typography.DEFAULT)
        if self.get("program") and type(wind) is Wind:
            self.wind = Wind(self.get("program"))
        self.wind.font = self.font
        self.items = {}
        self.current = None
        self.error = ""
        self.pending = None
        self.examples = Examples()
        self.media = {}
        self.trial = None if preview else self.get("trial")
        self.trial_notice = ""

    def get(self, key, default=None):
        result = self.db.execute("SELECT value FROM prefs WHERE key=?", (key,)).fetchone()
        return json.loads(result[0]) if result else default

    def put(self, key, value):
        self.db.execute("INSERT OR REPLACE INTO prefs VALUES(?,?)", (key, dumps(value)))

    def observed(self, key, previous=None):
        if key != self.get("last"):
            self.put("previous", previous)
            self.put("last", key)
            self.db.execute("""INSERT INTO recent VALUES(?,?,1)
               ON CONFLICT(theme) DO UPDATE SET seen=excluded.seen,uses=uses+1""",
                            (key, time.time_ns() // 1_000_000))
        self.current = key

    def opener(self):
        return self.get("opener", str(ONE_COMMANDER) if ONE_COMMANDER.is_absolute() else "")

    def workspace(self):
        return self.get("workspace",str(PROJECT) if LOCAL.get("project") else "")

    def settings(self):
        opener = self.opener()
        return dict(creator=self.creator, workspace=self.workspace(), author=self.author, font=self.font,
                    sidebar=self.get("sidebar",dict(width=0,collapsed=False)),opener=opener,
                    program=self.get("program") or "", detected=str(getattr(self.wind,"program",PROGRAM)),
                    tools=bool(self.creator and self.workspace() and LOCAL.get("tools") and self.project==PROJECT and
                               (PROJECT/"tools"/"isolated_theme_test.py").is_file()),
                    preview=self.preview_mode, quantity=self.get("quantity",5),
                    fileManager=Path(opener).stem if opener and Path(opener).is_file() else "系统文件管理器")

    def configure(self, args):
        if self.trial:
            raise ValueError("请先结束试打。")
        creator, count = args.get("creator"), args.get("quantity")
        if type(creator) is not bool or type(count) is not int or not 2 <= count <= 10:
            raise ValueError("请检查设置。")
        author = args.get("author", self.author).strip()
        if len(author)>128:
            raise ValueError("制作者名字过长。")
        font = typography.validate(args.get("font",self.font))
        opener = args.get("opener",self.opener()).strip().strip('"')
        if opener and opener!=self.opener():
            exe = Path(opener)
            if not exe.is_absolute() or exe.suffix.lower()!=".exe" or not exe.is_file():
                raise ValueError("请选择已安装的文件管理器程序。")
        raw = args.get("workspace",self.workspace()).strip()
        if raw and not Path(raw).is_absolute():
            raise ValueError("请选择完整的工程目录。")
        project = Path(raw).resolve() if raw else PROJECT
        if project.name.lower()=="themes" and not (project/"themes").is_dir():
            project = project.parent
        if creator and raw and (not (project/"themes").is_dir()
                        or (project/"themes").resolve()!=project/"themes"):
            raise ValueError("请选择包含 themes 子目录的工程根目录，或直接选择该 themes 目录。")
        program = args.get("program","").strip()
        if program and program!=self.get("program") and (not Path(program).is_absolute() or
                Path(program).name.lower()!="wind_input.exe" or not Path(program).is_file()):
            raise ValueError("请选择清风安装目录中的 wind_input.exe。")
        replacement = Wind(program) if program!=(self.get("program") or "") else self.wind
        self.examples.cancel()
        with self.db:
            self.put("creator",creator)
            self.put("workspace",str(project) if raw else "")
            self.put("program",program)
            self.put("quantity",count)
            self.put("author",author)
            self.put("opener",opener)
            self.put("font",font)
        self.creator, self.project, self.wind = creator, project, replacement
        self.author, self.font, self.wind.font = author, font, font
        return self.refresh()

    def refresh(self):
        try:
            items, current = self.wind.scan()
        except ERRORS as exc:
            self.current = None
            self.error = str(exc)
            items = []
        else:
            self.error = ""
            with self.db:
                if self.trial:
                    if current in (self.trial["active"], self.trial.get("pending")):
                        self.current = current
                        self._save_trial(self.trial["original"], current)
                    else:
                        self._external(current)
                else:
                    self.observed(current)
        self.media.clear()
        if self.creator:
            if self.workspace() and getattr(self.wind, "pipe", None) == PIPE:
                works.configure(self.project)
                items = works.merge(items, self.wind, self.author)
            else:
                works.identify(items, self.author)
        self.items = {item["id"]: item for item in items}
        return self.snapshot()

    def snapshot(self):
        previous = self.get("previous") if self.current == self.get("last") else None
        groups = [{"id": gid, "name": name, "members": [r[0] for r in self.db.execute(
            "SELECT theme FROM members WHERE gid=?", (gid,))]} for gid, name in
            self.db.execute("SELECT id,name FROM groups ORDER BY id")]
        note, self.trial_notice = self.trial_notice, ""
        return dict(settings=self.settings(), items=list(self.items.values()), current=self.current, error=self.error,
                    trial=self.trial, notice=note, view=self.get("view", "compact"),
                    previous=previous if not self.trial and self.installed(previous) else None, groups=groups,
                    favorites=[r[0] for r in self.db.execute("SELECT theme FROM favorites")],
                    recent={k: [seen, uses] for k, seen, uses in self.db.execute("SELECT * FROM recent")})

    def edit(self, op, args):
        key = args.get("key")
        gid = args.get("gid")
        if op in ("favorite", "member") and key not in self.items:
            raise ValueError("找不到主题，请刷新列表。")
        if op in ("member", "rename", "remove") and not self.db.execute(
                "SELECT id FROM groups WHERE id=?", (gid,)).fetchone():
            raise ValueError("分组已不存在，请刷新。")
        if op in ("create", "rename"):
            name = args.get("name", "").strip()
            if not 1 <= len(name) <= 32:
                raise ValueError("分组名需要 1 至 32 个字。")
        with self.db:
            if op == "favorite":
                self.db.execute("INSERT OR IGNORE INTO favorites VALUES(?)" if args["on"]
                                else "DELETE FROM favorites WHERE theme=?", (key,))
            elif op == "member":
                self.db.execute("INSERT OR IGNORE INTO members VALUES(?,?)" if args["on"]
                                else "DELETE FROM members WHERE gid=? AND theme=?", (gid, key))
            elif op == "create":
                gid = self.db.execute("INSERT INTO groups(name) VALUES(?)", (name,)).lastrowid
                if key in self.items:
                    self.db.execute("INSERT INTO members VALUES(?,?)", (gid, key))
            elif op == "rename":
                self.db.execute("UPDATE groups SET name=? WHERE id=?", (name, gid))
            elif op == "remove":
                self.db.execute("DELETE FROM groups WHERE id=?", (gid,))
            else:
                raise ValueError("不支持的操作")
        return self.snapshot()

    def installed(self, key):
        return key in self.items and self.items[key].get("installed", True)

    def media_for(self, key):
        if not self.creator:
            raise ValueError("请先启用制作模式。")
        if key not in self.items:
            raise ValueError("作品已变化，请刷新。")
        if key not in self.media:
            if self.workspace():
                self.media[key] = works.album(self.items[key])
            else:
                self.media[key] = (dict(images=[],folders=[],docs=[]),{},{},{})
        return self.media[key]

    def preview(self, key, layout="horizontal", style="light"):
        if key not in self.items or layout not in ("horizontal", "vertical") or style not in ("light", "dark"):
            raise ValueError("无效的预览请求")
        if not self.installed(key):
            images = self.media_for(key)[0]["images"]
            for category in ("预览", "过程", "参考", "原稿"):
                for entry in images:
                    if entry["category"] == category:
                        return entry["url"]
            return None
        if not self.current:
            return None
        data = self.wind.render(key, layout, style)
        return "data:image/png;base64," + base64.b64encode(data).decode("ascii")

    def _save_trial(self, original=None, active=None, pending=None):
        self.trial = dict(original=original, active=active, pending=pending) if original else None
        self.put("trial", self.trial)

    def _external(self, current):
        self._save_trial()
        self.observed(current)
        self.trial_notice = "检测到外部切换，已结束试打并保留当前选择。"

    def try_theme(self, key, expected):
        if not self.current or expected != self.current or not self.installed(key):
            raise ValueError("请刷新后再试打。")
        original = self.trial["original"] if self.trial else expected
        if self.trial and self.trial["active"] != expected:
            raise ValueError("试打状态已变化，请刷新。")
        # 切换前先持久化原主题和可能到达的目标，异常中断后仍可核对。
        with self.db:
            self._save_trial(original, expected, key)
        try:
            self.wind.switch(key, expected)
        except ERRORS:
            try:
                current = self.wind.listing()[1]
            except ERRORS:
                self.current = None
            else:
                with self.db:
                    if current not in (expected, key):
                        self._external(current)
                    else:
                        self.current = current
                        if current == original and current != key:
                            self._save_trial()
                        else:
                            self._save_trial(original, current)
            raise
        with self.db:
            self.current = key
            self._save_trial(original, key)
        return self.snapshot()

    def finish_trial(self):
        if not self.trial:
            return
        original = self.trial["original"]
        rows, current = self.wind.listing()
        if current not in (self.trial["active"], self.trial.get("pending"), original):
            with self.db:
                self._external(current)
            return
        if original not in rows:
            raise ValueError("原主题已不在清风列表中，请先恢复安装或在清风里另选主题。")
        if current != original:
            self.wind.switch(original, current)
        with self.db:
            self.current = original
            self._save_trial()

    def apply(self, key, expected):
        if self.trial or self.get("trial"):
            raise ValueError("请先结束管理器中的临时试打。")
        if not self.current or expected != self.current or not self.installed(key):
            raise ValueError("请先刷新，确认清风在线且目标主题仍已安装。")
        old = self.wind.switch(key, expected)
        with self.db:
            self.observed(key, old)
        return self.snapshot()

    def inspect(self, path):
        self.pending = None
        if not path:
            return None
        file = Path(path)
        if not file.is_file() or file.suffix.lower() != ".wtheme":
            raise ValueError("请选择 .wtheme 主题包。")
        with file.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").digest()
        details = self.wind.cli("theme", "preview", str(file))
        with ZipFile(file) as package:
            if package.namelist().count("theme.toml") != 1 or package.getinfo("theme.toml").file_size > 4 * 1024**2:
                raise ValueError("主题配置缺失、重复或过大。")
            key = tomllib.loads(package.read("theme.toml").decode("utf-8-sig"))["meta"]["name"]
        if key.casefold() in {k.casefold() for k in self.wind.listing()[0]}:
            raise ValueError(f"已安装「{key}」。仅导入新主题，未覆盖现有文件。")
        self.pending = (file, digest, key)
        return dict(name=key, details=details)

    def install(self):
        if not self.pending:
            raise ValueError("请重新选择主题包。")
        file, digest, key = self.pending
        self.pending = None
        with file.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").digest() != digest:
                raise ValueError("包内容已变化，请重新确认。")
        # 由清风拒绝同 ID 覆盖，不传 --force。
        self.wind.cli("theme", "import", str(file))
        state = self.refresh()
        if not state["current"] or not self.installed(key):
            raise RuntimeError("清风未确认新主题已安装，请刷新列表核对。")
        return state

    def request(self, op, args):
        key = args.get("key")
        if op == "fonts":
            return typography.inventory()
        if op == "sidebar":
            width, collapsed = args["width"], args["collapsed"]
            if type(width) is not int or (width!=0 and not 156<=width<=360) or type(collapsed) is not bool:
                raise ValueError("无效的侧栏宽度。")
            with self.db:
                self.put("sidebar",dict(width=width,collapsed=collapsed))
            return True
        if op == "settings":
            return self.configure(args)
        if not self.creator and op in ("album","photoIndex","compare","record","project","folder","addImages","keepImage"):
            raise ValueError("请先启用制作模式。")
        if self.preview_mode and op == "apply" and args.get("intent")!="pane":
            raise ValueError("Preview 仅允许通过详情面板的使用按钮切换主题。")
        if self.preview_mode and op in ("trial","inspect","import","addImages","keepImage"):
            raise ValueError("Preview 暂未开放此操作，请在正式版执行。")
        if op == "native":
            if not self.current or not self.installed(key):
                raise ValueError("实时预览需要连接清风并已安装该主题。")
            layout, style, count = args["layout"], args["style"], args["count"]
            if layout not in ("vertical", "horizontal") or style not in ("light", "dark") or count not in range(2, 11):
                raise ValueError("预览参数无效。")
            image = self.wind.render(key, layout, style, count)
            return "data:image/png;base64," + base64.b64encode(image).decode("ascii")
        if op == "album":
            return self.media_for(key)[0]
        if op == "photoIndex":
            result, skipped = [], []
            for item in self.items.values():
                try:
                    for entry in self.media_for(item["id"])[0]["images"]:
                        result.append(dict(entry, owner=item["id"]))
                except (OSError, ValueError, RuntimeError):
                    skipped.append(item["id"])
            return dict(images=result, skipped=skipped)
        if op == "compare":
            if not self.current or not self.installed(key):
                raise ValueError("请先连接清风。")
            return works.compare(self.items[key], self.wind.user)
        if op == "record":
            file = self.media_for(key)[3].get(args["name"])
            if not file or not works.safe_file(file, self.project / self.items[key]["project"]["path"]):
                raise ValueError("没有找到这份记录。")
            return file.read_text("utf-8-sig", errors="replace")
        if op in ("addImages", "keepImage"):
            if key not in self.items or self.trial:
                raise ValueError("请先选择作品并退出试打。")
            item = self.items[key]
            version = (item.get("project") or item)["version"]
            if op == "keepImage":
                album, files, _, _ = self.media_for(key)
                entry = next((x for x in album["images"] if x["id"] == args["id"]), None)
                if not entry or entry["id"] not in files or entry["saved"]:
                    raise ValueError("该图片已收录或已移动。")
                paths = [files[entry["id"]]]
                category = entry["category"]
                version = entry["version"]
            else:
                paths, category = args["files"], args["category"]
                if args.get("version") is not None:
                    version = args["version"].strip()
                    if version:
                        works.safe_part(version)
            saved, failed = [], []
            for file in paths:
                try:
                    dest = works.preserve(key, version, category, Path(file))
                    saved.append(dest.relative_to(self.project).as_posix())
                except (ValueError, OSError) as e:
                    failed.append(str(e))
            self.media.pop(key, None)
            return dict(saved=saved, failed=failed)
        if op in ("project", "folder"):
            key = args["key"]
            if op == "project":
                project = self.items.get(key, {}).get("project")
                if key not in self.items or not project:
                    raise ValueError("未找到对应工程。")
                path = (self.project / project["path"]).resolve()
                if not path.is_dir() or not any(path.is_relative_to(self.project / name) for name in ("themes", "shelved")):
                    raise ValueError("工程路径无效。")
            else:
                path = self.media_for(key)[2].get(args["name"])
                if not path or not path.is_dir() or path.resolve() != path or not path.is_relative_to(self.project):
                    raise ValueError("该目录已移动，请刷新。")
            opener = self.opener()
            app = Path(opener)
            if not opener or not app.is_file():
                os.startfile(path)
                return True
            if not app.is_absolute() or app.suffix.lower()!=".exe":
                raise ValueError("文件管理器路径无效。")
            params = ["-o",str(path),"-newtab"] if app.name.lower()=="onecommander.exe" else [str(path)]
            subprocess.Popen([str(app), *params],
                             cwd=app.parent, stdin=subprocess.DEVNULL,
                             stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            return True
        if op == "trial":
            self.examples.cancel()
            return self.try_theme(**args)
        if op == "cancelExamples":
            self.examples.cancel()
            return True
        if op in ("finish", "shutdown"):
            self.finish_trial()
            return self.snapshot() if op == "finish" else True
        if op == "view":
            if args["value"] not in ("grid", "compact", "list"):
                raise ValueError("未知视图")
            with self.db:
                self.put("view", args["value"])
            return True
        if self.trial and op in ("inspect", "import"):
            raise ValueError("请先退出临时试打。")
        if op == "refresh":
            return self.refresh()
        if op == "preview":
            return self.preview(**args)
        if op == "apply":
            return self.apply(args["key"],args["expected"])
        if op == "inspect":
            return self.inspect(args["path"])
        if op == "import":
            return self.install()
        return self.edit(op, args)


def serve(library):
    try:
        _protocol(library)
    finally:
        library.examples.close()
        # 窗口进程意外退出会关闭标准输入，尽力恢复。无法确认时保留 SQLite 中的记录。
        if library.trial:
            try:
                library.finish_trial()
            except ERRORS:
                pass


def _protocol(library):
    lock = threading.Lock()
    def write(response):
        with lock:
            try:
                print(dumps(response), flush=True)
            except (OSError, ValueError):
                pass  # 关闭窗口后迟到的实窗图不再需要

    for line in sys.stdin:
        reply = {"id": None}
        try:
            msg = json.loads(line)
            reply["id"] = msg["id"]
            if msg["op"] == "examples":
                if not library.settings()["tools"]:
                    raise ValueError("当前工程没有配置隔离预览工具。")
                if library.trial:
                    raise ValueError("请先退出临时试打。")
                args = msg["args"]
                if not library.installed(args["key"]):
                    raise ValueError("请先安装主题。")
                library.examples.submit(msg["id"], library.items.get(args["key"]), args, write)
                continue
            reply["data"] = library.request(msg["op"], msg.get("args", {}))
            if msg["op"] in ("refresh", "settings"):
                write({"clearGallery": True})
            if msg["op"] == "photoIndex":
                write({"galleryFiles": {k: v for group in library.media.values() for k, v in group[1].items()}})
            if msg["op"] in ("album", "preview"):
                key = msg["args"]["key"]
                if key in library.media:
                    write({"galleryFiles": library.media[key][1]})
        except sqlite3.IntegrityError:
            reply["error"] = "已经有同名分组了，请换一个名称。"
        except Exception as exc:
            reply["error"] = str(exc)[:500] or "操作未完成，请刷新后重试。"
        write(reply)


def main():
    parser = argparse.ArgumentParser(description="清风输入法主题管理器 · WindInput Theme Manager (WTM)")
    parser.add_argument("action", choices=("list", "current", "serve"))
    parser.add_argument("theme", nargs="?")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()
    wind = Wind()
    if args.action == "serve":
        serve(Library(PROFILE, wind, preview=True))
    elif args.action in ("list", "current"):
        items, current = wind.scan()
        if args.action == "current":
            print(dumps({"current": current}) if args.json else current)
        elif args.json:
            print(dumps(dict(current=current, items=items)))
        else:
            for item in items:
                print("*" if current == item["id"] else " ", item["id"], item["version"])


if __name__ == "__main__":
    try:
        main()
    except ERRORS as error:
        sys.exit(str(error))
