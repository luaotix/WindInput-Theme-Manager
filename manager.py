"""本地主题库。桌面程序通过标准输入输出收发逐行 JSON。"""
import argparse
import base64
import hashlib
import json
import os
import re
from pathlib import Path
import sqlite3
import subprocess
import tempfile
import sys
import time
import threading
import tomllib
from urllib.request import Request, urlopen
from zipfile import BadZipFile, ZipFile

from wind import Wind, PROJECT, PIPE, LOCAL, PROGRAM
import works
from workspace import Workspace, legacy, legacy_root, detect
from recycle import recycle
import project_meta
import typography
from examples import Examples
from wtm_data import PROFILE, open_library
from theme_actions import Batch
from trial_room import TrialRoom, JOURNAL
from group_phrase import GroupPhrase, SORTS, DEFAULTS
from group_folders import GroupFolders

ONE_COMMANDER = Path(LOCAL.get("fileManager") or "OneCommander.exe")
ERRORS = (OSError, ValueError, RuntimeError, BadZipFile, subprocess.TimeoutExpired)
MAIN_NAV = ["all", "openRoom", "allPhotos", "fav", "recent", "mine", "local", "shelf"]
SEARCH_SCOPES = ("themes", "photos", "room")
SEARCH_LIMIT = 5
MAX_SEARCH_LIMIT = 30
REPOSITORY = "luaotix/WindInput-Theme-Manager"
PROJECT_LINKS = {"github": "", "releases": "/releases", "latest": "/releases/latest",
                 "guide": "/blob/main/docs/guide.md", "issues": "/issues", "license": "/blob/main/LICENSE"}


def latest_release(current):
    """只比较公开正式版。预览版只在同版转正或已有更高版本时提示。"""
    request = Request(f"https://api.github.com/repos/{REPOSITORY}/releases/latest",
                      headers={"User-Agent": "WindInput-Theme-Manager", "Accept": "application/vnd.github+json"})
    with urlopen(request, timeout=8) as response:
        release = json.loads(response.read(512 * 1024))
    if not isinstance(release, dict) or release.get("draft") or release.get("prerelease"):
        raise ValueError("无效的发布信息")
    version = re.fullmatch(r"v?(\d+\.\d+\.\d+)", str(release.get("tag_name", "")))
    local = re.fullmatch(r"(\d+\.\d+\.\d+)(-preview)?", current)
    if not version or not local:
        raise ValueError("无法识别版本号")
    remote = version[1]
    newer = tuple(map(int, remote.split("."))) > tuple(map(int, local[1].split(".")))
    state = "new" if newer else "stable" if local[2] and remote == local[1] else "current"
    return dict(version=remote, state=state, notes=(release.get("body") or "").strip()[:4000])


def validate_main_order(order):
    if (not isinstance(order, list) or len(order) != len(MAIN_NAV)
            or not all(key in order for key in MAIN_NAV)):
        raise ValueError("左侧主菜单顺序无效。")
    return order


UI_THEMES = ("nord", "green")
SHORTCUTS = dict(search="Ctrl+F", refresh="F5", rename="F2", room="Ctrl+T", settings="Ctrl+,")
RESERVED_KEYS = ("Ctrl+A", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+Y", "Ctrl+Z", "Ctrl+Shift+Z",
                 "Ctrl+Shift+V", "Alt+F4", "Ctrl+W")


def validate_shortcuts(keys):
    if not isinstance(keys, dict) or keys.keys() != SHORTCUTS.keys():
        raise ValueError("快捷键设置不完整。")
    used = set()
    for combo in keys.values():
        if combo == "":
            continue
        if (not isinstance(combo, str) or combo in RESERVED_KEYS or
                not re.fullmatch(r"(?:Ctrl\+)?(?:Alt\+)?(?:Shift\+)?(?:[A-Z0-9,.]|F(?:[1-9]|1[0-2]))", combo)):
            raise ValueError("不支持这个快捷键。")
        if combo in used:
            raise ValueError("多个操作不能使用同一快捷键。")
        used.add(combo)
    return keys


