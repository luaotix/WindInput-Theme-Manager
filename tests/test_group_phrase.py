from pathlib import Path
import json
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from group_phrase import command, generated, DEFAULTS
from manager import Library


class WindStub:
    def __init__(self):
        self.items = {"a": {}, "b": {}, "c": {}}
        self.rows = []
        self.writes = 0

    def listing(self):
        return self.items, "a"

    def phrase(self, method, p):
        if method == "phrase.listUser":
            rows = [r.copy() for r in self.rows if r["code"].startswith(p["prefix"])]
            return dict(items=rows[p["offset"]:][:p["limit"]], total=len(rows))
        if method == "phrase.add":
            self.rows.append(p.copy())
        elif method == "phrase.update":
            old = next(r for r in self.rows if r["code"] == p["code"] and r["text"] == p["text"])
            old.update(text=p["newText"], weight=p["weight"], position=p["position"], enabled=p["enabled"])
        else:
            raise AssertionError(method)
        self.writes += 1
        return {"ok": True}


class GroupTest(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.wind = WindStub()
        self.lib = self.open(Path(tmp.name))
        self.lib.items = dict(self.wind.items, local={"installed": False})
        self.lib.current = "a"
        self.lib.edit("create", {"name": "分组", "key": "a"})
        for k in ("b", "local"):
            self.lib.edit("member", dict(gid=1, key=k, on=True))

    def open(self, path):
        lib = Library(path, self.wind, preview=True)
        self.addCleanup(lib.db.close)
        return lib

    def prepare(self, **overrides):
        args = dict(DEFAULTS, name="分组", keys=["a", "b"], gid=1)
        return self.lib.request("preparePhrase", {**args, **overrides})

    def commit(self, plan, remember=False):
        return self.lib.request("importPhrase", dict(token=plan["token"], remember=remember))

    def test_custom_group(self):
        keys = ["b", "local", "a"]
        self.lib.request("sortGroup", dict(gid=1, order=keys, sort="custom"))
        self.lib.request("sortGroup", dict(gid=1, sort="name"))
        self.lib.edit("member", dict(gid=1, key="c", on=True))
        self.lib.request("sortGroup", dict(gid=1, sort="custom"))
        with self.assertRaises(ValueError):
            self.lib.request("sortGroup", dict(gid=1, order=keys, sort="custom"))
        self.lib.edit("create", dict(name="另一个"))
        first, other = self.open(self.lib.profile).snapshot()["groups"]
        self.assertEqual(first["members"], keys+["c"])
        self.assertEqual(first["sort"], "custom")
        self.assertIsNone(other["sort"])
        self.lib.edit("remove", dict(gid=1))
        self.assertIsNone(self.lib.get("group.1"))

    def test_recursive_scope_validation_and_commit(self):
        self.lib.edit("create", dict(name="子级", parent=1, key="b"))
        self.lib.edit("create", dict(name="孙级", parent=2, key="c"))
        self.lib.edit("create", dict(name="组外", key="a"))
        for keys in (["a", "b"], ["a", "b", "b", "c"], ["a", "b", "local", "c"]):
            with self.assertRaises(ValueError):
                self.prepare(recursive=True, keys=keys)
        self.assertIn("|a|b|", self.prepare()["text"])
        with self.assertRaises(ValueError):
            self.prepare(keys=["a", "b", "c"])
        recursive = dict(keys=["a","b","c"], recursive=True)
        plan = self.prepare(**recursive)
        self.assertIn("|a|b|c|", plan["text"])
        self.lib.edit("moveGroup", dict(gid=3, parent=None))
        with self.assertRaises(ValueError):
            self.commit(plan)
        self.assertEqual(self.wind.writes, 0)
        self.lib.edit("moveGroup", dict(gid=3, parent=2))
        self.commit(self.prepare(**recursive))
        self.assertEqual(self.wind.writes, 1)
        self.assertIn("|a|b|c|", self.wind.rows[0]["text"])
        self.assertEqual(self.commit(self.prepare())["action"], "update")
        self.assertNotIn("|c|", self.wind.rows[0]["text"])

    def test_empty_parent_and_cross_folder_duplicates(self):
        self.lib.edit("create", dict(name="父级"))
        self.lib.edit("moveGroup", dict(gid=1, parent=2))
        self.lib.edit("create", dict(name="同款", parent=2, key="a"))
        with self.assertRaises(ValueError):
            self.prepare(gid=2, keys=[])
        plan = self.prepare(gid=2, recursive=True)
        self.lib.edit("remove", dict(gid=3))
        with self.assertRaises(ValueError):
            self.commit(plan)
        self.assertEqual(self.wind.writes, 0)
        self.assertEqual(self.commit(self.prepare(gid=2, recursive=True))["action"], "add")

    def test_exact_command(self):
        ids = ["demo·Nord·Night", "demo·木纹", "demo·深蓝", "demo·星空·月夜"]
        self.assertEqual(command("常用深色主题", ids),
            '$CC("【常用深色主题】", ime.theme(default(split(split("|demo·Nord·Night|demo·木纹|demo·深蓝|demo·星空·月夜|", concat("|", config.get("ui.theme.name"), "|"), 2), "|", 1), "demo·Nord·Night")))')
        sample = command('含"引号', [r'a$"\{}', 'b'])
        self.assertTrue(generated('含"引号', sample))
        self.assertIn(r'a\$\"\\\{\}', sample)
        with self.assertRaises(ValueError):
            command("分组", ["a|b"])

    def test_confirm_update_and_backup(self):
        self.wind.rows.append(dict(code="wtm", text="其他短语"))
        plan = self.prepare(name="【分组】")
        self.assertEqual(plan["others"], 1)
        self.assertEqual(self.wind.writes, 0)
        self.assertEqual(self.commit(plan)["action"], "add")
        with self.assertRaises(ValueError):
            self.commit(plan)
        old = self.wind.rows[1].copy()
        args = dict(keys=["b", "a"], weight=1800, position=3, sequence="custom")
        result = self.commit(self.prepare(**args), True)
        self.assertEqual(json.loads(Path(result["backup"]).read_text("utf-8")), old)
        self.assertEqual(self.wind.rows[0]["text"], "其他短语")
        self.assertEqual(self.open(self.lib.profile).settings()["phrase"], dict(
            code="wtm", weight=1800, position=3, sequence="custom"))
        self.assertEqual(self.commit(self.prepare(**args))["action"], "same")
        self.assertEqual(self.wind.writes, 2)

    def test_stale_plan_and_incomplete_group(self):
        for change in (dict(keys=["a"]), dict(keys=["a", "local"]), dict(weight=0.2), dict(code=" ")):
            with self.assertRaises(ValueError):
                self.prepare(**change)
        plan = self.prepare()
        self.wind.items.pop("b")
        with self.assertRaises(ValueError):
            self.commit(plan)
        self.assertEqual(self.wind.writes, 0)

    def test_preserve_unknown_or_changed_phrase(self):
        plan = self.prepare()
        self.wind.rows.append(dict(code="wtm", text='$CC("【分组】", ime.theme("a"))'))
        with self.assertRaises(ValueError):
            self.commit(plan)
        with self.assertRaises(ValueError):
            self.prepare()
        self.wind.rows[0]["text"] = plan["text"]
        self.wind.rows[0]["overridesSystem"] = True
        with self.assertRaises(ValueError):
            self.prepare()
        self.assertEqual(self.wind.writes, 0)
