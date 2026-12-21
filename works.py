"""图集从主题工程读取。精选图片写入本款配置的预览目录，不参与主题打包。"""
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

from workspace import as_layout, legacy
from wind import LOCAL, PROJECT, installed_path, project_index, describe, stage_of

IMAGES = {".png", ".webp", ".jpg", ".jpeg", ".gif", ".avif"}
CATEGORIES = ("预览", "过程")
HISTORIC = LOCAL.get("aliases", {})


def configure(project):
    # One local source per backend process. No code is run from a selected folder.
    global PROJECT
    PROJECT = project

MEDIA_URL = "https://photos.invalid/"

def safe_file(path, root):
    return path.is_file() and path.resolve().is_relative_to(root)


def version_number(version):
    return tuple(map(int, re.findall(r"\d+", version)[:4]))


LOG_DATE = re.compile(r"(?<!\d)\d{4}(?:\s*年\s*\d{1,2}\s*月\s*\d{1,2}\s*日|-\d{1,2}-\d{1,2}(?!\d))")
LOG_VERSION = re.compile(r"(?<![\d.])[vV]?(\d+\.\d+(?:\.\d+)?)(?![\d.])")
LOG_CHECKSUM = re.compile(r"SHA[- ]?\d+|MD5|[a-f\d]{32,}|校验值", re.I)


def change_summary(body):
    """从原文摘取一句，跳过附件、校验值及 Markdown 标记。"""
    for line in body.splitlines():
        line = line.strip()
        if "原路径缺件" in line or "原件缺失" in line:
            continue
        if not line or line.startswith(("#", "|", "```", "![")):
            continue
        line = re.sub(r"!?\[([^\]]*)\]\([^)]+\)", r"\1", line)
        line = re.sub(r"^(?:[-+*]|\d+[.)])\s+", "", line).replace("`", "").replace("**", "")
        for sentence in re.split(r"(?<=[。！？])", line):
            sentence = sentence.strip(" \t·:：，,")
            if not sentence or LOG_CHECKSUM.search(sentence) or re.match(r"^(?:正式包|候选包|预览图|工作配置|下载链接|逐文件核对)", sentence):
                continue
            if len(sentence) > 90:
                cut = max(sentence.rfind(mark, 45, 89) for mark in "，；、 ")
                return sentence[:cut if cut > 0 else 88].rstrip().rstrip("…") + "……"
            return sentence
    return ""


def parse_changelog(path, limit=4):
    """优先取标题中的日期，兼容正文开头标注日期的旧记录。"""
    text = path.read_text("utf-8-sig", errors="replace")
    parts = re.split(r"^##[ \t]+(.+)$", text, flags=re.MULTILINE)
    entries = []
    for heading, body in zip(parts[1::2], parts[2::2]):
        title = heading.strip()
        date_match = LOG_DATE.search(title)
        if date_match:
            title = title[:date_match.start()] + title[date_match.end():]
        else:
            first = body.lstrip(" \t\n-*")
            date_match = LOG_DATE.match(first)
            if date_match:
                body = first[date_match.end():].lstrip(" 。·-:：，,")
        date = re.sub(r"\s+", "", date_match.group()) if date_match else ""
        match = LOG_VERSION.search(title)
        version = match.group(1) if match else ""
        if match:
            title = title[:match.start()] + title[match.end():]
        title = re.sub(r"[·—-]\s*[·—-]", "·", title).strip(" \t·—-:：")
        entries.append(dict(version=version, title=title, date=date, summary=change_summary(body)))
        if len(entries) >= limit:
            break
    return entries


def package_meta(path):
    with ZipFile(path) as z:
        if z.getinfo("theme.toml").file_size > 4 * 1024**2:
            raise ValueError("主题配置过大")
        return tomllib.loads(z.read("theme.toml").decode("utf-8-sig"))["meta"]


