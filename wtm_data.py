"""WTM 的用户数据与程序版本分开存放。仅升级已知结构，旧程序拒绝写入新版库。"""
from contextlib import closing
from datetime import datetime
import json
import os
from pathlib import Path
import sqlite3

SCHEMA = 1
DATABASE = "library.sqlite3"
APP = Path(__file__).resolve().parent
LOCAL = Path(os.environ.get("LOCALAPPDATA") or Path.home() / "AppData/Local") / "WTM"


def locate(app, local, override=None):
    """返回数据根目录和是否必须打开既有数据库。显式路径失效时禁止另建空库。"""
    if override:
        path = Path(override)
        if not path.is_absolute():
            raise ValueError("WTM_DATA_DIR 必须是绝对路径。")
        return path.resolve(), False
    if (app / "portable.flag").is_file():
        return (app / "Data").resolve(), False
    locator = local / "data-location.json"
    try:
        raw = locator.read_text("utf-8-sig")
    except FileNotFoundError:
        default = local / "Data"
        if not (default / DATABASE).is_file() and (app / "Profile" / DATABASE).is_file():
            raise RuntimeError(f"检测到旧版 Profile，请先迁移数据或恢复 {locator}，已停止创建空库。")
        return default.resolve(), False
    try:
        path = Path(json.loads(raw)["directory"])
        if not path.is_absolute():
            raise ValueError
    except (ValueError, KeyError, TypeError) as exc:
        raise RuntimeError(f"WTM 数据目录配置无效，请检查 {locator}") from exc
    if not (path / DATABASE).is_file():
        raise RuntimeError(f"找不到 WTM 数据库，请检查磁盘和目录 {path}。已停止创建空库。")
    return path.resolve(), True


PROFILE, EXISTING = locate(APP, LOCAL, os.environ.get("WTM_DATA_DIR"))


def backup(db, folder):
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / datetime.now().strftime("library-%Y%m%d-%H%M%S-%f.sqlite3")
    path.touch(exist_ok=False)
    with closing(sqlite3.connect(path)) as copy:
        db.backup(copy)
        if copy.execute("PRAGMA integrity_check").fetchall() != [("ok",)]:
            raise RuntimeError(f"备份校验失败，已取消升级。请检查 {path}")
    return path


TABLES = {
    "prefs": "key TEXT PRIMARY KEY,value TEXT",
    "favorites": "theme TEXT PRIMARY KEY",
    "groups": "id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT UNIQUE NOT NULL COLLATE NOCASE",
    "members": "gid INTEGER REFERENCES groups(id) ON DELETE CASCADE,theme TEXT, PRIMARY KEY(gid,theme)",
    "recent": "theme TEXT PRIMARY KEY,seen INTEGER NOT NULL,uses INTEGER NOT NULL",
}


def open_library(profile):
    path = profile / DATABASE
    required = profile == PROFILE and EXISTING
    if not required:
        profile.mkdir(parents=True, exist_ok=True)
    uri = path.absolute().as_uri() + ("?mode=rw" if required else "?mode=rwc")
    db = sqlite3.connect(uri, uri=True, timeout=4)
    try:
        db.execute("PRAGMA foreign_keys=ON")
        version = db.execute("PRAGMA user_version").fetchone()[0]
        if version not in (0, SCHEMA):
            raise RuntimeError(f"此版本无法使用格式为 {version} 的数据库，请更新 WTM。")
        tables = {r[0] for r in db.execute("SELECT name FROM sqlite_master WHERE type='table'")}
        if not tables and not version and not required:
            with db:
                db.execute("BEGIN IMMEDIATE")
                for name, columns in TABLES.items():
                    db.execute(f"CREATE TABLE {name} ({columns})")
                db.execute(f"PRAGMA user_version={SCHEMA}")
        elif not tables.issuperset(TABLES) or any(
                [row[1] for row in db.execute(f"PRAGMA table_info({name})")] != expected
                for name, expected in (("prefs", ["key", "value"]), ("favorites", ["theme"]),
                                       ("groups", ["id", "name"]), ("members", ["gid", "theme"]),
                                       ("recent", ["theme", "seen", "uses"]))):
            raise RuntimeError(f"WTM 数据表结构不匹配，请检查 {path} 或恢复备份。")
        elif version == 0:
            # 旧库的表结构与第 1 版相同，只需登记格式号。
            backup(db, profile / "Backups")
            with db:
                db.execute("PRAGMA user_version=1")
        return db
    except Exception:
        db.close()
        raise
