"""主题安装、导出与卸载。先制定待确认清单，再逐款交给清风执行并复核。"""
from datetime import datetime
import hashlib
import json
from pathlib import Path
import re
import secrets
import shutil
import tempfile
import tomllib
from zipfile import BadZipFile, ZipFile, ZIP_DEFLATED

from works import safe_part, preview_folder


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").digest()


def package_meta(path):
    if not path.is_file() or path.suffix.lower() != ".wtheme":
        raise ValueError("请选择 .wtheme 文件。")
    with ZipFile(path) as z:
        if z.namelist().count("theme.toml") != 1 or z.getinfo("theme.toml").file_size > 4194304:
            raise ValueError("主题配置缺失、重复或过大。")
        meta = tomllib.loads(z.read("theme.toml").decode("utf-8-sig"))["meta"]
        if not isinstance(meta, dict):
            raise ValueError("主题配置格式无效。")
        name = meta.get("name")
        if not isinstance(name, str) or not name.strip():
            raise ValueError("缺少主题名。")
        return name, str(meta.get("version", ""))


def asset_paths(value):
    if isinstance(value, dict):
        for item in value.values():
            yield from asset_paths(item)
    elif isinstance(value, list):
        for item in value:
            yield from asset_paths(item)
    elif isinstance(value, str) and value.startswith("assets/"):
        for part in value.split("/"):
            safe_part(part)
        yield value


def build_project(folder, target):
    # 仅写入主题配置、所引用的运行资源及市场封面，不执行工程脚本。
    raw = (folder / "theme.toml").read_bytes()
    config = tomllib.loads(raw.decode("utf-8-sig"))
    meta = config["meta"]
    manifest = '[package]\nformat_version = 1\nkind = "theme"\n' + "".join(
        f"{field} = {json.dumps(str(meta.get(field, '')), ensure_ascii=False)}\n"
        for field in ("name", "author", "version"))
    refs = set(asset_paths({k: v for k, v in config.items() if k != "meta"}))
    if (folder / "preview.png").is_file():
        refs.add("preview.png")
    with ZipFile(target, "x", ZIP_DEFLATED) as z:
        z.writestr("package.toml", manifest)
        z.writestr("theme.toml", raw)
        for ref in sorted(refs):
            file = folder / ref
            if not file.is_file() or file.resolve() != file or not file.is_relative_to(folder):
                raise ValueError(f"素材缺失或路径无效：{ref}")
            z.write(file, ref)


def project_source(lib, item):
    pr = item.get("project")
    if not lib.creator or not lib.workspace() or not pr:
        raise ValueError("没有可用的主题工程，请从文件导入。")
    package = next((p for p in pr["packages"] if p["version"] == pr["version"]), None)
    if package:
        path = lib.project / package["path"]
        base = lib.project / ("shelved" if pr.get("shelved") else "dist")
        if path.resolve() != path or not path.is_relative_to(base):
            raise ValueError("主题包已移动，请刷新。")
        if package_meta(path) != (item["id"], pr["version"]):
            raise ValueError("留存包与主题或版号不符，请刷新。")
        return path
    return preview_folder(item["id"], pr).parent


def export_one(wind, key, folder, removal=False):
    safe_part(key)
    # 先在目标卷中导出并核验，最后在 Windows 上以不覆盖的方式改名。
    with tempfile.TemporaryDirectory(dir=folder) as temp:
        path = Path(temp) / "export.wtheme"
        wind.cli("theme", "export", key, str(path))
        name, version = package_meta(path)
        with ZipFile(path) as z:
            if z.testzip() is not None:
                raise ValueError("导出包校验失败。")
        if removal:
            wind.cli("theme", "preview", str(path))
        stem = key + ("-v" + re.sub(r"[^0-9a-zA-Z.+_-]", "_", version) if version else "")
        dest = folder / (stem + ".wtheme")
        i = 1
        while dest.exists():
            i += 1
            dest = folder / f"{stem} ({i}).wtheme"
        path.rename(dest)
        return dest


def installed_folder(row):
    folder = Path(row.get("dir", ""))
    if (not folder.is_absolute() or folder.name != row["name"] or folder.resolve() != folder
            or not (folder / "theme.toml").is_file()):
        raise ValueError("清风未确认安装目录，已保留主题。")
    return folder


