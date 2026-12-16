"""日用清风试打。所有调用串行执行，恢复记录只包含本次涉及的显示设置。"""

KEYS = {
    "theme": "ui.theme.name", "style": "ui.theme.style",
    "preedit": "ui.candidate.preedit_display", "layout": "ui.candidate.layout",
    "count": "ui.candidate.per_page", "extended": "ui.candidate.per_page_extended",
    "size": "ui.candidate.font_size",
}
CHOICES = {"layout": ("horizontal", "vertical"), "style": ("system", "light", "dark"),
           "preedit": ("candidate_top", "candidate_inline", "app_inline")}
JOURNAL = "trialRoom"


class TrialRoom:
    def __init__(self, library):
        self.lib = library
        self.original = None
        self.desired = None
        self.paused = False
        self.failed = False

    def read(self):
        values = {}
        for field, key in KEYS.items():
            result = self.lib.wind.room_rpc("config.getItem", {"key": key})
            if not isinstance(result, dict) or result.get("key") != key or result.get("value") is None:
                raise RuntimeError("清风未能读取 " + key)
            values[field] = result["value"]
        return values

    def write(self, changes):
        items = [{"key": KEYS[k], "value": v} for k, v in changes.items()]
        result = self.lib.wind.room_rpc("config.setItems", {"items": items})
        if (not isinstance(result, dict) or result.get("applied") != len(items)
                or result.get("skipped") or result.get("needsRestart")):
            raise RuntimeError("清风未能即时应用全部试打设置。")

    def save(self, before, target):
        # 发送请求前提交。即使途中退出或只成功写入一部分，也能逐项判断归属。
        with self.lib.db:
            self.lib.put(JOURNAL, dict(original=self.original, before=before, target=target))

    def restore(self):
        record = self.lib.get(JOURNAL)
        if not record:
            return ""
        original, before, target = (record[k] for k in ("original", "before", "target"))
        current = self.read()
        changes = {k: original[k] for k in KEYS if current[k] != original[k]
                   and current[k] in (before[k], target[k])}
        if changes:
            missing = "theme" in changes and not self.lib.wind.installed_info(original["theme"])
            if missing:
                del changes["theme"]
            if changes:
                self.write(changes)
                current = self.read()
            if missing:
                raise RuntimeError("原主题已被移除。请重新安装，或在清风里选择其他主题后重试。")
            if any(current[k] != v for k, v in changes.items()):
                raise RuntimeError("清风尚未确认恢复全部试打设置，请重试。")
        with self.lib.db:
            self.lib.db.execute("DELETE FROM prefs WHERE key=?", (JOURNAL,))
        return "检测到清风设置在外部更改，已保留外部修改并恢复其余试打项。" if current != original else ""

    def close(self):
        self.failed = True
        notice = self.restore()
        self.original = self.desired = None
        self.failed = self.paused = False
        return notice

    def state(self):
        return dict(original=self.original, values=self.desired, paused=self.paused)

    def start(self):
        if self.original or self.lib.get(JOURNAL) or self.lib.get("trial"):
            raise ValueError("请先结束已有试打，或刷新以恢复上次设置。")
        values = self.read()
        if (not self.lib.installed(values["theme"]) or not self.lib.wind.installed_info(values["theme"])
                or any(values[k] not in options for k, options in CHOICES.items())
                or any(type(values[k]) is not int for k in ("count", "extended"))
                or type(values["size"]) not in (int, float)):
            raise ValueError("清风的主题或显示设置已变化，请刷新后重试。")
        self.original = self.desired = values
        self.paused = self.failed = False
        return self.state()

    def apply(self, expected, values):
        current = self.read()
        if current != expected or self.lib.get("trial"):
            raise RuntimeError("清风设置已在外部更改，试打已停止。")
        changes = {k: v for k, v in values.items() if v != current[k]}
        if changes:
            if "theme" in changes and not self.lib.wind.installed_info(values["theme"]):
                raise ValueError("主题已不在清风安装列表中。")
            self.save(current, values)
            self.write(changes)
            if self.read() != values:
                raise RuntimeError("清风未确认试打设置。")
            self.save(values, values)
        self.desired = values

    def operate(self, op, args):
        if not self.original or self.failed:
            if op == "roomFocus":
                return None
            raise ValueError("试打已停止，请退出试打室。")
        try:
            if op == "roomFocus":
                if not args["active"] and not self.paused:
                    notice = self.restore()
                    self.paused = True
                    if notice:
                        raise RuntimeError(notice)
                elif args["active"] and self.paused:
                    self.apply(self.original, self.desired)
                    self.paused = False
            elif not self.paused:
                target = self.original
                if op == "roomUpdate":
                    k, v = args.get("field"), args.get("value")
                    if not ((k in CHOICES and v in CHOICES[k])
                            or (k == "theme" and isinstance(v, str) and self.lib.installed(v))
                            or (k == "count" and type(v) is int and 2 <= v <= 10)
                            or (k == "size" and type(v) is int and (v == 0 or 10 <= v <= 72))):
                        raise ValueError("试打参数无效。")
                    target = {**self.desired, k: v}
                    if k == "count" and self.original["extended"]:
                        target["extended"] = self.original["extended"] if v == self.original["count"] else v
                self.apply(self.desired, target)
            return self.state()
        except Exception as exc:
            self.failed = True
            try:
                notice = self.restore()
            except Exception as error:
                raise RuntimeError(f"{exc} 尚未确认恢复，请重新连接清风并退出重试。{error}") from exc
            raise RuntimeError(f"{exc} {notice or '未保留试打改动，请退出后重新进入。'}") from exc