def discover(layout=None):
    layout = layout or legacy(PROJECT)
    projects = project_index(layout)
    packages = [(folder/name, role=="archive") for role in ("packages","archive")
                for folder, files, _ in layout.walk(role) for name in files if name.lower().endswith(".wtheme")]
    for path, shelf in sorted(packages):
        try:
            if path.resolve() != path or not path.is_file():
                continue
            meta = package_meta(path)
            key, version = meta["name"], str(meta["version"])
            if not isinstance(key, str) or not key.strip():
                continue
            if not shelf:
                # dist 中没有对应源工程的旧作也可单独浏览，按数字版号选取成品。
                entry = projects.setdefault(key, dict(packageOnly=True))
                if entry.get("packageOnly") and ("version" not in entry or
                        version_number(version) > version_number(entry["version"])):
                    entry.update(path=layout.relative(path), version=version, meta=meta)
            if shelf and key not in projects:
                projects[key] = dict(path=layout.relative(path.parent),
                                     version=version, shelved=True, meta=meta)
            pr = projects.get(key)
            if pr and bool(pr.get("shelved")) == shelf:
                pr.setdefault("packages", []).append(dict(version=version, path=layout.relative(path)))
        except (OSError, KeyError, ValueError, TypeError, BadZipFile, RuntimeError):
            continue
    for pr in projects.values():
        # 历史试打包可能比确认后的首发包版号高，先匹配工程，再列其余版本。
        pr.setdefault("packages", []).sort(key=lambda p: (p["version"] == pr["version"],
                                                        version_number(p["version"])), reverse=True)
    return projects


def merge(items, wind, author="", layout=None):
    layout = layout or legacy(PROJECT)
    projects = discover(layout)
    result = []
    for item in items:
        pr = projects.pop(item["id"], None)
        merged = dict(item, installed=True, project=pr)
        # 有编辑源时卡片和搜索使用工程文案，保留安装版的运行信息。
        if pr and pr.get("editable"):
            if isinstance(pr.get("description"),str):
                merged["description"] = pr["description"]
            if isinstance(pr.get("tags"),str):
                merged["tags"] = [s.strip() for s in re.split("[,，、]",pr["tags"]) if s.strip()]
        result.append(merged)
    for key, pr in projects.items():
        folder = layout.resolve(pr["path"])
        meta = pr.get("meta", {})
        row = dict(name=key, version=pr["version"], builtin=False, author=meta.get("author", ""))
        work = describe(row, folder.parent, wind.pinyin, wind.engine, folder=folder, metadata=meta)
        if pr.get("shelved") and pr["packages"]:
            work["updated"] = layout.resolve(pr["packages"][0]["path"],"archive").stat().st_mtime_ns // 1000000
        work.update(installed=False, project=pr)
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


def photos(folder, recursive=True, layout=None):
    layout = layout or legacy(PROJECT)
    if not folder.is_dir() or folder.resolve() != folder or not layout.contains(folder):
        return
    for base, dirs, names in os.walk(folder):
        dirs[:] = sorted(d for d in dirs if recursive and d not in ("node_modules", "assets", "tools")
                         and not d.startswith(".") and not layout.ignored(Path(base)/d) and (Path(base)/d).resolve() == Path(base)/d)
        for name in sorted(names):
            file = Path(base) / name
            if file.suffix.lower() in IMAGES and not name.startswith("."):
                yield file


def safe_part(text):
    if (not text or text in (".", "..") or text != Path(text).name or text[-1] in ". "
            or re.search(r'[<>:"/\\|?*\x00-\x1f]', text) or re.match(r"(?i)^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", text)):
        raise ValueError("无效的作品目录名")
    return text


VERSION = re.compile(r"^[vV]?(\d+\.\d+\.\d+)(?:[-_ ]|$)")


def preview_info(path):
    """既有展示图保持原名，同时支持按版本分目录的图组。"""
    match = VERSION.match(path.stem)
    title = path.stem[match.end():] if match else path.stem
    version = match or next((m for part in path.parts[:-1] if (m := VERSION.match(part))), None)
    process = title.startswith("过程-")
    return ("过程" if process else "预览", version[1] if version else "",
            title.removeprefix("过程-") or path.stem)


def project_folder(key, project, layout):
    if not project or project.get("shelved") or project.get("packageOnly"):
        raise ValueError("请先选择有本地工程的主题。")
    folder = layout.resolve(project["path"], "projects")
    config = folder / "theme.toml"
    if (config.resolve() != config or not config.is_file()
            or tomllib.loads(config.read_text("utf-8-sig")).get("meta", {}).get("name") != key):
        raise ValueError("主题工程已变化或目录被重定向，请刷新后重试。")
    return folder


def preview_folder(key, project, layout=None):
    layout = layout or legacy(PROJECT)
    name = layout.options["previewName"]
    if not name:
        raise ValueError("未启用预览图留存目录。")
    target = project_folder(key, project, layout) / name
    if target.resolve() != target or layout.ignored(target):
        raise ValueError("预览目录不可用。")
    return target