def replacement_state(wind, key):
    row = wind.installed_info(key)
    if not row or row.get("builtin", True) or row["name"] != key:
        raise ValueError("无法确认用户主题，不能覆盖。")
    folder = installed_folder(row)
    files = {}
    for file in folder.rglob("*"):
        if file.resolve() != file:
            raise ValueError("安装目录含重定向，不能覆盖。")
        if file.is_file():
            files[file.relative_to(folder).as_posix()] = digest(file)
    meta = tomllib.loads((folder / "theme.toml").read_text("utf-8-sig"))["meta"]
    if meta.get("name") != key:
        raise ValueError("主题名与安装 ID 不符，保留原版。")
    return folder, files, str(meta.get("version", ""))


def verify_installed(row, backup):
    """卸载或覆盖前保证安装目录内的全部文件都有备份。"""
    folder = installed_folder(row)
    with ZipFile(backup) as z:
        files = set(z.namelist())
        for file in folder.rglob("*"):
            rel = file.relative_to(folder).as_posix()
            if file.resolve() != file:
                raise ValueError("安装目录含重定向，已保留主题。")
            if file.is_file():
                if rel in files:
                    with z.open(rel) as fp:
                        if hashlib.file_digest(fp, "sha256").digest() == digest(file):
                            continue
                raise ValueError(f"备份未完整包含 {rel}，已保留主题。")


def check(action, key, rows, current):
    if action == "install":
        if key.casefold() in {k.casefold() for k in rows}:
            raise ValueError("已安装，不覆盖。")
        return
    if key not in rows:
        raise ValueError("未安装。")
    if action == "remove":
        if rows[key]["builtin"]:
            raise ValueError("内置主题不能卸载。")
        if current == key:
            raise ValueError("正在使用，请先换用其他主题。")


