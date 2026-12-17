"""用户选择的独立目录。索引显示相对路径，读取和写入始终核对已登记的根目录。"""
import os
from pathlib import Path

LABELS = dict(projects="主题工程", originals="原稿素材", packages="成品包", archive="已停做", drafts="试作图片")


def legacy_root(raw, creator):
    """兼容升级前客户端的单路径消息。"""
    if not Path(raw).is_absolute():
        raise ValueError("请选择完整的工程目录。")
    project = Path(raw).resolve()
    if project.name.lower()=="themes" and not (project/"themes").is_dir():
        project = project.parent
    if creator and not (project/"themes").is_dir():
        raise ValueError("旧版工作区无效。")
    return project


def legacy(base):
    """仅供读取旧版单路径配置。新建工作区不推断任何目录。"""
    if not base:
        return Workspace({})
    root = Path(base)
    return Workspace(dict(projects=root/"themes", originals=root/"source", packages=root/"dist",
                          archive=root/"shelved", drafts=root/"experiments",
                          previewName="previews", archiveSource="source"))


def detect(raw, current):
    """只根据已配置的位置或明确的工程标记建议路径，不猜测图片用途。"""
    root = Path(raw)
    if not root.is_absolute() or not root.name or not root.is_dir() or root.resolve()!=root:
        raise ValueError("请选择有效的工作区目录。")
    found = {k:str(p) for k,p in current.roots.items()
             if k in LABELS and p.is_relative_to(root) and p.is_dir()}
    if found:
        return found
    candidates = {"projects":set(), "packages":set()}
    for base, dirs, files in os.walk(root):
        folder = Path(base)
        dirs[:] = [d for d in dirs if not d.startswith(".") and not current.ignored(folder/d)
                   and (folder/d).resolve()==folder/d]
        if "theme.toml" in files:
            candidates["projects"].add(root)
            dirs.clear()
        if any(f.lower().endswith(".wtheme") for f in files):
            candidates["packages"].add(folder)
    if candidates["projects"]:
        return {"projects":str(root)}
    if len(candidates["packages"])==1:
        return {"packages":str(next(iter(candidates["packages"])))}
    return {}


def as_layout(value):
    return value if isinstance(value, Workspace) else legacy(value)


class Workspace:
    def __init__(self, values, validate=False):
        if not isinstance(values, dict):
            raise ValueError("工作区设置无效。")
        self.roots = {}
        self.labels = {}
        self.names = {}
        self.options = {}

        disabled = values.get("disabled", [])
        if not isinstance(disabled, list) or any(k not in LABELS for k in disabled):
            raise ValueError("忽略选项无效。")
        self.options["disabled"] = disabled

        def directory(raw):
            path = Path(str(raw).strip())
            if not path.is_absolute() or ".." in path.parts or not path.name:
                raise ValueError(f"请选择具体文件夹，不能使用盘符根目录或相对路径：{path}")
            if validate and (not path.is_dir() or path.resolve() != path):
                raise ValueError(f"目录不存在或已重定向，请重新选择或忽略：{path}")
            return path

        def register(role, path, label):
            if path in self.roots.values():
                raise ValueError(f"不能重复指定同一个目录：{path}")
            name = path.name
            while name.casefold() in self.names or name == "@favorites":
                name += " · " + label
            self.names[name.casefold()] = role
            self.labels[name] = label
            self.roots[role] = path

        for role, label in LABELS.items():
            if role in disabled:
                self.options[role] = str(values.get(role, ""))
            elif values.get(role):
                path = directory(values[role])
                register(role, path, label)
                self.options[role] = str(path)
        for key in ("extras", "exclude"):
            rows = values.get(key, [])
            if not isinstance(rows, list):
                raise ValueError("目录清单无效。")
            self.options[key] = [str(directory(raw)) for raw in rows if raw]
        for i, path in enumerate(self.options["extras"]):
            register(f"extra{i}", Path(path), "图片目录")
        self.exclude = tuple(map(Path, self.options["exclude"]))
        # 父目录也被选中时，仍须跳过已停用的子目录。
        self.exclude += tuple(Path(values[k]) for k in disabled if values.get(k)
                              and Path(values[k]).is_absolute()
                              and any(Path(values[k])!=p and Path(values[k]).is_relative_to(p)
                                      for p in self.roots.values()))
        for key in ("previewName", "archiveSource"):
            name = str(values.get(key, "")).strip()
            if name and (Path(name).name != name or name in (".","..") or name.endswith(".")
                         or any(c in name for c in '<>:"/\\|?*') or (os.path.isreserved(name) if hasattr(os.path,"isreserved") else Path(name).is_reserved())):
                raise ValueError("子目录名只能填写单个有效文件夹名称。")
            self.options[key] = name

    def role(self, relative):
        return self.names.get(relative.split("/", 1)[0].casefold())

    def contains(self, path):
        return any(path.is_relative_to(p) for p in self.roots.values()) and not self.ignored(path)

    def ignored(self, path):
        return any(path.is_relative_to(p) for p in self.exclude)

    def relative(self, path):
        if not self.contains(path):
            raise ValueError("文件不在启用的工作区内。")
        role = max((k for k,p in self.roots.items() if path.is_relative_to(p)),
                   key=lambda k: len(self.roots[k].parts))
        name = next(n for n in self.labels if self.names[n.casefold()] == role)
        return (Path(name)/path.relative_to(self.roots[role])).as_posix()

    def resolve(self, relative, *allowed):
        role = self.role(relative)
        if role is None or (allowed and role not in allowed):
            raise ValueError("对应目录未启用。")
        root = self.roots[role]
        path = root.joinpath(*relative.split("/")[1:])
        if not path.is_relative_to(root) or self.ignored(path) or path.resolve() != path:
            raise ValueError("工作区路径已变化，请刷新。")
        return path

    def walk(self, role):
        root = self.roots.get(role)
        if not root or not root.is_dir() or root.resolve() != root or self.ignored(root):
            return
        for base, dirs, files in os.walk(root):
            folder = Path(base)
            dirs[:] = sorted(d for d in dirs if not d.startswith(".") and folder/d not in self.roots.values()
                             and not self.ignored(folder/d) and (folder/d).resolve() == folder/d)
            yield folder, files, dirs
