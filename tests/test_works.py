"""合成工程验证作品索引、工程预览、跨版本和未安装边界。"""
import base64
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import works
import wind
import manager
from manager import Library

PNG = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
NAME = "示例作者·测试·白桦"
TOML = f'[meta]\nname="{NAME}"\nauthor="测试"\nversion="1.0.0"\n'


class Client:
    pipe = wind.PIPE
    engine = "sample"
    pinyin = wind.Pinyin(Path("missing-sample-file"))

    def scan(self):
        return [dict(id="jade", builtin=True, revision="1", version="1")], "jade"

    def render(self, *args):
        self.last = args
        return PNG

    def switch(self, *args):
        raise AssertionError("不应切换")


class WorksTests(unittest.TestCase):
    def setUp(self):
        sandbox = TemporaryDirectory()
        self.addCleanup(sandbox.cleanup)
        self.root = Path(sandbox.name).resolve()
        for obj, key, value in ((works, "PROJECT", self.root),
                                (wind, "PROJECT", self.root), (manager, "PROJECT", self.root)):
            mock = patch.object(obj, key, value)
            mock.start()
            self.addCleanup(mock.stop)
        self.folder = self.root / "themes" / "测试" / "白桦"
        self.store = self.folder / "previews"
        self.folder.mkdir(parents=True)
        (self.folder / "theme.toml").write_bytes(TOML.encode())
        self.client = Client()
        self.lib = Library(self.root / "Profile", self.client)
        self.addCleanup(self.lib.db.close)
        self.lib.creator=True
        self.lib.configure(dict(creator=True,quantity=5,workspace=str(self.root),author="测试"))
        self.lib.refresh()

    def path(self, name, content=PNG):
        path = self.root / name
        path.parent.mkdir(exist_ok=True, parents=True)
        path.write_bytes(content)
        return path

    def test_modes_read_from_source(self):
        db = self.root / "Preview"
        lib = Library(db, self.client, preview=True)
        self.addCleanup(lib.db.close)
        with patch("works.discover", side_effect=AssertionError("不访问工程")):
            self.assertEqual(len(lib.refresh()["items"]),1)
        for op in ["album","photoIndex","compare","record","folder","project","keepImage","addImages"]:
            with self.assertRaisesRegex(ValueError, "制作模式"):
                lib.request(op,dict(key=NAME))
        with self.assertRaises(ValueError):
            lib.configure(dict(creator=True,workspace=str(db),quantity=4))
        self.assertFalse(lib.creator)
        opts = dict(creator=True,workspace=str(self.root/"themes"),quantity=8,author="测试")
        lib.configure(opts)
        self.assertTrue(lib.items[NAME]["mine"])
        self.assertEqual(lib.items[NAME]["stage"],"first")
        source = self.path("外部/新图.png")
        result = lib.request("addImages",dict(key=NAME,files=[source],category="预览"))
        self.assertEqual(result["saved"], ["themes/测试/白桦/previews/1.0.0-新图.png"])
        self.assertFalse((db/"作品素材").exists())
        self.path(self.folder/"theme.toml", TOML.replace("1.0.0","0.3.0").encode())
        lib.refresh()
        self.assertEqual(lib.items[NAME]["stage"],"draft")
        other = Library(db,self.client,preview=True)
        self.addCleanup(other.db.close)
        self.assertTrue(other.creator)
        self.assertEqual(other.settings()["quantity"],8)
        other.configure(dict(opts,creator=False))
        with patch("works.discover",side_effect=AssertionError("关闭后不得扫描")):
            other.refresh()
        self.assertNotIn(NAME,other.items)
        self.assertIsNone(other.get("catalog"))
        self.assertFalse((db/"Previews").exists())

    def test_author_exact(self):
        items = [dict(id="A·图",author="Other"),dict(id="Al·图"),dict(id="a·图"),
                 dict(id="图",author=" A "),dict(id="A·内置",builtin=True)]
        works.identify(items," a ")
        self.assertEqual([x["mine"] for x in items],[False,False,True,True,False])
        works.identify(items,"")
        self.assertFalse(any(x["mine"] for x in items))

    def test_no_project_needed(self):
        lib = self.lib
        lib.configure(dict(creator=True,workspace="",quantity=5,author="Creator"))
        self.assertEqual(list(lib.items),["jade"])
        self.assertEqual(lib.request("photoIndex",{})["images"],[])

    def test_not_installed(self):
        self.assertFalse(self.lib.items[NAME]["installed"])
        self.lib.edit("favorite", dict(key=NAME, on=True))
        self.assertIn(NAME, self.lib.refresh()["favorites"])
        with self.assertRaises(ValueError):
            self.lib.apply(NAME, "jade")
        with self.assertRaises(ValueError):
            self.lib.try_theme(NAME, "jade")
        self.assertIsNone(self.lib.trial)
        with self.assertRaises(ValueError):
            self.lib.request("native", dict(key=NAME, layout="horizontal", style="light", count=5))

    def test_native_no_material_cache(self):
        for n in (2, 5, 10):
            self.lib.request("native", dict(key="jade", layout="horizontal", style="light", count=n))
            self.assertEqual(self.client.last, ("jade","horizontal","light",n))
        with self.assertRaises(ValueError):
            self.lib.request("native", dict(key="jade", layout="horizontal", style="light", count=11))
        self.assertFalse((self.lib.profile/"Previews").exists())
        self.assertFalse(self.store.exists())

    def test_sources_and_directories(self):
        self.path("source/测试/白桦/原画.png")
        self.path("Reference/测试/白桦/参考.png", PNG+b"ref")
        self.path("experiments/测试/白桦/v0.0.3/图 1.png", PNG+b"preview")
        self.path("experiments/测试/白桦/v0.0.3/未选.png", PNG+b"unused")
        self.path("themes/测试/白桦/assets/运行图.png", PNG+b"asset")
        self.path("Archive/私有.png", PNG+b"private")
        (self.folder / "README.md").write_text("[展开](../../../experiments/测试/白桦/v0.0.3/图%201.png)\n"
            "[禁止](../../../Archive/私有.png)\n[网址](https://example.com/a.png)", encoding="utf8")
        album = self.lib.request("album", dict(key=NAME))
        self.assertEqual([i["category"] for i in album["images"]], ["过程","原稿","参考"])
        first = album["images"][0]
        self.assertEqual(first["version"], "0.0.3")
        self.assertEqual(self.lib.preview(NAME), first["url"])
        self.lib.request("keepImage", dict(key=NAME,id=first["id"]))
        self.assertEqual((self.store/"0.0.3-过程-图 1.png").read_bytes(), PNG+b"preview")
        self.assertEqual(len(self.lib.request("photoIndex", {})["images"]), 3)

    def test_persist_collisions_and_reindex(self):
        a = self.path("外部/a.png")
        b = self.path("外部2/a.png", PNG+b"more")
        result = self.lib.request("addImages", dict(key=NAME, category="预览", files=[a,b,a]))
        self.assertEqual(len(set(result["saved"])), 2)
        self.assertEqual(a.read_bytes(), PNG)
        self.assertEqual(b.read_bytes(), PNG+b"more")
        self.assertEqual(len(list(works.photos(self.store))), 2)
        self.assertFalse(list(self.store.rglob("*.part")))
        (self.folder / "theme.toml").rename(self.folder / "disabled.toml")
        self.lib.refresh()
        self.assertNotIn(NAME, self.lib.items)
        self.assertEqual(len(list(works.photos(self.store))), 2)

    def test_import_earlier_version(self):
        img = self.path("外部/图.png")
        for version, file in (("0.0.4","0.0.4-过程-图.png"), ("","过程-图.png")):
            img.write_bytes(PNG + version.encode())
            self.lib.request("addImages", dict(key=NAME, version=version, category="过程", files=[img]))
            self.assertTrue((self.store/file).is_file())
        self.path(self.store/"v0.2.1"/"展开.png",PNG+b"nested")
        album = self.lib.request("album", dict(key=NAME))
        self.assertTrue(album["canSave"])
        self.assertEqual({(i["category"],i["version"],i["saved"]) for i in album["images"]},
                         {("过程","0.0.4",True),("过程","",True),("预览","0.2.1",True)})

    def test_stale_project_and_not_installed(self):
        img = self.path("外部/源图.png")
        with self.assertRaises(ValueError):
            self.lib.request("addImages",dict(key="jade",category="过程",files=[img]))
        (self.folder/"theme.toml").write_text(TOML.replace(NAME,"不同主题"),encoding="utf8")
        with self.assertRaises(ValueError):
            self.lib.request("addImages",dict(key=NAME,category="过程",files=[img]))
        self.assertFalse(self.store.exists())

    def test_project_preview_survives_trial_cleanup(self):
        img = self.path("experiments/测试/白桦/v0.1.1/0.1.1-展开.png")
        dst = works.preserve(NAME,"0.1.1","过程",img)
        self.assertEqual(dst, self.store/"0.1.1-过程-展开.png")
        self.assertEqual(works.preserve(NAME,"0.1.1","过程",img),dst)
        img.unlink()
        self.lib.refresh()
        album = self.lib.request("album",dict(key=NAME))
        self.assertEqual(len(album["images"]),1)
        self.assertTrue(album["images"][0]["saved"])
        self.assertEqual(album["images"][0]["name"],"展开")
        self.assertEqual(dst.read_bytes(),PNG)

    def test_reject_unsafe(self):
        img = self.path("外部/源图.png")
        for key, version, group in (("..","1.0.0","过程"),(NAME,"..","预览"),(NAME,"1.0.0","../外部")):
            with self.assertRaises(ValueError):
                works.preserve(key,version,group,img)
        with self.assertRaises(ValueError):
            works.preserve(NAME,"1.0.0","预览",self.path("坏图.png", b"not an image"))

    def test_package_match_and_cover(self):
        folder = self.root / "dist"
        folder.mkdir()
        for version in ["1.0.1", "1.0.0"]:
            with ZipFile(folder / (version + ".wtheme"),"w") as package:
                package.writestr("theme.toml", TOML.replace("1.0.0", version))
                package.writestr("preview.png", PNG)
        self.lib.refresh()
        self.assertEqual(self.lib.items[NAME]["project"]["version"], "1.0.0")
        self.assertEqual(self.lib.items[NAME]["project"]["packages"][0]["version"], "1.0.0")
        self.assertTrue(self.lib.preview(NAME).startswith("data:image/png;"))
        self.assertFalse(self.store.exists())

    def test_dist_only_uses_highest_package_without_sibling_files(self):
        from theme_actions import project_source
        folder = self.root / "dist"
        folder.mkdir()
        self.path(folder / "unrelated.png", PNG+b"other")
        for version in ("1.10.0", "1.2.0"):
            with ZipFile(folder / (version + ".wtheme"), "w") as package:
                package.writestr("theme.toml", TOML.replace(NAME,"成品").replace("1.0.0",version))
                package.writestr("preview.png", PNG)
        self.lib.refresh()
        item = self.lib.items["成品"]
        self.assertEqual(item["project"]["version"], "1.10.0")
        self.assertEqual(project_source(self.lib,item), folder/"1.10.0.wtheme")
        album = self.lib.request("album",dict(key="成品"))
        self.assertFalse(album["canSave"])
        self.assertEqual([x["name"] for x in album["images"]], ["包内封面"])
        installed = works.merge([dict(id="成品",version="0.8.0")], self.client)[0]
        self.assertEqual((installed["version"],installed["project"]["version"]), ("0.8.0","1.10.0"))

    def test_config_and_asset_differences(self):
        root = self.root / "installed"
        item = dict(self.lib.items[NAME],installed=True)
        self.path(root/NAME/"theme.toml", TOML.encode())
        self.assertEqual(works.compare(item,root), [])
        self.path(root/NAME/"theme.toml", (TOML+"# comment").encode())
        self.path(root/NAME/"assets"/"11.png")
        self.path(self.folder/"assets"/"20.png")
        changes = works.compare(item, root)
        self.assertTrue(any("配置项一致" in value for value in changes))
        self.assertIn("【仅安装版】 assets/11.png",changes)
        self.assertIn("【仅工程】 assets/20.png",changes)


@unittest.skipUnless(sys.platform == "win32", "Windows 分层窗口")
class CaptureTest(unittest.TestCase):
    @unittest.skipUnless((wind.PROJECT/"tools"/"isolated_windows.py").is_file(), "未配置可选的隔离工具")
    def test_decor_transparency_over_main_window(self):
        import sample_windows as capture
        rect = capture.windows.W.RECT(12, 20, 15, 21)
        black = b"\x00\x00\x00\xff"
        # 装饰窗覆盖了主窗，只有最右边的黑色像素真正属于装饰窗。
        with patch.object(capture, "point_window", side_effect=lambda p: 2 if p.x == 14 else 1):
            overlay = capture.clear_background(rect, 3, 1, black * 3, overlay=2)
            self.assertEqual(overlay[3::4], bytes([0, 0, 255]))
            self.assertEqual(capture.clear_background(rect, 3, 1, black * 3), black * 3)


if __name__ == "__main__":
    unittest.main()