class Batch:
    def __init__(self, lib):
        self.lib = lib
        self.jobs = {}

    def guard(self):
        if self.lib.trial or self.lib.get("trial"):
            raise ValueError("请先退出临时试打。")

    def plan(self, action, keys=(), files=(), folder=None):
        self.jobs.clear()
        self.guard()
        if action not in ("install", "remove", "backup") or (files and (keys or action != "install")):
            raise ValueError("无效的主题操作。")
        self.action = action
        self.wind = self.lib.wind
        self.folder = None
        if action == "backup":
            if not folder or not Path(folder).is_absolute() or not Path(folder).is_dir():
                raise ValueError("请选择备份目录。")
            self.folder = Path(folder).resolve()
        elif action == "remove":
            self.folder = self.lib.profile / "Backups" / "Uninstalled" / datetime.now().strftime("%Y%m%d-%H%M%S-%f")
        rows, current = self.wind.listing()
        seen, entries, skipped = set(), [], []
        for requested in dict.fromkeys(files or keys):
            label = Path(requested).name if files else requested
            try:
                source = None
                if files:
                    source = Path(requested)
                    key, version = package_meta(source)
                else:
                    item = self.lib.items.get(requested)
                    if not item:
                        raise ValueError("主题列表已变化，请刷新。")
                    key, version = item["id"], item.get("version", "")
                    if action == "install" and item.get("installed") is not False:
                        raise ValueError("已安装，不覆盖。")
                    if action != "install" and item.get("installed") is False:
                        raise ValueError("未安装。")
                if key.casefold() in seen:
                    raise ValueError("已选择同名主题。")
                previous = None
                if files and key in rows:
                    if rows[key]["builtin"]:
                        raise ValueError("内置主题不能覆盖。")
                    previous = replacement_state(self.wind, key)
                else:
                    check(action, key, rows, current)
                if action == "install" and not files:
                    source = project_source(self.lib, item)
                token = secrets.token_hex(16)
                stamp = digest(source if source.is_file() else source / "theme.toml") if source else None
                self.jobs[token] = (key, source, stamp, previous)
                seen.add(key.casefold())
                origin = ("工程临时制包" if source.is_dir() else source.name) if source else ""
                entry = dict(token=token, key=key, version=version, origin=origin)
                if previous:
                    if not self.folder:
                        self.folder = self.lib.profile / "Backups" / "Overwritten" / datetime.now().strftime("%Y%m%d-%H%M%S-%f")
                    entry.update(replace=True, previous=previous[2], active=current == key)
                entries.append(entry)
            except (OSError, ValueError, KeyError, TypeError, BadZipFile, RuntimeError, EOFError) as e:
                skipped.append(dict(key=label, error=str(e)))
        return dict(entries=entries, skipped=skipped, folder=str(self.folder or ""))

    def execute(self, token, overwrite=False):
        if token not in self.jobs or self.wind is not self.lib.wind:
            raise ValueError("请重新确认主题清单。")
        key, source, stamp, previous = self.jobs.pop(token)
        self.guard()
        rows, current = self.wind.listing()
        if previous:
            if overwrite is not True:
                raise ValueError("未确认覆盖，已保留原版。")
            if key not in rows or rows[key]["builtin"] or replacement_state(self.wind, key) != previous:
                raise ValueError("已安装的主题有变化，请重新确认。")
        else:
            check(self.action, key, rows, current)
        if self.action == "install":
            with tempfile.TemporaryDirectory() as tmp:
                path = Path(tmp) / "install.wtheme"
                if source.is_dir():
                    if source.resolve() != source or (source / "theme.toml").resolve() != source / "theme.toml":
                        raise ValueError("工程路径已变化。")
                    build_project(source, path)
                    with ZipFile(path) as z:
                        actual = hashlib.sha256(z.read("theme.toml")).digest()
                else:
                    shutil.copyfile(source, path)
                    actual = digest(path)
                if actual != stamp or package_meta(path)[0] != key:
                    raise ValueError("待安装内容已变化，请重新确认。")
                self.wind.cli("theme", "preview", str(path))
                if previous:
                    return self.replace(key, path, previous)
                self.wind.cli("theme", "import", str(path))
            after, _ = self.wind.listing()
            if not any(k not in rows and (k == key or r.get("display_name") == key) for k, r in after.items()):
                raise RuntimeError("清风未确认安装结果，请刷新。")
            return ""
        if self.action == "backup":
            return str(export_one(self.wind, key, self.folder))
        self.folder.mkdir(parents=True, exist_ok=True)
        backup = export_one(self.wind, key, self.folder, removal=True)
        row = self.wind.installed_info(key)
        if not row or row.get("builtin", True):
            raise ValueError("未能确认用户主题。")
        verify_installed(row, backup)
        self.guard()
        check("remove", key, *self.wind.listing())
        self.wind.remove_theme(key)
        if key in self.wind.listing()[0]:
            raise RuntimeError("清风列表中仍存在该主题，请刷新核对。")
        return str(backup)

    def replace(self, key, path, previous):
        self.folder.mkdir(parents=True, exist_ok=True)
        backup = export_one(self.wind, key, self.folder, removal=True)
        if package_meta(backup)[0] != key:
            raise ValueError("备份的主题 ID 不匹配，已取消覆盖。")
        row = self.wind.installed_info(key)
        if not row or row.get("builtin", True):
            raise ValueError("未能确认原版，已取消覆盖。")
        verify_installed(row, backup)
        self.guard()
        if replacement_state(self.wind, key) != previous:
            raise ValueError("安装内容已变化，已取消覆盖。")
        try:
            self.wind.cli("theme", "import", str(path), "--id", key, "--force")
            folder, files, _ = replacement_state(self.wind, key)
            with ZipFile(path) as z:
                expected = {name for name in z.namelist() if name == "theme.toml"
                            or (name.startswith("assets/") and not name.endswith("/"))}
                if folder != previous[0] or not expected.issubset(files):
                    raise ValueError("主题文件不完整。")
                for name in expected:
                    with z.open(name) as stream:
                        if hashlib.file_digest(stream, "sha256").digest() != files[name]:
                            raise ValueError("安装内容与主题包不一致。")
        except Exception as exc:
            raise RuntimeError(f"未能确认覆盖结果。{exc} 原版备份在 {backup}") from exc
        return "已覆盖，原版备份在 " + str(backup)
