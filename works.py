"""作品库只索引工作资料。显式收录的图片独立保存，不参与清风安装和打包。"""
import argparse
import base64
import hashlib
import os
from pathlib import Path
import re
import shutil
import tempfile
import tomllib
from urllib.parse import unquote
from zipfile import ZipFile, BadZipFile

from wind import LOCAL, PROJECT, installed_path, project_index, describe, stage_of

STORE = PROJECT / "Product/theme-manager/作品素材"
IMAGES = {".png", ".webp", ".jpg", ".jpeg", ".gif", ".avif"}
CATEGORIES = ("预览", "原稿", "参考", "过程")
HISTORIC = LOCAL.get("aliases", {})


def configure(project):
    # One local source per backend process. No code is run from a selected folder.
    global PROJECT, STORE
    PROJECT = project
    STORE = PROJECT / "Product/theme-manager/作品素材"

MEDIA_URL = "https://photos.invalid/"

def safe_file(path, root):
    return path.is_file() and path.resolve().is_relative_to(root)


def version_number(version):
    return tuple(map(int, re.findall(r"\d+", version)[:4]))


def package_meta(path):
    with ZipFile(path) as z:
        if z.getinfo("theme.toml").file_size > 4 * 1024**2:
            raise ValueError("主题配置过大")
        return tomllib.loads(z.read("theme.toml").decode("utf-8-sig"))["meta"]


def discover():
    projects = {k: v for k, v in project_index(PROJECT).items()
                if v["path"] != "themes/通用模板"}
    packages = list((PROJECT / "dist").glob("*.wtheme"))
    for pattern in ("*/*.wtheme", "*/*/*.wtheme"):
        packages.extend((PROJECT / "shelved").glob(pattern))
    for path in packages:
        try:
            shelf = path.parent != PROJECT / "dist"
            if not safe_file(path, PROJECT / ("shelved" if shelf else "dist")):
                continue
            meta = package_meta(path)
            key, version = meta["name"], str(meta["version"])
            if shelf and key not in projects:
                projects[key] = dict(path=path.parent.relative_to(PROJECT).as_posix(),
                                     version=version, shelved=True, meta=meta)
            pr = projects.get(key)
            if pr and bool(pr.get("shelved")) == shelf:
                pr.setdefault("packages", []).append(dict(version=version, path=path.relative_to(PROJECT).as_posix()))
        except (OSError, KeyError, ValueError, TypeError, BadZipFile, RuntimeError):
            continue
    for pr in projects.values():
        # 历史试打包可能比确认后的首发包版号高，先匹配工程，再列其余版本。
        pr.setdefault("packages", []).sort(key=lambda p: (p["version"] == pr["version"],
                                                        version_number(p["version"])), reverse=True)
    return projects


def merge(items, wind, author=""):
    projects = discover()
    result = []
    for item in items:
        result.append(dict(item, installed=True, project=projects.pop(item["id"], None)))
    for key, pr in projects.items():
        folder = PROJECT / pr["path"]
        meta = pr.get("meta", {})
        row = dict(name=key, version=pr["version"], builtin=False, author=meta.get("author", ""))
        work = describe(row, folder.parent, wind.pinyin, wind.engine, folder=folder, metadata=meta)
        if pr.get("shelved"):
            work["updated"] = (PROJECT / pr["packages"][0]["path"]).stat().st_mtime_ns // 1000000
        work.update(installed=False, project=pr)
        result.append(work)
    # 即使工程已经移走、主题已卸载，也能找到主动收录过的资料。
    known = {item["id"] for item in result}
    if STORE.is_dir() and STORE.resolve() == STORE:
        for folder in STORE.iterdir():
            if folder.name in known or not folder.is_dir() or folder.resolve() != folder:
                continue
            if not next(photos(folder), None):
                continue
            work = describe(dict(name=folder.name, version="", builtin=False), STORE, wind.pinyin,
                            wind.engine, folder=folder)
            work.update(installed=False, project=None, savedOnly=True)
            result.append(work)
    identify(result, author)
    return result


def identify(items, author):
    wanted = author.strip().casefold()
    for work in items:
        # 显式作者优先。旧主题没有作者时才匹配 ID 的完整首段。
        actual = str(work.get("author") or "").strip()
        if not actual and "·" in work["id"]:
            actual = work["id"].split("·", 1)[0].strip()
        work["mine"] = bool(wanted and not work.get("builtin") and actual.casefold()==wanted)
        work["stage"] = stage_of(work["mine"], work.get("version",""), work.get("builtin",False))


def photos(folder, recursive=True):
    if not folder.is_dir() or not folder.resolve().is_relative_to(PROJECT):
        return
    for base, dirs, names in os.walk(folder):
        dirs[:] = sorted(d for d in dirs if recursive and d not in ("node_modules", "assets", "tools")
                         and not d.startswith(".") and not (Path(base)/d).is_symlink())
        for name in sorted(names):
            file = Path(base) / name
            if file.suffix.lower() in IMAGES and not name.startswith("."):
                yield file


