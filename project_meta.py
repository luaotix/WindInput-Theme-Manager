"""只改主题工程 [meta] 中的两个字段。其他位置保留原始文本。"""
import hashlib
import json
import os
from pathlib import Path
import re
import tempfile
import tomllib

from workspace import as_layout


def is_source(item):
    project = item.get("project") or {}
    return bool(project.get("path")) and not project.get("shelved") and not project.get("packageOnly")


def folder(root, item):
    if not is_source(item):
        raise ValueError("没有本地主题工程。")
    path = as_layout(root).resolve(item["project"]["path"], "projects")
    if not path.is_dir():
        raise ValueError("主题工程路径已变化。")
    return path


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def read(root, item):
    path = folder(root,item) / "theme.toml"
    if path.resolve()!=path or not path.is_file() or path.stat().st_nlink != 1:
        raise ValueError("工程配置不存在或为链接，不能直接编辑。")
    raw = path.read_bytes()
    config = tomllib.loads(raw.decode("utf-8-sig"))
    meta = config["meta"]
    if meta["name"]!=item["id"] or str(meta["version"])!=item["project"]["version"]:
        raise ValueError("工程身份或版号已变化，请刷新。")
    fields = {name:meta.get(name,"") for name in ("description","tags")}
    if not all(isinstance(v,str) for v in fields.values()):
        raise ValueError("描述和标签需要使用清风的文本格式。")
    return path,raw,dict(fields,revision=digest(raw))


def rewrite(raw, description, tags):
    if not isinstance(description,str) or not isinstance(tags,str):
        raise ValueError("请填写有效的描述和标签。")
    labels = [s.strip() for s in re.split("[,，、]",tags) if s.strip()]
    if len(labels)>5 or len(set(labels))!=len(labels):
        raise ValueError("最多 5 个标签，不能重复。")
    if any("\n" in s or "\r" in s for s in labels):
        raise ValueError("标签请用逗号分隔。")
    text = raw.decode("utf-8-sig")
    expected = tomllib.loads(text)
    meta = expected["meta"]
    values = {"description":description, "tags":",".join(labels)}
    # 未编辑的字段按原值保留，避免只改描述时重排标签。
    changed = {k:v for k,v in values.items() if meta.get(k,"")!=v and
               not (k=="tags" and tags==meta.get(k,""))}
    if not changed:
        return raw
    lines = text.splitlines(keepends=True)
    header = next((i for i,line in enumerate(lines) if re.fullmatch(r"\s*\[meta\]\s*(?:#.*)?",line.rstrip("\r\n"))),None)
    if header is None:
        raise ValueError("没有可直接编辑的 [meta] 段。")
    end = next((i for i in range(header+1,len(lines)) if lines[i].lstrip().startswith("[")),len(lines))
    newline = "\r\n" if "\r\n" in text else "\n"
    insert = []
    for field,value in changed.items():
        literal = json.dumps(value,ensure_ascii=False).replace("\x7f","\\u007f")
        if field not in meta:
            insert.append(field+" = "+literal+newline)
        else:
            pattern = re.compile(r"^([ \t]*"+field+r"""[ \t]*=[ \t]*)(?:"(?:\\.|[^"\\])*"|'[^']*')([ \t]*(?:#[^\r\n]*)?)(\r?\n)?$""")
            for i in range(header+1,end):
                m = pattern.fullmatch(lines[i])
                if m:
                    lines[i] = m[1]+literal+m[2]+(m[3] or "")
                    break
            else:
                raise ValueError("当前字段不是标准单行字符串，已保留原文件。")
        meta[field] = value
    if insert:
        if not lines[header].endswith("\n"):
            lines[header] += newline
        lines[header+1:header+1] = insert
    updated = "".join(lines)
    if tomllib.loads(updated) != expected:
        raise ValueError("校验发现其他配置会发生变化，已取消保存。")
    return (b"\xef\xbb\xbf" if raw.startswith(b"\xef\xbb\xbf") else b"")+updated.encode("utf8")


def save(profile,root,item,revision,description,tags):
    path,raw,current = read(root,item)
    if current["revision"]!=revision:
        raise ValueError("工程已在外部更改，未覆盖。请先复制要保留的文字，再重新读取。")
    updated = rewrite(raw,description,tags)
    if updated==raw:
        return dict(current,changed=False)
    folder = profile / "Backups" / "ThemeMetadata" / digest(item["id"].encode())[:16]
    backup = folder / (revision+".toml")
    if backup.resolve()!=backup:
        raise ValueError("备份位置已变化，已停止保存。")
    folder.mkdir(parents=True,exist_ok=True)
    if not backup.exists():
        with backup.open("xb") as stream:
            stream.write(raw)
    if backup.read_bytes()!=raw:
        raise ValueError("备份校验失败，已停止保存。")
    with tempfile.NamedTemporaryFile(dir=path.parent,prefix=".wtm-",suffix=".tmp",delete=False) as stream:
        temp = Path(stream.name)
    try:
        temp.write_bytes(updated)
        if temp.read_bytes()!=updated or read(root,item)[1]!=raw:
            raise ValueError("文件已变化，未覆盖。请重新读取。")
        os.replace(temp,path)
    finally:
        temp.unlink(missing_ok=True)
    _,actual,info = read(root,item)
    if updated!=actual:
        raise ValueError("保存后文件又发生变化，请刷新核对。")
    return dict(info,changed=True,backup=backup.relative_to(profile).as_posix())