def preserve(key, version, category, source, project=None, layout=None):
    if category not in CATEGORIES or source.suffix.lower() not in IMAGES or not source.is_file():
        raise ValueError("请选择 PNG、WebP、JPEG、GIF 或 AVIF 预览图或过程图。")
    if version and not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise ValueError("版本号请填写三段数字或留空。")
    if project is None:
        project = discover(layout).get(key)
    folder = preview_folder(key, project, layout)
    title = preview_info(Path(source.name))[2]
    prefix = (version + "-" if version else "") + ("过程-" if category == "过程" else "")
    name = safe_part(prefix + title + source.suffix)
    with source.open("rb") as stream:
        data = stream.read(16)
        if not (data.startswith((b"\x89PNG\r\n\x1a\n", b"\xff\xd8\xff", b"GIF87a", b"GIF89a"))
                or data.startswith(b"RIFF") and data[8:12] == b"WEBP" or data[4:12] in (b"ftypavif", b"ftypavis")):
            raise ValueError("无法识别图片格式")
        stream.seek(0)
        digest = hashlib.file_digest(stream, "sha256").digest()
        folder.mkdir(exist_ok=True)
        for other in photos(folder, layout=layout):
            if safe_file(other, folder) and source.stat().st_size == other.stat().st_size:
                with other.open("rb") as saved:
                    if hashlib.file_digest(saved, "sha256").digest() == digest:
                        return other
        dest = folder / name
        if dest.exists():
            dest = folder / (dest.stem + "-" + digest.hex()[:10] + dest.suffix)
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


def sources(pr, layout=None):
    layout = layout or legacy(PROJECT)
    folder = layout.resolve(pr["path"], "projects", "archive")
    if pr.get("shelved"):
        sub = layout.options["archiveSource"]
        return {"原稿": folder/sub} if sub else {}
    relative = folder.relative_to(layout.roots["projects"]).as_posix()
    paths = {}
    for role, title in (("originals","原稿"), ("drafts","试作")):
        root = layout.roots.get(role)
        if root is None:
            continue
        part = relative
        if role=="originals" and (not LOCAL.get("project") or
                                  layout.roots["projects"].parent == Path(LOCAL["project"])):
            part = HISTORIC.get(relative, relative)
        path = root/part
        if path.is_relative_to(root) and path.resolve()==path and not layout.ignored(path):
            paths[title] = path
    return paths