def safe_part(text):
    if (not text or text in (".", "..") or text != Path(text).name or text[-1] in ". "
            or re.search(r'[<>:"/\\|?*\x00-\x1f]', text) or re.match(r"(?i)^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", text)):
        raise ValueError("无效的作品目录名")
    return text


def album_root(key):
    dest = STORE / safe_part(key)
    if STORE.resolve() != STORE or dest.resolve() != dest:
        raise ValueError("作品素材目录不可重定向")
    return dest


def preserve(key, version, category, source):
    if category not in CATEGORIES or source.suffix.lower() not in IMAGES or not source.is_file():
        raise ValueError("请选择 PNG、WebP、JPEG、GIF 或 AVIF 图片。")
    folder = album_root(key) / safe_part(version or "未标版号") / category
    if folder.resolve() != folder:
        raise ValueError("素材目录不可重定向")
    folder.mkdir(parents=True, exist_ok=True)
    with source.open("rb") as stream:
        data = stream.read(16)
        if not (data.startswith((b"\x89PNG\r\n\x1a\n", b"\xff\xd8\xff", b"GIF87a", b"GIF89a"))
                or data.startswith(b"RIFF") and data[8:12] == b"WEBP" or data[4:12] in (b"ftypavif", b"ftypavis")):
            raise ValueError("无法识别图片格式")
        stream.seek(0)
        digest = hashlib.file_digest(stream, "sha256").digest()
        for other in photos(folder, False):
            if safe_file(other, folder) and source.stat().st_size == other.stat().st_size:
                with other.open("rb") as saved:
                    if hashlib.file_digest(saved, "sha256").digest() == digest:
                        return other
        dest = folder / source.name
        if dest.exists():
            dest = folder / (source.stem + "-" + digest.hex()[:10] + source.suffix)
        stream.seek(0)
        # 临时文件与目标同盘，在 Windows 上 rename 遇到已有目标会报错。
        with tempfile.NamedTemporaryFile(dir=folder, delete=False, suffix=".part") as output:
            temp = Path(output.name)
        try:
            with temp.open("wb") as output:
                shutil.copyfileobj(stream, output)
            with temp.open("rb") as copy:
                if hashlib.file_digest(copy, "sha256").digest() != digest:
                    raise ValueError("源图片正在变化，请重试。")
            if dest.exists():
                raise FileExistsError("同名版本已存在，原件保持不变。")
            temp.rename(dest)
        finally:
            temp.unlink(missing_ok=True)
    return dest


def sources(pr):
    folder = PROJECT / pr["path"]
    if pr.get("shelved"):
        return {"原稿": folder / "source"}
    relative = folder.relative_to(PROJECT / "themes").as_posix()
    alias = HISTORIC.get(relative, relative) if str(PROJECT) == str(Path(LOCAL.get("project") or PROJECT)) else relative
    return {"原稿": PROJECT / "source" / alias,
            "参考": PROJECT / "Reference" / relative,
            "试作": PROJECT / "experiments" / relative}


