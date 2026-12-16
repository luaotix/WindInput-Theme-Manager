"""合成主题验证批量操作，测试不调用已安装的清风。"""
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from manager import Library
from theme_actions import build_project


def config(name):
    return f'[meta]\nname="{name}"\nversion="1.0.0"\nauthor="示例"\n'.encode()


class FakeWind:
    def __init__(self, root):
        self.root = root
        self.current = "正在用"
        self.rows = {}
        self.deleted = []
        self.imported = []
        for key in ("内置", "正在用", "可选"):
            folder = root / key
            folder.mkdir()
            (folder / "theme.toml").write_bytes(config(key))
            self.rows[key] = dict(name=key, builtin=key == "内置", dir=str(folder))

    def scan(self):
        return [dict(id=k, installed=True, version="1.0.0", **row) for k, row in self.rows.items()], self.current

    def listing(self):
        return self.rows.copy(), self.current

    def installed_info(self, key):
        return self.rows[key]

    def remove_theme(self, key):
        self.deleted.append(key)
        del self.rows[key]

    def cli(self, *args):
        assert args[0] == "theme"
        if args[1] == "export":
            key, output = args[2:]
            with ZipFile(output, "x") as archive:
                archive.writestr("theme.toml", config(key))
        elif args[1] == "import":
            with ZipFile(args[2]) as archive:
                import tomllib
                raw = archive.read("theme.toml")
                key = tomllib.loads(raw.decode())["meta"]["name"]
            assert args[3:] == (("--id", key, "--force") if key in self.rows else ())
            self.imported.append(key)
            folder = self.root / key
            folder.mkdir(exist_ok=True)
            (folder / "theme.toml").write_bytes(raw)
            self.rows[key] = dict(name=key, builtin=False, dir=str(folder))
        else:
            assert args[1] == "preview"