def album(item, layout=None):
    layout = layout or legacy(PROJECT)
    key, pr = item["id"], item.get("project")
    roots, docs, files, entries = {}, {}, {}, []
    seen = set()

    def add(path, category, root, label="", version="", saved=False):
        if layout.ignored(path) or path.suffix.lower() not in IMAGES or not safe_file(path, root):
            return
        path = path.resolve()
        if path in seen:
            return
        seen.add(path)
        info = path.stat()
        rel = layout.relative(path)
        token = hashlib.sha256(f"{key}:{rel}:{info.st_mtime_ns}:{info.st_size}".encode()).hexdigest()
        files[token] = str(path)
        entries.append(dict(id=token, url=MEDIA_URL + token, path=rel, name=label or path.stem,
                            category=category, saved=saved, version=version, bytes=info.st_size,
                            modified=info.st_mtime_ns//1_000_000))

    if pr and not pr.get("packageOnly"):
        folder = layout.resolve(pr["path"],"projects","archive")
        if not folder.is_dir():
            raise ValueError("作品目录已变化，请刷新。")
        for name in ("README.md", "CHANGELOG.md"):
            path = folder / name
            if safe_file(path, folder):
                docs[name] = path
        paths = sources(pr, layout)
        for group, root in paths.items():
            if not layout.ignored(root) and root.is_dir() and root.resolve() == root:
                roots[group] = root
        previews = folder / layout.options["previewName"]
        if layout.options["previewName"] and previews.is_dir() and previews.resolve() == previews and not layout.ignored(previews):
            roots["预览目录"] = previews
            for file in photos(previews, layout=layout):
                category, version, label = preview_info(file.relative_to(previews))
                add(file, category, previews, label, version, saved=True)
        for file in photos(folder, False, layout):
            add(file, "预览", folder, "市场封面" if file.name == "preview.png" else "")
        # 试作图只读 README 指定的文件，避免扫描临时测试帧。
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
                        add(file, "过程" if group == "试作" else group, root, label.removeprefix("!["),
                            version.group() if version else "")
        if "原稿" in roots:
            for file in photos(roots["原稿"], layout=layout):
                add(file, "原稿", roots["原稿"])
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
    unique.sort(key=lambda e: (("预览","过程","原稿").index(e["category"]), not e["saved"],
                              0 if "横排预览" in e["name"] else 1 if "市场封面" in e["name"] else 2))
    if pr and pr["packages"] and (pr.get("packageOnly") or not (folder / "preview.png").exists()):
        package = pr["packages"][0]
        try:
            path = layout.resolve(package["path"], "packages", "archive")
            if not path.is_file():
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
                                           bytes=size, saved=False, modified=path.stat().st_mtime_ns//1_000_000))
        except (OSError, KeyError, ValueError, BadZipFile, RuntimeError):
            pass
    writable = bool(pr and pr.get("editable") and layout.options["previewName"])
    timeline = []
    if "CHANGELOG.md" in docs:
        try:
            timeline = parse_changelog(docs["CHANGELOG.md"])
        except OSError:
            timeline = []
    return dict(images=unique, folders=list(roots), docs=list(docs), canSave=writable, timeline=timeline), files, roots, docs


def compare(item, user_root, layout=None):
    pr = item.get("project")
    if not pr or pr.get("shelved") or pr.get("packageOnly") or not item["installed"] or item["builtin"]:
        return None
    a = (layout or legacy(PROJECT)).resolve(pr["path"],"projects")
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
    parser = argparse.ArgumentParser(description="将选定图片保存到本款工程的预览目录，保留原件。")
    parser.add_argument("key")
    parser.add_argument("files", nargs="+", type=Path)
    parser.add_argument("--category", choices=CATEGORIES, default="预览")
    parser.add_argument("--version")
    args = parser.parse_args()
    project = discover().get(args.key)
    if not project:
        parser.error("请指定已有工程的完整主题 ID")
    for file in args.files:
        version = args.version if args.version is not None else project["version"]
        print(preserve(args.key, version, args.category, file, project))


def _walk_assets(root, owners, category, token_prefix, start=None, layout=None):
    images, files, skipped = [], {}, []
    def failed(error):
        skipped.append(str(error.filename))
    def direct(path):
        try:
            return (not layout or (not layout.ignored(path) and path not in layout.roots.values())) and not path.is_symlink() and path.resolve() == path
        except (OSError, RuntimeError):
            return False
    for base, folders, names in os.walk(start or root, onerror=failed):
        folder = Path(base)
        folders[:] = sorted((d for d in folders if not d.startswith(".") and direct(folder/d)), key=str.casefold)
        relative = folder.relative_to(root)
        owner = next((owners[f.as_posix()] for f in (relative, *relative.parents)
                      if f.as_posix() in owners), None)
        for name in sorted(names, key=str.casefold):
            path = folder / name
            if path.suffix.lower() not in IMAGES | {".svg", ".bmp", ".ico"}:
                continue
            try:
                if not direct(path) or not path.is_file():
                    continue
                info = path.stat()
            except OSError as error:
                failed(error)
                continue
            rel = path.relative_to(root).as_posix()
            token = hashlib.sha256(f"{token_prefix}:{rel}:{info.st_mtime_ns}:{info.st_size}".encode()).hexdigest()
            files[token] = str(path)
            images.append(dict(id=token, url=MEDIA_URL+token, path=rel, name=name, category=category, owner=owner,
                               folder=relative.as_posix(), bytes=info.st_size, modified=info.st_mtime_ns//1_000_000))
    return dict(images=images, files=files, skipped=len(skipped), owners=owners)


def source_index(project, items, owner_key=None):
    """只在打开素材时读取原稿目录。沿用图集的本机图片映射。"""
    layout = as_layout(project)
    root = layout.roots.get("originals")
    if not root or layout.ignored(root) or root.resolve() != root or not root.is_dir():
        raise ValueError("工作区缺少可读取的原稿目录。")
    owners = {}
    for key, item in items.items():
        pr = item.get("project") or {}
        if layout.role(pr.get("path",""))!="projects":
            continue
        path = sources(pr, layout).get("原稿")
        if path is None:
            continue
        if path.is_relative_to(root) and path.resolve() == path:
            owners.setdefault(path.relative_to(root).as_posix(), key)
    start = root
    if owner_key:
        item = items[owner_key]
        if layout.role((item.get("project") or {}).get("path",""))!="projects":
            return dict(images=[],files={},skipped=0,owners={})
        start = sources(item["project"], layout).get("原稿")
        if not start or not start.is_relative_to(root) or start.is_symlink() or start.resolve() != start or not start.is_dir():
            return dict(images=[],files={},skipped=0,owners={})
        owners[start.relative_to(root).as_posix()] = owner_key
    return _walk_assets(root, owners, "素材", "originals", start=start, layout=layout)