def album(item):
    key, pr = item["id"], item.get("project")
    roots, docs, files, entries = {}, {}, {}, []
    seen = set()

    def add(path, category, root, label="", version="", saved=False):
        if path.suffix.lower() not in IMAGES or not safe_file(path, root):
            return
        path = path.resolve()
        if path in seen:
            return
        seen.add(path)
        info = path.stat()
        rel = path.relative_to(PROJECT).as_posix()
        token = hashlib.sha256(f"{key}:{rel}:{info.st_mtime_ns}:{info.st_size}".encode()).hexdigest()
        files[token] = str(path)
        entries.append(dict(id=token, url=MEDIA_URL + token, path=rel, name=label or path.stem,
                            category=category, saved=saved, version=version, bytes=info.st_size))

    try:
        store = album_root(key)
        if store.is_dir():
            roots["馆藏"] = store
            for v in sorted(store.iterdir(), key=lambda f: version_number(f.name), reverse=True):
                for group in CATEGORIES:
                    for file in photos(v / group):
                        add(file, group, store, version="" if v.name=="未标版号" else v.name, saved=True)
    except (ValueError, OSError):
        pass
    if pr:
        folder = PROJECT / pr["path"]
        if folder.resolve() != folder or folder.relative_to(PROJECT).parts[0] not in ("themes", "shelved"):
            raise ValueError("作品目录已变化，请刷新。")
        for name in ("README.md", "CHANGELOG.md"):
            path = folder / name
            if safe_file(path, folder):
                docs[name] = path
        if pr["packages"]:
            roots["包目录"] = (PROJECT / pr["packages"][0]["path"]).parent
        paths = sources(pr)
        for group, root in paths.items():
            if root.is_dir() and root.resolve() == root:
                roots[group] = root
        for file in [*photos(folder, False), *photos(folder / "previews")]:
            add(file, "预览", folder, "市场封面" if file.name == "preview.png" else "")
        # 只收录该款 README 明确选用的试作图，跳过批量测试帧和其他作品。
        if "README.md" in docs:
            text = docs["README.md"].read_text("utf-8-sig", errors="replace")
            for label, href in re.findall(r"\[([^\]\n]*)\]\(([^)\n]+)\)", text):
                href = unquote(href.split("#")[0])
                if not href or ":" in href or Path(href).anchor or "\\" in href:
                    continue
                file = Path(os.path.abspath(folder / href))
                if file.suffix.lower() not in IMAGES:
                    continue
                for group, root in paths.items():
                    if file.is_relative_to(root) and root.resolve() == root:
                        version = re.search(r"(?<!\d)\d+\.\d+\.\d+", file.relative_to(root).as_posix())
                        add(file, "过程" if group == "试作" else group, root, label,
                            version.group() if version else "")
        for group in ("原稿", "参考"):
            if group in roots:
                for file in photos(roots[group]):
                    add(file, group, roots[group])
    # 归档后仍保留原文件，界面只显示一份相同内容。
    unique, by_size = [], {}
    for entry in entries:
        by_size.setdefault(entry["bytes"], []).append(entry)
    for group in by_size.values():
        hashes = set()
        for entry in group:
            if len(group) > 1:
                with Path(files[entry["id"]]).open("rb") as f:
                    digest = hashlib.file_digest(f, "sha256").digest()
                if digest in hashes:
                    continue
                hashes.add(digest)
            unique.append(entry)
    unique.sort(key=lambda e: (("预览","过程","原稿","参考").index(e["category"]), not e["saved"],
                              0 if "横排预览" in e["name"] else 1 if "市场封面" in e["name"] else 2))
    if pr and pr["packages"] and not (folder / "preview.png").exists():
        package = pr["packages"][0]
        path = PROJECT / package["path"]
        try:
            if not safe_file(path, PROJECT / Path(package["path"]).parts[0]):
                raise ValueError("包路径已变化")
            with ZipFile(path) as z:
                size = z.getinfo("preview.png").file_size
                if size <= 4 * 1024**2:
                    picture = z.read("preview.png")
                    if picture.startswith(b"\x89PNG\r\n\x1a\n") and not any(
                            x["bytes"] == size and Path(files[x["id"]]).read_bytes() == picture for x in unique):
                        unique.insert(sum(x["category"] == "预览" for x in unique),
                                      dict(id="cover", category="预览", version=package["version"],
                                           name="包内封面", path=package["path"] + " / preview.png",
                                           url="data:image/png;base64," + base64.b64encode(picture).decode(),
                                           bytes=size, saved=False))
        except (OSError, KeyError, ValueError, BadZipFile, RuntimeError):
            pass
    return dict(images=unique, folders=list(roots), docs=list(docs)), files, roots, docs


def compare(item, user_root):
    pr = item.get("project")
    if not pr or pr.get("shelved") or not item["installed"] or item["builtin"]:
        return None
    a = PROJECT / pr["path"]
    b = installed_path(user_root, item["id"])
    def content(root):
        result = {}
        for path in [root / "theme.toml", *(root / "assets").rglob("*")]:
            if path.is_dir():
                continue
            if not safe_file(path, root):
                raise ValueError("主题文件缺失或路径异常")
            with path.open("rb") as f:
                result[path.relative_to(root).as_posix()] = hashlib.file_digest(f, "sha256").digest()
        return result
    left, right = content(a), content(b)
    changes = []
    for k in sorted(left.keys() | right.keys()):
        if left.get(k) == right.get(k):
            continue
        kind = "仅安装版" if k not in left else "仅工程" if k not in right else "内容不同"
        if k == "theme.toml":
            def read_config(folder):
                return tomllib.loads((folder / k).read_text("utf-8-sig"))
            try:
                kind = "配置项不同" if read_config(a) != read_config(b) else "文本不同，配置项一致"
            except ValueError:
                kind = "配置文本不同，解析失败"
        changes.append(f"【{kind}】 {k}")
    return changes


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="将制作中选定的图片收入作品库，保留原件。")
    parser.add_argument("key")
    parser.add_argument("files", nargs="+", type=Path)
    parser.add_argument("--category", choices=CATEGORIES, default="预览")
    parser.add_argument("--version")
    args = parser.parse_args()
    project = discover().get(args.key)
    if not project:
        parser.error("请指定已有工程的完整主题 ID")
    for file in args.files:
        print(preserve(args.key, args.version or project["version"], args.category, file))
