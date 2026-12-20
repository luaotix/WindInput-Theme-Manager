"""从分组的已安装主题生成循环切换短语。写入仅接受已预览的一次性请求。"""
from datetime import datetime
import json
import re
import secrets
from group_folders import GroupFolders

SORTS = ("custom", "updated", "name", "series", "version", "recent", "used")
DEFAULTS = dict(code="wtm", weight=1000, position=0, sequence="current")
ESCAPE = str.maketrans({c: "\\"+c for c in '\\"{}$'})


def quote(value):
    if not value or any(ord(c) < 32 for c in value):
        raise ValueError("名称或主题 ID 为空或包含控制字符。")
    return '"' + value.translate(ESCAPE) + '"'


def command(name, keys):
    if not keys:
        raise ValueError("分组内没有已安装的主题。")
    if any("|" in key or not key for key in keys):
        raise ValueError("轮换短语无法使用含竖线的主题 ID。")
    ring = quote("|" + "|".join(keys) + "|")
    return (f'$CC({quote("【"+name+"】")}, ime.theme(default(split(split({ring}, '
            f'concat("|", config.get("ui.theme.name"), "|"), 2), "|", 1), {quote(keys[0])})))')


def generated(name, text):
    # 只允许原位更新能完整还原为相同命令的循环短语。
    prefix = '$CC(' + quote("【"+name+"】") + ', ime.theme(default(split(split("'
    if not text.startswith(prefix):
        return False
    ring = re.match(r'\|((?:[^"\\]|\\.)*)\|", ', text[len(prefix):])
    if not ring:
        return False
    keys = re.sub(r'\\(.)', r'\1', ring[1]).split("|")
    return command(name, keys) == text


class GroupPhrase:
    def __init__(self, library):
        self.lib = library
        self.plan = None

    def target(self, code, name):
        offset, matches, count = 0, [], 0
        while True:
            page = self.lib.wind.phrase("phrase.listUser", dict(prefix=code, offset=offset, limit=100))
            for row in page["items"]:
                if row["code"] != code:
                    continue
                count += 1
                if re.match(r'^\s*\$CC\s*\(\s*' + re.escape(quote("【"+name+"】")) + r'\s*,', row["text"]):
                    matches.append(row)
            offset += len(page["items"])
            if offset >= page["total"]:
                break
            if not page["items"]:
                raise ValueError("清风返回的短语列表不完整，请重试。")
        if matches:
            old = matches[0]
            if (len(matches) > 1 or old.get("isSystem") or old.get("overridesSystem")
                    or not generated(name, old["text"])):
                raise ValueError("同一编码下有同名短语，无法安全更新。请更换名称或编码。")
            return old, count-1
        return None, count

    def check_members(self, gid, keys, recursive):
        if type(recursive) is not bool:
            raise ValueError("请选择有效的导入范围。")
        folders = GroupFolders(self.lib)
        folders.require(gid)
        branch = folders.branch(gid) if recursive else [gid]
        members = {r[0] for folder in branch for r in self.lib.db.execute(
            "SELECT theme FROM members WHERE gid=?", (folder,))}
        installed = {k for k in members if self.lib.installed(k)}
        if not installed or len(keys) != len(installed) or set(keys) != installed:
            raise ValueError("请刷新分组，确认已安装的主题后再导入。")
        if not self.lib.current or self.lib.trial:
            raise ValueError("请先连接清风并退出试打。")
        return members, branch

    def prepare(self, gid, keys, name, code, weight, position, sequence, recursive=False):
        self.plan = None
        name, code = name.strip(), code.strip()
        if name.startswith("【") and name.endswith("】"):
            name = name[1:-1].strip()
        if not name or len(name) > 64:
            raise ValueError("请输入 1 至 64 个字的短语名称。")
        if not code or len(code) > 64 or any(c.isspace() or ord(c) < 32 for c in code):
            raise ValueError("请输入不含空格的编码。")
        if any(type(x) is not int or not -(2**31) <= x < 2**31 for x in (weight, position)):
            raise ValueError("权重和顺序请填写整数。")
        if sequence not in ("current", *SORTS):
            raise ValueError("轮换顺序无效。")
        _, branch = self.check_members(gid, keys, recursive)
        text = command(name, keys)
        old, others = self.target(code, name)
        target = dict(code=code, text=text, enabled=True, weight=weight, position=position)
        action = "add" if old is None else "same" if all(old.get(k) == v for k,v in target.items()) else "update"
        token = secrets.token_hex(16)
        prefs = dict(code=code, weight=weight, position=position, sequence=sequence)
        self.plan = (token, gid, keys, name, prefs, old, target, action, recursive, branch)
        return dict(token=token, action=action, text=text, others=others)

    def commit(self, token, remember=False):
        plan, self.plan = self.plan, None
        if not plan or token != plan[0]:
            raise ValueError("预览已变化，请重新确认。")
        _, gid, keys, name, prefs, old, target, action, recursive, branch = plan
        code = prefs["code"]
        members, current = self.check_members(gid, keys, recursive)
        if current != branch:
            raise ValueError("分组层级已变化，请刷新后重新预览。")
        online, _ = self.lib.wind.listing()
        if set(keys) != members.intersection(online):
            raise ValueError("清风的安装列表已变化，请先刷新分组。")
        if old != self.target(code, name)[0]:
            raise ValueError("清风中的同名短语已变化，请重新确认。")
        backup = None
        if action != "same":
            params = target.copy()
            if old:
                directory = self.lib.profile / "Backups" / "Phrases"
                directory.mkdir(parents=True, exist_ok=True)
                backup = directory / (datetime.now().strftime("%Y%m%d-%H%M%S-%f") + ".json")
                with backup.open("x", encoding="utf-8") as f:
                    json.dump(old, f, ensure_ascii=False, indent=2)
                if json.loads(backup.read_text("utf-8")) != old:
                    raise ValueError("原短语备份校验失败。")
                params.update(text=old["text"], newText=target["text"])
            try:
                result = self.lib.wind.phrase("phrase."+action, params)
                actual = self.target(code, name)[0]
                if not result.get("ok") or not actual or any(actual.get(k) != v for k,v in target.items()):
                    raise ValueError("回读与预览不一致")
            except Exception as exc:
                raise RuntimeError("未能确认写入结果，请核对清风用户短语。" +
                                   (f"原短语备份在 {backup}" if backup else "")) from exc
        if remember:
            with self.lib.db:
                self.lib.put("phraseDefaults", prefs)
        return dict(action=action, defaults=prefs if remember else None, backup=str(backup) if backup else None)