class ThemeJobs(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name).resolve()
        self.wind = FakeWind(self.root)
        self.lib = Library(self.root / "data", self.wind, preview=True)
        self.addCleanup(self.lib.db.close)
        self.lib.refresh()

    def plan(self, action="remove", **args):
        if not args:
            args["keys"] = ["可选"]
        return self.lib.request("planThemes", dict(action=action, **args))

    def run_one(self, plan):
        return self.lib.request("runTheme", {"token": plan["entries"][0]["token"]})

    def test_confirmation_and_restore(self):
        plan = self.plan(keys=["内置", "正在用", "可选", "可选"])
        self.assertEqual(len(plan["skipped"]), 2)
        self.assertEqual(len(plan["entries"]), 1)
        self.assertEqual(self.wind.deleted, [])
        path = self.run_one(plan)
        self.assertTrue(Path(path).is_file())
        self.assertEqual(self.wind.deleted, ["可选"])
        with self.assertRaises(ValueError):
            self.run_one(plan)
        self.run_one(self.plan("install", files=[path]))
        self.assertEqual(self.wind.imported, ["可选"])
        existing = self.plan("install", files=[path])
        self.assertTrue(existing["entries"][0]["replace"])
        with self.assertRaisesRegex(ValueError, "未确认覆盖"):
            self.run_one(existing)
        self.assertEqual(self.wind.imported, ["可选"])

    def package(self, name):
        path = self.root / (name+".wtheme")
        with ZipFile(path, "x") as z:
            z.writestr("theme.toml", config(name).replace(b"1.0.0", b"2.0.0"))
        return str(path)

    def test_opt_in_replace(self):
        files = [self.package(key) for key in ("新款", "内置", "可选", "正在用")]
        plan = self.plan("install", files=files)
        first, second, third = plan["entries"]
        self.assertEqual(plan["skipped"][0]["key"], "内置.wtheme")
        self.assertTrue(third["active"])
        self.assertEqual((second["previous"],second["version"]), ("1.0.0","2.0.0"))
        self.assertFalse(Path(plan["folder"]).exists())
        self.lib.request("runTheme", {"token":first["token"]})
        self.lib.request("runTheme", {"token":second["token"],"overwrite":True})
        self.lib.request("cancelThemes", {})
        self.assertEqual(self.wind.imported, ["新款","可选"])
        self.assertEqual(self.wind.current, "正在用")
        with ZipFile(next(Path(plan["folder"]).glob("*.wtheme"))) as archive:
            self.assertEqual(archive.read("theme.toml"), config("可选"))

    def test_changed_or_incomplete_backup_never_overwrites(self):
        path = self.package("可选")
        def confirm(plan):
            self.lib.request("runTheme", dict(token=plan["entries"][0]["token"], overwrite=True))
        plan = self.plan("install", files=[path])
        (self.root/"可选"/"extra.txt").write_bytes(b"edit")
        with self.assertRaisesRegex(ValueError, "变化"):
            confirm(plan)
        with self.assertRaisesRegex(ValueError, "extra.txt"):
            confirm(self.plan("install", files=[path]))
        self.assertFalse(self.wind.imported)
        self.assertFalse(self.wind.deleted)

    def test_cancel_and_revalidate(self):
        plan = self.plan()
        self.lib.request("cancelThemes", {})
        with self.assertRaises(ValueError):
            self.run_one(plan)
        plan = self.plan()
        self.wind.current = "可选"
        with self.assertRaisesRegex(ValueError, "正在使用"):
            self.run_one(plan)
        self.assertFalse(self.wind.deleted)

    def test_incomplete_or_failed_backup_never_removes(self):
        (self.root / "可选" / "extra.txt").write_text("unpacked")
        with self.assertRaisesRegex(ValueError, "extra.txt"):
            self.run_one(self.plan())
        with patch.object(self.wind, "cli", side_effect=OSError("failed")):
            with self.assertRaises(OSError):
                self.run_one(self.plan())
        self.assertFalse(self.wind.deleted)

    def test_mixed_import_rechecks_content(self):
        ok = self.root / "ok.wtheme"
        with ZipFile(ok, "x") as z:
            z.writestr("theme.toml", config("新主题"))
        plan = self.plan("install", files=[str(self.root / "missing.wtheme"),str(ok)])
        self.assertEqual(len(plan["skipped"]),1)
        ok.write_bytes(b"changed")
        with self.assertRaises(ValueError):
            self.run_one(plan)
        self.assertFalse(self.wind.imported)

    def test_backup_never_overwrites(self):
        folder = self.root / "备份"
        folder.mkdir()
        def export():
            return self.run_one(self.plan("backup", keys=["内置"], folder=str(folder)))
        first = export()
        second = export()
        self.assertNotEqual(first, second)
        self.assertTrue(Path(first).is_file() and Path(second).is_file())
        self.assertFalse(self.wind.deleted)

    def test_names_view_independent_of_old_client(self):
        self.lib.request("view", {"value":"grid"})
        self.lib.request("view", {"value":"names"})
        self.assertEqual(self.lib.get("view"),"grid")
        self.assertEqual(self.lib.snapshot()["view"],"names")
        self.lib.request("view", {"value":"compact"})
        self.assertEqual(self.lib.snapshot()["view"],"compact")

    def test_local_package_boundary(self):
        conf = self.root / "theme.toml"
        conf.write_bytes(config("示例") + b'[resources]\nimage="assets/run.png"\n')
        (self.root / "assets").mkdir()
        (self.root / "assets/run.png").write_bytes(b"test")
        (self.root / "assets/unused.png").touch()
        (self.root / "previews").mkdir()
        (self.root / "previews/draft.png").touch()
        out = self.root / "out.wtheme"
        build_project(self.root, out)
        with ZipFile(out) as z:
            self.assertEqual(set(z.namelist()),{"package.toml","theme.toml","assets/run.png"})
        conf.write_bytes(config("示例") + b'[resources]\nimage="assets/../private.png"\n')
        with self.assertRaises(ValueError):
            build_project(self.root,self.root / "bad.wtheme")


if __name__ == "__main__":
    unittest.main()
