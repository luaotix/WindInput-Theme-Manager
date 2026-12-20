from pathlib import Path
import sqlite3
import sys
import tempfile
from types import SimpleNamespace
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from manager import Library
from group_folders import ICONS


class FoldersTest(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.lib = self.open()

    def open(self):
        lib = Library(self.root, SimpleNamespace(), preview=True)
        self.addCleanup(lib.db.close)
        lib.items = {k: {} for k in ("a", "b", "c")}
        return lib

    def create(self, name, parent=None, key=None):
        groups = self.lib.request("create", dict(name=name, parent=parent, key=key))["groups"]
        return next(g["id"] for g in groups if g["name"] == name)

    def groups(self, lib=None):
        return {g["id"]: g for g in (lib or self.lib).snapshot()["groups"]}

    def test_legacy_and_cross_version(self):
        with self.lib.db:
            gid = self.lib.db.execute("INSERT INTO groups(name) VALUES('现有分组')").lastrowid
            self.lib.db.execute("INSERT INTO members VALUES(?, 'a')", (gid,))
        before = self.groups()[gid]
        self.assertIsNone(before["parent"])
        self.assertEqual(before["ancestors"], [])
        self.assertEqual(before["icon"], "default")
        self.assertEqual(before["members"], ["a"])
        child = self.create("下级", gid, "b")
        leaf = self.create("末级", child, "c")
        # 模拟共用该库的旧版平级删除，子级仍可访问。
        with self.lib.db:
            self.lib.db.execute("DELETE FROM groups WHERE id=?", (gid,))
        groups = self.groups(self.open())
        self.assertIsNone(groups[child]["parent"])
        self.assertEqual(groups[child]["members"], ["b"])
        self.assertEqual(groups[leaf]["ancestors"], [child])

    def test_preorder_move_reopen_and_limits(self):
        a, b, c = self.create("甲"), self.create("乙"), self.create("丙", key="a")
        d = self.create("丁", c)
        self.lib.request("moveGroup", dict(gid=c, parent=a))
        groups = self.groups(self.open())
        self.assertEqual(list(groups), [a, c, d, b])
        self.assertEqual(groups[d]["ancestors"], [a, c])
        self.assertEqual(groups[c]["members"], ["a"])
        for gid, parent in [(a, d), (c, c), (a, b), (b, d), (c, 999), (999, b), (c, "1")]:
            with self.subTest(gid=gid, parent=parent), self.assertRaises(ValueError):
                self.lib.request("moveGroup", dict(gid=gid, parent=parent))
        with self.assertRaises(ValueError):
            self.create("四级", d)
        self.assertEqual(self.groups(), groups)
        self.lib.request("moveGroup", dict(gid=c, parent=None))
        self.assertEqual(self.groups()[d]["ancestors"], [c])

    def test_reorder_branches_and_reject_stale_drags(self):
        a, b = self.create("甲"), self.create("乙")
        c, d = self.create("一", a, "a"), self.create("二", a)
        e, f = self.create("晨", c), self.create("晚", c)
        def reorder(parent, previous, order):
            self.lib.request("orderGroups", dict(parent=parent, previous=previous, order=order))
        reorder(None, [a, b], [b, a])
        reorder(a, [c, d], [d, c])
        reorder(c, [e, f], [f, e])
        self.assertEqual(list(self.groups(self.open())), [b, a, d, c, f, e])
        for order in ([d, d], [a, d], [d], [d, c, e], [True, c]):
            with self.assertRaises(ValueError):
                reorder(a, [d, c], order)
        with self.assertRaises(ValueError):
            reorder(a, [c, d], [d, c])
        g = self.create("三", a)
        self.lib.request("remove", dict(gid=a))
        self.assertEqual(list(self.groups()), [b, d, c, f, e, g])
        self.lib.request("moveGroup", dict(gid=d, parent=c))
        self.assertEqual(list(self.groups()), [b, c, f, e, d, g])
        self.assertEqual(self.groups()[c]["members"], ["a"])

    def test_icon_apply_once_and_independent(self):
        a = self.create("图集")
        b = self.create("青色", a)
        c = self.create("潮汐", b)
        other = self.create("其他")
        for icon in ICONS:
            self.lib.request("groupIcon", dict(gid=a, icon=icon, recursive=True))
            self.assertEqual([g["icon"] for g in self.groups().values()], [icon]*3 + ["default"])
        self.lib.request("groupIcon", dict(gid=a, icon="breeze", recursive=True))
        self.lib.request("groupIcon", dict(gid=b, icon="moon"))
        self.lib.request("groupIcon", dict(gid=a, icon="default"))
        self.lib.request("rename", dict(gid=c, name="潮声"))
        self.lib.request("sortGroup", dict(gid=b, sort="name"))
        self.lib.request("addMembers", dict(gid=b, keys=["a", "b"]))
        self.lib.request("moveGroup", dict(gid=b, parent=other))
        g = self.groups(self.open())
        self.assertEqual(g[c]["icon"], "breeze")
        self.assertEqual(g[b]["icon"], "moon")
        self.assertEqual(g[b]["sort"], "name")
        self.assertEqual(g[b]["members"], ["a","b"])
        self.assertEqual(g[c]["ancestors"], [other,b])
        self.assertEqual(g[a]["icon"], "default")
        with self.assertRaises(ValueError):
            self.lib.request("groupIcon", dict(gid=other, icon="bad", recursive=True))
        self.assertEqual(self.groups(), g)

    def test_parent_removal_keeps_children(self):
        a = self.create("主题")
        b = self.create("风物", a, "a")
        c = self.create("山水", b, "b")
        self.lib.request("groupIcon", dict(gid=b, icon="hills", recursive=True))
        self.lib.request("remove", dict(gid=b))
        g = self.groups()
        self.assertNotIn(b, g)
        self.assertEqual(g[c]["ancestors"], [a])
        self.assertEqual(g[c]["icon"], "hills")
        self.assertEqual(g[c]["members"], ["b"])
        self.assertIsNone(self.lib.get(f"folder.{b}"))
        self.lib.request("remove", dict(gid=a))
        self.assertEqual(self.groups()[c]["ancestors"], [])

    def test_batch_new_group_is_atomic_and_same_limit(self):
        a = self.create("甲")
        b = self.create("乙", a)
        result = self.lib.request("addMembers", dict(parent=b, name="丙", keys=["b","a"]))
        c = result["state"]["groups"][-1]
        self.assertEqual(c["ancestors"], [a,b])
        self.assertEqual(c["members"], ["b","a"])
        with self.assertRaises(ValueError):
            self.lib.request("addMembers", dict(parent=c["id"], name="丁", keys=["a"]))
        with self.assertRaises(sqlite3.IntegrityError):
            self.lib.request("addMembers", dict(parent=a, name="乙", keys=["c"]))
        self.assertEqual(len(self.groups()), 3)
        self.assertFalse(self.groups()[b]["members"])