def dumps(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"))


class Library:
    def __init__(self, profile, wind, *, preview=False):
        self.wind = wind
        self.profile = profile
        self.db = open_library(profile)
        # 兼容旧版调用。此标志启用新版面板和试打室，正式版与开发版均启用。
        self.preview_mode = preview
        self.batch = Batch(self)
        self.phrase = GroupPhrase(self)
        self.creator = self.get("creator", False) is True
        self.project = Path(self.get("workspace", str(PROJECT)) or PROJECT)
        saved_dirs = self.get("workspaceDirs")
        self._layout = Workspace(saved_dirs) if saved_dirs is not None else None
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
        self.photo_paths = {}
        self._drag_dir = None
        self.trial = None if preview else self.get("trial")
        self.trial_notice = ""
        self.room = TrialRoom(self)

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

    @property
    def layout(self):
        return self._layout if self._layout is not None else legacy(self.workspace())

    def sidebar_settings(self):
        prefs = self.get("sidebar", dict(width=0, collapsed=False))
        return dict(width=prefs.get("narrowWidth", prefs["width"]), collapsed=prefs["collapsed"])

    def search_history(self, scope, term, *, remove=False):
        if scope not in SEARCH_SCOPES or not isinstance(term, str) or len(term) > 512:
            raise ValueError("搜索记录无效。")
        term = term.strip()
        if remove and not term:
            raise ValueError("请选择要删除的搜索记录。")
        with self.db:
            history = self.get("searchHistory", {})
            limit = self.get("searchLimit", SEARCH_LIMIT)
            previous = [s for s in history.get(scope, []) if s.casefold() != term.casefold()]
            if remove and previous:
                history[scope] = previous
            elif not remove and term and limit:
                history[scope] = [term, *previous[:limit-1]]
            else:
                history.pop(scope, None)
            self.put("searchHistory", history)
        return history

    def settings(self):
        opener = self.opener()
        theme = self.get("uiTheme")
        layout = self.layout
        roles = layout.roots.keys()
        directories = layout.options.copy()
        if self._layout is None and self.workspace():
            # 旧数据库只记录了共同上级，不能把不存在的可选目录当作已选择。
            for k, path in layout.roots.items():
                if not path.is_dir():
                    directories.pop(k,None)
            roles = roles & directories.keys()
        local = bool(roles & {"projects", "packages", "archive"})
        pictures = local or "originals" in roles or any(k.startswith("extra") for k in roles)
        return dict(uiTheme=theme if theme in UI_THEMES else UI_THEMES[0],
                    searchLimit=self.get("searchLimit", SEARCH_LIMIT), maxSearchLimit=MAX_SEARCH_LIMIT,
                    searchHistory=self.get("searchHistory", {}),
                    directories=directories, folderLabels=layout.labels, hasProjects=local, hasPictures=pictures,
                    dataDir=str(self.profile), creator=self.creator, workspace=self.workspace(), author=self.author, font=self.font,
                    shortcuts=self.get("shortcuts", SHORTCUTS.copy()), shortcutDefaults=SHORTCUTS.copy(),
                    reservedKeys=RESERVED_KEYS,
                    phrase=self.get("phraseDefaults", DEFAULTS),
                    mainOrder=self.get("nav.main", MAIN_NAV.copy()), mainDefaults=MAIN_NAV.copy(),
                    navigation={kind: self.get("nav."+kind, dict(sort="most", order=[], folded=False))
                                for kind in ("authors", "series")},
                    sidebar=self.sidebar_settings(), paneWidth=self.get("paneWidth", 0), opener=opener,
                    program=self.get("program") or "", detected=str(getattr(self.wind,"program",PROGRAM)),
                    tools=bool(self.creator and "projects" in roles and LOCAL.get("tools") and self.project==PROJECT and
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
        if "uiTheme" in args and args["uiTheme"] not in UI_THEMES:
            raise ValueError("请选择有效的管理器主题。")
        if "searchLimit" in args:
            limit = args["searchLimit"]
            if type(limit) is not int or not 0 <= limit <= MAX_SEARCH_LIMIT:
                raise ValueError("请选择有效的搜索历史条数。")
        font = typography.validate(args.get("font",self.font))
        shortcuts = validate_shortcuts(args["shortcuts"]) if "shortcuts" in args else None
        opener = args.get("opener",self.opener()).strip().strip('"')
        if opener and opener!=self.opener():
            exe = Path(opener)
            if not exe.is_absolute() or exe.suffix.lower()!=".exe" or not exe.is_file():
                raise ValueError("请选择已安装的文件管理器程序。")
        layout = self._layout
        project, raw = self.project, self.workspace()
        if "directories" in args:
            layout = Workspace(args["directories"], validate=creator)
            project = next(iter(layout.roots.values())).parent if layout.roots else PROJECT
            raw = str(project) if layout.roots else ""
        elif "workspace" in args:
            # 兼容旧客户端发送的单路径请求。
            raw = args["workspace"].strip()
            project = legacy_root(raw, creator) if raw else PROJECT
            layout = None
        program = args.get("program","").strip()
        if program and program!=self.get("program") and (not Path(program).is_absolute() or
                Path(program).name.lower()!="wind_input.exe" or not Path(program).is_file()):
            raise ValueError("请选择清风安装目录中的 wind_input.exe。")
        replacement = Wind(program) if program!=(self.get("program") or "") else self.wind
        self.examples.cancel()
        with self.db:
            self.put("creator",creator)
            self.put("workspace",str(project) if raw else "")
            if layout is not None:
                self.put("workspaceDirs",layout.options)
            elif "workspace" in args:
                self.db.execute("DELETE FROM prefs WHERE key='workspaceDirs'")
            self.put("program",program)
            self.put("quantity",count)
            self.put("author",author)
            self.put("opener",opener)
            self.put("font",font)
            if "uiTheme" in args:
                self.put("uiTheme", args["uiTheme"])
            if "searchLimit" in args:
                self.put("searchLimit", limit)
                history = self.get("searchHistory", {})
                self.put("searchHistory", {k: v[:limit] for k, v in history.items()} if limit else {})
            if "mainOrder" in args:
                self.put("nav.main", validate_main_order(args["mainOrder"]))
            if shortcuts is not None:
                self.put("shortcuts",shortcuts)
        self._layout = layout
        self.creator, self.project, self.wind = creator, project, replacement
        self.author, self.font, self.wind.font = author, font, font
        return self.refresh()

    def refresh(self):
        if self.preview_mode and (self.room.original or self.get(JOURNAL)):
            try:
                self.trial_notice = self.room.close() or "已恢复上次试打前的清风设置。"
            except Exception as exc:
                self.current = None
                self.error = f"试打设置尚未恢复，请连接清风后刷新重试。{exc}"
                return self.snapshot()
        try:
            items, current = self.wind.scan()
        except ERRORS as exc:
            self.current = None
            self.error = str(exc)
            items = []
        else:
            self.error = ""
            with self.db:
                self.db.execute("BEGIN IMMEDIATE")
                if self.trial:
                    if current in (self.trial["active"], self.trial.get("pending")):
                        self.current = current
                        self._save_trial(self.trial["original"], current)
                    else:
                        self._external(current)
                elif self.preview_mode and self.get("trial"):
                    # 旧版的临时试打不进入日用记录，也不由新版还原。
                    self.current = current
                else:
                    self.observed(current)
        self.media.clear()
        self.photo_paths.clear()
        if self.creator:
            if self.workspace() and getattr(self.wind, "pipe", None) == PIPE:
                items = works.merge(items, self.wind, self.author, self.layout)
            else:
                works.identify(items, self.author)
        self.items = {item["id"]: item for item in items}
        return self.snapshot()

    def group(self, gid, name):
        prefs = self.get(f"group.{gid}", {})
        members = [row[0] for row in self.db.execute(
            "SELECT theme FROM members WHERE gid=? ORDER BY rowid", (gid,))]
        rank = {key: i for i, key in enumerate(prefs.get("order", []))}
        members.sort(key=lambda key: rank.get(key, len(rank)))
        return dict(id=gid, name=name, members=members, sort=prefs.get("sort"))

    def sort_group(self, gid, sort, order=None):
        row = self.db.execute("SELECT name FROM groups WHERE id=?", (gid,)).fetchone()
        if not row or sort not in SORTS:
            raise ValueError("分组或排序方式无效。")
        members = self.group(gid, row[0])["members"]
        if order is not None:
            if (sort != "custom" or not isinstance(order, list) or len(order) != len(members)
                    or set(order) != set(members)):
                raise ValueError("分组成员已变化，请刷新后重试。")
            members = order
        with self.db:
            self.put(f"group.{gid}", dict(sort=sort, order=members))
        return True

    def snapshot(self):
        previous = self.get("previous") if self.current == self.get("last") else None
        groups = [node | self.group(node["id"], node["name"]) for node in GroupFolders(self).walk()]
        note, self.trial_notice = self.trial_notice, ""
        return dict(settings=self.settings(), items=list(self.items.values()), current=self.current, error=self.error,
                    trial=self.trial, notice=note, view="names" if self.get("namesOnly") else self.get("view", "compact"),
                    previous=previous if not self.trial and self.installed(previous) else None, groups=groups,
                    favorites=[r[0] for r in self.db.execute("SELECT theme FROM favorites")],
                    recent={k: [seen, uses] for k, seen, uses in self.db.execute("SELECT * FROM recent")})

    def add_members(self, keys, gid=None, name="", parent=None):
        if not isinstance(keys, list) or not keys or any(
                not isinstance(k, str) or k not in self.items for k in keys):
            raise ValueError("所选主题已变化，请刷新后重试。")
        keys = list(dict.fromkeys(keys))
        with self.db:
            if gid is None:
                name = name.strip()
                if not 1 <= len(name) <= 32:
                    raise ValueError("分组名需要 1 至 32 个字。")
                self.db.execute("BEGIN IMMEDIATE")
                gid = GroupFolders(self).create(name, parent)
            else:
                row = self.db.execute("SELECT name FROM groups WHERE id=?", (gid,)).fetchone()
                if not row:
                    raise ValueError("分组已不存在，请刷新。")
                name = row[0]
            added = self.db.executemany("INSERT OR IGNORE INTO members(gid,theme) VALUES(?,?)",
                                        ((gid, key) for key in keys)).rowcount
            pref = self.get(f"group.{gid}")
            if added and pref:
                self.put(f"group.{gid}", dict(sort=pref["sort"], order=self.group(gid, name)["members"]))
        return dict(state=self.snapshot(), added=added, name=name)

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
                pref = self.get(f"group.{gid}")
                if pref:
                    self.put(f"group.{gid}", dict(sort=pref["sort"], order=self.group(gid, "")["members"]))
            elif op in ("create", "moveGroup", "orderGroups", "groupIcon", "remove"):
                # 锁定后再检查整个分支，避免两个窗口同时移动造成环路。
                self.db.execute("BEGIN IMMEDIATE")
                folders = GroupFolders(self)
                if op == "create":
                    gid = folders.create(name, args.get("parent"))
                    if key in self.items:
                        self.db.execute("INSERT INTO members VALUES(?,?)", (gid, key))
                elif op == "moveGroup":
                    folders.move(gid, args["parent"])
                elif op == "orderGroups":
                    folders.reorder(args["parent"], args["previous"], args["order"])
                elif op == "groupIcon":
                    folders.change_icon(gid, args["icon"], args.get("recursive", False))
                else:
                    folders.remove(gid)
            elif op == "rename":
                self.db.execute("UPDATE groups SET name=? WHERE id=?", (name, gid))
            else:
                raise ValueError("不支持的操作")
        return self.snapshot()

    def installed(self, key):
        return key in self.items and self.items[key].get("installed", True)

    def _launch_folder(self, path):
        opener = self.opener()
        app = Path(opener)
        if not opener or not app.is_file():
            os.startfile(path)
            return True
        if not app.is_absolute() or app.suffix.lower() != ".exe":
            raise ValueError("文件管理器路径无效。")
        params = ["-o", str(path), "-newtab"] if app.name.lower() == "onecommander.exe" else [str(path)]
        subprocess.Popen([str(app), *params],
                         cwd=app.parent, stdin=subprocess.DEVNULL,
                         stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        return True

    def media_for(self, key):
        if not self.creator:
            raise ValueError("请先启用制作模式。")
        if key not in self.items:
            raise ValueError("作品已变化，请刷新。")
        if key not in self.media:
            if self.workspace():
                self.media[key] = works.album(self.items[key], self.layout)
            else:
                self.media[key] = (dict(images=[],folders=[],docs=[]),{},{},{})
        return self.media[key]

    def preview(self, key, layout="horizontal", style="light"):
        if key not in self.items or layout not in ("horizontal", "vertical") or style not in ("light", "dark"):
            raise ValueError("无效的预览请求")
        if not self.installed(key):
            images = self.media_for(key)[0]["images"]
            for category in ("预览", "过程", "原稿"):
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

    def picture_marks(self):
        name = "pictureFavorites:" + os.path.normcase(str(self.project))
        return name, set(self.get(name, []))

    def photo_file(self, args, drag):
        """只接受图片库或作品详情已登记的图片，网页不指定本机文件路径。"""
        relative, token = args["path"], args["id"]
        album = self.media.get(args.get("owner"))
        if token == "cover" and album:
            cover = next((x for x in album[0]["images"] if x["id"] == "cover" and x["path"] == relative), None)
            if cover:
                package = self.layout.resolve(relative.removesuffix(" / preview.png"), "packages", "archive")
                if not package.is_file():
                    raise ValueError("主题包已移除，请刷新。")
                if not drag:
                    return package
                if self._drag_dir is None:
                    self._drag_dir = tempfile.TemporaryDirectory(prefix="WTM-cover-", ignore_cleanup_errors=True)
                png = base64.b64decode(cover["url"].split(",", 1)[1], validate=True)
                file = Path(self._drag_dir.name) / ("preview-" + hashlib.sha256(png).hexdigest()[:12] + ".png")
                if not file.exists():
                    with file.open("xb") as stream:
                        stream.write(png)
                return file
        source = self.photo_paths.get((relative, token)) or (album and album[1].get(token))
        if source:
            path = Path(source)
            if (path == self.layout.resolve(relative) and path.is_file()
                    and path.suffix.lower() in works.IMAGES | {".svg", ".bmp", ".ico"}):
                return path
        raise ValueError("图片已移除或位置已变化，请刷新。")

    def manage_photo(self, op, args):
        relative = args["path"]
        token = args["id"]
        entry = (relative, token)
        if not self.workspace() or entry not in self.photo_paths:
            raise ValueError("图片目录已变化，请刷新。")
        name, marks = self.picture_marks()
        if op == "recyclePhoto":
            source = self.photo_paths[entry]
            if not source:
                raise ValueError("不能单独删除主题包内的封面。")
            path = Path(source)
            if (path != self.layout.resolve(relative)
                    or path.resolve(strict=True) != path or not path.is_file()
                    or path.suffix.lower() not in works.IMAGES | {".svg", ".bmp", ".ico"}):
                raise ValueError("图片路径已变化，请刷新。")
            stat = path.stat()
            # 作品图和原稿目录分别使用自己的索引前缀。
            owner = args.get("owner")
            prefixes = [(owner, relative)]
            role = self.layout.role(relative)
            if role == "originals" or role.startswith("extra"):
                prefixes.append((role, relative.split("/", 1)[1]))
            if not any(hashlib.sha256(f"{prefix}:{rel}:{stat.st_mtime_ns}:{stat.st_size}".encode()).hexdigest()
                       == token for prefix, rel in prefixes):
                raise ValueError("图片已更改，请刷新后重新选择。")
            recycle(path)
            self.media.clear()
            self.photo_paths = {k:v for k,v in self.photo_paths.items() if v != source}
        if op == "favoritePhoto" and args.get("favorite") is True:
            marks.add(relative)
        else:
            marks.discard(relative)
        with self.db:
            self.put(name, sorted(marks))
        return relative in marks

    def request(self, op, args):
        if op == "addMembers":
            return self.add_members(**args)
        key = args.get("key")
        if op in ("searchHistory", "removeSearchTerm"):
            return self.search_history(args.get("scope"), args.get("term"), remove=op=="removeSearchTerm")
        if self.preview_mode:
            if op in ("shutdown", "roomExit"):
                notice = self.room.close()
                return notice if op == "roomExit" else True
            if op in ("roomFocus", "roomUpdate", "roomReset"):
                return self.room.operate(op, args)
            if op == "roomOpen":
                self.examples.cancel()
                return self.room.start()
            if (op not in ("refresh", "cancelExamples", "native", "preview", "album", "fonts")
                    and (self.room.original or self.get(JOURNAL))):
                raise ValueError("请先退出试打室或刷新以恢复试打设置。")
        if op == "aboutLink":
            if key == "data":
                return self._launch_folder(self.profile)
            if key not in PROJECT_LINKS:
                raise ValueError("未知的项目链接。")
            os.startfile(f"https://github.com/{REPOSITORY}"+PROJECT_LINKS[key])
            return True
        if op == "detectDirectories":
            return detect(args["root"], self.layout)
        if op == "sortGroup":
            return self.sort_group(**args)
        if op == "preparePhrase":
            return self.phrase.prepare(**args)
        if op == "importPhrase":
            return self.phrase.commit(**args)
        if op == "planThemes":
            return self.batch.plan(**args)
        if op == "runTheme":
            return self.batch.execute(args["token"], overwrite=args.get("overwrite") is True)
        if op == "cancelThemes":
            self.batch.jobs.clear()
            return True
        if op == "fonts":
            return typography.inventory()
        if op == "navigation":
            section, sort = args.get("section"), args.get("sort")
            order, folded = args.get("order"), args.get("folded")
            if section == "main":
                with self.db:
                    self.put("nav.main", validate_main_order(order))
                return True
            if (section not in ("authors", "series") or sort not in ("most","least","recent","oldest","manual")
                    or not isinstance(folded, bool) or not isinstance(order, list)
                    or not all(isinstance(key, str) and key.startswith("a:" if section=="authors" else "s:")
                               for key in order) or len(order) != len(set(order))):
                raise ValueError("分类排序设置无效。")
            with self.db:
                self.put("nav."+section, dict(sort=sort, order=order, folded=folded))
            return True
        if op == "paneWidth":
            width = args.get("width")
            if type(width) is not int or (width != 0 and not 264 <= width <= 760):
                raise ValueError("无效的详情栏宽度。")
            with self.db:
                self.put("paneWidth", width)
            return True
        if op == "sidebar":
            width, collapsed = args["width"], args["collapsed"]
            if type(width) is not int or (width!=0 and not 88<=width<=360) or type(collapsed) is not bool:
                raise ValueError("无效的侧栏宽度。")
            # 0.5.0 与预览版共用个人库，给旧版保留它能够显示的最小宽度。
            prefs = dict(width=width, collapsed=collapsed)
            if 0 < width < 156:
                prefs.update(width=156, narrowWidth=width)
            with self.db:
                self.put("sidebar", prefs)
            return True
        if op == "settings":
            return self.configure(args)
        if not self.creator and op in ("album","photoIndex","favoritePhoto","recyclePhoto","dragPhoto","photoFolder","compare","record","project","folder","addImages","keepImage"):
            raise ValueError("请先启用制作模式。")
        if op in ("dragPhoto", "photoFolder"):
            file = self.photo_file(args, op == "dragPhoto")
            return str(file) if op == "dragPhoto" else self._launch_folder(file.parent)
        if self.preview_mode and op == "apply" and args.get("intent")!="pane":
            raise ValueError("WTM 仅允许通过详情面板的使用按钮切换主题。")
        if self.preview_mode and op in ("trial","inspect","import"):
            raise ValueError("WTM 已停用此旧版操作，请使用试打室或导入主题。")
        if op == "native":
            if not self.current or not self.installed(key):
                raise ValueError("实时预览需要连接清风并已安装该主题。")
            layout, style, count = args["layout"], args["style"], args["count"]
            if layout not in ("vertical", "horizontal") or style not in ("light", "dark") or count not in range(2, 11):
                raise ValueError("预览参数无效。")
            image = self.wind.render(key, layout, style, count)
            return "data:image/png;base64," + base64.b64encode(image).decode("ascii")
        if op in ("projectMeta","saveProjectMeta","sourceIndex"):
            if not self.creator or not self.workspace():
                raise ValueError("请先在制作模式下选择工程根目录。")
            if op == "sourceIndex":
                return works.source_index(self.layout,self.items)
            if key not in self.items:
                raise ValueError("找不到当前工程，请刷新。")
            if op == "projectMeta":
                return project_meta.read(self.layout,self.items[key])[2]
            return project_meta.save(self.profile,self.layout,self.items[key],args["revision"],
                                     args["description"],args["tags"])
        if op == "album":
            return self.media_for(key)[0]
        if op in ("favoritePhoto", "recyclePhoto"):
            return self.manage_photo(op, args)
        if op == "photoIndex":
            result, skipped, files, paths = [], [], {}, set()
            if not self.workspace():
                return dict(images=[], skipped=[], files={})
            if key is not None and key not in self.items:
                raise ValueError("当前作品已移除，请刷新。")
            entries = [self.items[key]] if key else self.items.values()
            for item in entries:
                owner = item["id"]
                try:
                    if args.get("reload"):
                        self.media.pop(owner,None)
                    album, registered, _, _ = self.media_for(owner)
                    files.update(registered)
                    for entry in album["images"]:
                        path = entry["path"].casefold()
                        if path not in paths:
                            result.append(dict(entry, owner=owner))
                            paths.add(path)
                except (OSError, ValueError, RuntimeError):
                    skipped.append(owner)
            # 图集已有的原稿保留主题、版本、标题。另收录未关联作品及同内容不同路径的源文件。
            layout = self.layout
            for role, root in layout.roots.items():
                if role!="originals" and (key or not role.startswith("extra")):
                    continue
                if not root.is_dir() or root.resolve()!=root or layout.ignored(root):
                    continue
                try:
                    assets = (works.source_index(layout, self.items, key) if role=="originals" else
                              works._walk_assets(root, {}, "图片", role, layout=layout))
                    if assets["skipped"]:
                        skipped.append(role)
                    for image in assets["images"]:
                        if key and image["owner"] != key:
                            continue
                        path = layout.relative(root / image["path"])
                        if path.casefold() in paths:
                            continue
                        result.append(dict(image, path=path, category="原稿" if role=="originals" else "图片",
                                           saved=False, version=""))
                        files[image["id"]] = assets["files"][image["id"]]
                        paths.add(path.casefold())
                except (OSError, ValueError, RuntimeError):
                    skipped.append(role)
            _, marks = self.picture_marks()
            for image in result:
                self.photo_paths[image["path"], image["id"]] = files.get(image["id"])
                image["favorite"] = image["path"] in marks
            return dict(images=result, skipped=skipped, files=files, managePhotos=True)
        if op == "compare":
            if not self.current or not self.installed(key):
                raise ValueError("请先连接清风。")
            return works.compare(self.items[key], self.wind.user, self.layout)
        if op == "record":
            file = self.media_for(key)[3].get(args["name"])
            if not file or not works.safe_file(file, self.layout.resolve(self.items[key]["project"]["path"])):
                raise ValueError("没有找到这份记录。")
            return file.read_text("utf-8-sig", errors="replace")
        if op in ("addImages", "keepImage"):
            if key not in self.items or self.trial:
                raise ValueError("请先选择作品并退出试打。")
            item = self.items[key]
            project = item.get("project")
            works.preview_folder(key, project, self.layout)
            version = project["version"]
            if op == "keepImage":
                album, files, _, _ = self.media_for(key)
                entry = next((x for x in album["images"] if x["id"] == args["id"]), None)
                if not entry or entry["id"] not in files or entry["saved"] or entry["category"] != "过程":
                    raise ValueError("请选择尚未归入工程的试作图。")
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
                    dest = works.preserve(key, version, category, Path(file), project, self.layout)
                    saved.append(self.layout.relative(dest))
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
                path = self.layout.resolve(project["path"])
                if project.get("packageOnly"):
                    if not path.is_file() or self.layout.role(project["path"])!="packages":
                        raise ValueError("工程包已移动，请刷新。")
                    path = path.parent
                elif not path.is_dir() or self.layout.role(project["path"]) not in ("projects","archive"):
                    raise ValueError("工程路径无效。")
            else:
                path = self.media_for(key)[2].get(args["name"])
                if not path or not path.is_dir() or path.resolve() != path or not self.layout.contains(path):
                    raise ValueError("该目录已移动，请刷新。")
            return self._launch_folder(path)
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
            if args["value"] not in ("grid", "compact", "list", "names"):
                raise ValueError("未知视图")
            with self.db:
                self.put("namesOnly", args["value"] == "names")
                if args["value"] != "names":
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
        if library.preview_mode:
            try:
                library.room.close()
            except Exception:
                pass  # 断开时无法确认恢复，保留记录，下次启动重试。
        library.examples.close()
        if library._drag_dir is not None:
            library._drag_dir.cleanup()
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

    # 等待网络时仍可退出设置、关闭窗口或继续向后台发送其他请求。
    def check_update(request_id, version):
        try:
            result = latest_release(version)
        except Exception:
            write(dict(id=request_id, error="暂时无法获取版本信息，请稍后重试，或打开版本记录查看。"))
        else:
            write(dict(id=request_id, data=result))

    for line in sys.stdin:
        reply = {"id": None}
        try:
            msg = json.loads(line)
            reply["id"] = msg["id"]
            if msg["op"] == "checkUpdate":
                threading.Thread(target=check_update, args=(msg["id"], msg["args"]["version"]), daemon=True).start()
                continue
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
            if msg["op"] == "dragPhoto":
                write(dict(dragPhoto=reply["data"], id=reply["id"]))
                continue
            if msg["op"] in ("refresh", "settings"):
                write({"clearGallery": True})
            if msg["op"] in ("sourceIndex","photoIndex"):
                files = reply["data"].pop("files")
                # 分批登记图片，避免大目录触及宿主单条 JSON 消息大小限制。
                entries = list(files.items())
                for start in range(0,len(entries),256):
                    write({"galleryFiles": dict(entries[start:start+256])})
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
