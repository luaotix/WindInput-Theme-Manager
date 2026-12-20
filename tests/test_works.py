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

    def test_photo_files(self):
        source = self.path("source/带 空格/参考.png")
        photo = next(x for x in self.lib.request("photoIndex", {})["images"] if x["path"].endswith("参考.png"))
        self.assertEqual(self.lib.request("dragPhoto", photo), str(source))
        app = self.path("OneCommander.exe", b"")
        with patch.object(self.lib, "opener", return_value=str(app)), patch("manager.subprocess.Popen") as launch:
            self.lib.request("photoFolder", photo)
            self.assertEqual(launch.call_args.args[0], [str(app), "-o", str(source.parent), "-newtab"])
        for change in (dict(path="../test.png"), dict(id="unregistered")):
            with self.assertRaises(ValueError):
                self.lib.request("dragPhoto", dict(photo, **change))
        self.assertEqual(source.read_bytes(), PNG)
        source.unlink()
        with self.assertRaises(ValueError):
            self.lib.request("dragPhoto", photo)
        self.path("themes/测试/白桦/preview.png")
        self.lib.refresh()
        item = self.lib.request("album", dict(key=NAME))["images"][0]
        self.assertEqual(self.lib.request("dragPhoto", dict(item,owner=NAME)),str(self.folder/"preview.png"))

    def test_photo_management(self):
        source = self.path("source/fresh.png")
        other = self.path("source/other.png")
        lib = self.lib
        photo = next(x for x in lib.request("photoIndex", {})["images"] if x["path"]=="source/fresh.png")
        self.assertTrue(lib.request("favoritePhoto", dict(photo, favorite=True)))
        lib.refresh()
        images = lib.request("photoIndex", {})["images"]
        self.assertEqual([x["path"] for x in images if x["favorite"]], ["source/fresh.png"])
        self.assertEqual(source.read_bytes(), PNG)
        self.assertFalse(lib.request("favoritePhoto", dict(photo, favorite=False)))
        with patch("manager.recycle") as send:
            with self.assertRaises(ValueError):
                lib.request("recyclePhoto", dict(photo, path="source/other.png"))
            source.write_bytes(PNG+b"modified")
            with self.assertRaises(ValueError):
                lib.request("recyclePhoto", photo)
            send.assert_not_called()
            fresh = next(x for x in lib.request("photoIndex", {})["images"] if x["path"]==photo["path"])
            lib.request("favoritePhoto", dict(fresh, favorite=True))
            lib.request("recyclePhoto", fresh)
            send.assert_called_once_with(source)
            self.assertFalse(lib.picture_marks()[1])
            self.assertTrue(other.exists())

    def test_modes_read_from_source(self):
        db = self.root / "Preview"
        lib = Library(db, self.client, preview=True)
        self.addCleanup(lib.db.close)
        with patch("works.discover", side_effect=AssertionError("不访问工程")):
            self.assertEqual(len(lib.refresh()["items"]),1)
        for op in ["album","photoIndex","dragPhoto","photoFolder","favoritePhoto","recyclePhoto","compare","record","folder","project","keepImage","addImages"]:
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

    def test_unified_tree_tracks_files_not_only_names(self):
        first = self.path("source/测试/白桦/原画.png")
        self.path("source/测试/白桦/初稿/原画.png")
        self.path("source/未分配/原画.png")
        self.path("themes/测试/白桦/previews/横排.png", PNG + b"second")
        full = self.lib.request("photoIndex", {})
        self.assertEqual(len(full["images"]),4)
        self.assertEqual(len({i["path"] for i in full["images"]}),4)
        own = self.lib.request("photoIndex",dict(key=NAME))
        self.assertEqual(len(own["images"]),3)
        self.assertTrue(all(i["owner"] == NAME for i in own["images"]))
        self.assertTrue(all(i["modified"] and i["bytes"] for i in own["images"]))
        self.assertFalse(any("未分配" in p for p in own["files"].values()))
        first.write_bytes(PNG + b"edited")
        fresh = self.lib.request("photoIndex",dict(key=NAME,reload=True))
        image = next(i for i in fresh["images"] if i["path"]=="source/测试/白桦/原画.png")
        self.assertEqual(image["bytes"],first.stat().st_size)
        self.assertEqual(image["modified"],first.stat().st_mtime_ns//1_000_000)

    def test_sources_and_directories(self):
        self.path("source/测试/白桦/原画.png")
        self.path("source/测试/白桦/作者参考.png", PNG+b"ref")
        self.path("experiments/测试/白桦/v0.0.3/图 1.png", PNG+b"preview")
        self.path("experiments/测试/白桦/v0.0.3/未选.png", PNG+b"unused")
        self.path("themes/测试/白桦/assets/运行图.png", PNG+b"asset")
        self.path("Archive/私有.png", PNG+b"private")
        (self.folder / "README.md").write_text("[展开](../../../experiments/测试/白桦/v0.0.3/图%201.png)\n"
            "[禁止](../../../Archive/私有.png)\n[网址](https://example.com/a.png)", encoding="utf8")
        album = self.lib.request("album", dict(key=NAME))
        self.assertEqual([i["category"] for i in album["images"]], ["过程","原稿","原稿"])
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
        cover = self.lib.request("photoIndex", dict(key=NAME))["images"][0]
        with patch.object(self.lib, "_launch_folder") as launch:
            self.lib.request("photoFolder", cover)
            launch.assert_called_once_with(folder)
        exported = Path(self.lib.request("dragPhoto", cover))
        self.addCleanup(self.lib._drag_dir.cleanup)
        self.assertEqual(exported.read_bytes(), PNG)
        self.assertEqual(Path(self.lib.request("dragPhoto", cover)), exported)
        self.assertFalse((folder/"preview.png").exists())
        self.assertTrue(self.lib.request("favoritePhoto", dict(cover, favorite=True)))
        self.assertTrue(self.lib.request("photoIndex", {})["images"][0]["favorite"])
        with patch("manager.recycle") as send, self.assertRaises(ValueError):
            self.lib.request("recyclePhoto", cover)
        send.assert_not_called()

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

    def test_photo_index_excludes_case_material(self):
        self.path("source/测试/白桦/关联.png", PNG + b"owned")
        self.path("themes/独立示例图片/技法/水彩.png", PNG + b"free")
        full = self.lib.request("photoIndex", {})
        by_path = {i["path"]: i for i in full["images"]}
        self.assertIn("source/测试/白桦/关联.png", by_path)
        self.assertNotIn("themes/独立示例图片/技法/水彩.png", by_path)
        self.assertEqual(by_path["source/测试/白桦/关联.png"]["owner"], NAME)
        self.assertEqual(len(by_path), len(full["images"]))
        own = self.lib.request("photoIndex", dict(key=NAME))
        own_paths = {i["path"] for i in own["images"]}
        self.assertIn("source/测试/白桦/关联.png", own_paths)
        self.assertNotIn("themes/独立示例图片/技法/水彩.png", own_paths)

    def test_changelog_heading_and_summary(self):
        log = self.folder / "CHANGELOG.md"
        log.write_text(
            "## v1.0.2 · 2026-11-28 · 调整颜色\n"
            "- 试包 SHA-256 为 " + "a"*64 + "。\n"
            "- **选中项**改用浅青色。与 2026-10-30 的配色对照。\n"
            "## 0.19 · 暗色 · 2026 年 12 月 5 日\n- [预览图](test.png)\n- 统一暗色边缘。\n"
            "## 1.0.0 · 2026-11-30\n- MD5 校验值已更新。\n"
            "## 2026-12-12 · 试打沿革\n试打已完成。\n"
            "## 0.1.0 初稿\n", encoding="utf8")
        rows = works.parse_changelog(log)
        self.assertEqual(len(rows), 4)
        self.assertEqual(rows[0], dict(version="1.0.2", title="调整颜色", date="2026-11-28",
                                       summary="选中项改用浅青色。"))
        self.assertEqual(rows[1], dict(version="0.19", title="暗色", date="2026年12月5日",
                                       summary="统一暗色边缘。"))
        self.assertEqual(rows[2]["title"], "")
        self.assertEqual(rows[2]["summary"], "")
        self.assertEqual(rows[3]["version"], "")
        self.assertEqual(rows[3]["title"], "试打沿革")

    def test_parse_changelog_extracts_versions_and_summaries(self):
        log = self.folder / "CHANGELOG.md"
        log.write_text(
            "# 变更记录\n\n"
            "## 1.0.2 调整留白（正式发行）\n\n"
            "2026 年 12 月 10 日。调整上下边距至 12px。[预览](previews/1.0.2.png)\n\n"
            "## 1.0.1 纸上流星\n\n"
            "2026-12-08 替换翻页箭头为流星图标。\n",
            encoding="utf8",
        )
        album = self.lib.request("album", dict(key=NAME))
        self.assertEqual(len(album["timeline"]), 2)
        self.assertEqual(album["timeline"][0]["version"], "1.0.2")
        self.assertEqual(album["timeline"][0]["title"], "调整留白（正式发行）")
        self.assertEqual(album["timeline"][0]["date"], "2026年12月10日")
        self.assertIn("调整上下边距至 12px", album["timeline"][0]["summary"])
        self.assertNotIn("previews/1.0.2.png", album["timeline"][0]["summary"])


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
