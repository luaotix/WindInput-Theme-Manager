"""分组层级及图标。旧版仍能通过原表读取每个分组及其直接成员。"""
from collections import defaultdict
import json


MAX_LEVELS = 3
ICONS = frozenset("""
    default blue jade amber rose lilac
    breeze moon dawn hills leaf petals
    star heart palette film notes game
""".split())


class GroupFolders:
    def __init__(self, library):
        self.lib = library
        self.nodes = {}
        self.children = defaultdict(list)
        for gid, name, raw in library.db.execute("""
                SELECT g.id, g.name, p.value FROM groups g
                LEFT JOIN prefs p ON p.key = 'folder.' || g.id ORDER BY g.id"""):
            meta = json.loads(raw) if raw else {}
            parent = meta.get("parent")
            icon = meta.get("icon")
            self.nodes[gid] = dict(id=gid, name=name, parent=parent if type(parent) is int else None,
                                   icon=icon if isinstance(icon, str) and icon in ICONS else "default")
        # 旧版只认识平级分组，可能已删除父级。保证残留子树仍能浏览。
        for node in self.nodes.values():
            if node["parent"] not in self.nodes:
                node["parent"] = None
        for gid, node in self.nodes.items():
            path = []
            parent = node["parent"]
            while parent is not None:
                if parent == gid or len(path) >= MAX_LEVELS - 1:
                    node["parent"] = None
                    break
                path.append(parent)
                parent = self.nodes[parent]["parent"]
            self.children[node["parent"]].append(gid)
        order = library.get("folderOrder", [])
        rank = {gid: i for i, gid in enumerate(order) if type(gid) is int}
        for siblings in self.children.values():
            siblings.sort(key=lambda gid: rank.get(gid, len(order)))

    def save_order(self):
        self.lib.put("folderOrder", [node["id"] for node in self.walk()])

    def reorder(self, parent, previous, order):
        if parent is not None:
            self.require(parent)
        siblings = self.children[parent]
        if (not isinstance(order, list) or any(type(gid) is not int for gid in order)
                or previous != siblings or sorted(order) != sorted(siblings)):
            raise ValueError("分组顺序已变化，请刷新后重试。")
        siblings[:] = order
        self.save_order()

    def require(self, gid):
        if type(gid) is not int or gid not in self.nodes:
            raise ValueError("分组已不存在，请刷新。")
        return self.nodes[gid]

    def walk(self, parent=None, ancestors=()):
        for gid in self.children[parent]:
            yield dict(self.nodes[gid], ancestors=list(ancestors))
            yield from self.walk(gid, (*ancestors, gid))

    def branch(self, gid):
        self.require(gid)
        return [gid, *(node["id"] for node in self.walk(gid))]

    def save(self, gid, parent, icon):
        key = f"folder.{gid}"
        if parent is None and icon == "default":
            self.lib.db.execute("DELETE FROM prefs WHERE key=?", (key,))
        else:
            self.lib.put(key, dict(parent=parent, icon=icon))

    def check_destination(self, parent, gid=None):
        depth = 0
        while parent is not None:
            if parent == gid:
                raise ValueError("不能移入自身或自己的子文件夹。")
            parent = self.require(parent)["parent"]
            depth += 1
        height = 1
        if gid is not None:
            height += max((len(item["ancestors"]) + 1 for item in self.walk(gid)), default=0)
        if depth + height > MAX_LEVELS:
            raise ValueError("我的分组最多支持三级文件夹。")

    def create(self, name, parent):
        self.check_destination(parent)
        gid = self.lib.db.execute("INSERT INTO groups(name) VALUES(?)", (name,)).lastrowid
        if parent is not None:
            self.save(gid, parent, "default")
        return gid

    def move(self, gid, parent):
        node = self.require(gid)
        self.check_destination(parent, gid)
        if parent == node["parent"]:
            return
        self.save(gid, parent, node["icon"])
        self.children[node["parent"]].remove(gid)
        self.children[parent].append(gid)
        self.save_order()

    def change_icon(self, gid, icon, recursive=False):
        if not isinstance(icon, str) or icon not in ICONS or type(recursive) is not bool:
            raise ValueError("请选择有效的分组图标。")
        for key in self.branch(gid) if recursive else [gid]:
            self.save(key, self.require(key)["parent"], icon)

    def remove(self, gid):
        parent = self.require(gid)["parent"]
        for child in self.children[gid]:
            self.save(child, parent, self.nodes[child]["icon"])
        siblings = self.children[parent]
        index = siblings.index(gid)
        siblings[index:index + 1] = self.children[gid]
        self.save_order()
        self.lib.db.execute("DELETE FROM groups WHERE id=?", (gid,))
        self.lib.db.execute("DELETE FROM prefs WHERE key IN (?,?)", (f"group.{gid}", f"folder.{gid}"))

