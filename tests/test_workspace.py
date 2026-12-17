"""任意目录、空配置、跨目录读取与停用后的写入边界。"""
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from zipfile import ZipFile

from test_works import Client, TOML, PNG, NAME
from manager import Library
from theme_actions import project_source
from workspace import Workspace, detect


class WorkspaceTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.base = Path(tmp.name).resolve()
        self.profile = self.base/"personal"
        self.lib = Library(self.profile, Client(), preview=True)
        self.addCleanup(self.lib.db.close)
        self.src = self.base/"work"/"我的设计"
        self.art = self.base/"other"/"手稿"
        self.sub = Path("a/b/c/d")
        self.path = self.src/self.sub
        self.path.mkdir(parents=True)
        (self.path/"theme.toml").write_text(TOML, encoding="utf8")
        (self.art/self.sub).mkdir(parents=True)
        (self.art/self.sub/"a.png").write_bytes(PNG)

    def save(self, **dirs):
        return self.lib.request("settings",dict(creator=True,quantity=5,directories=dirs))["settings"]

    def test_empty_and_images_only(self):
        settings = self.save()
        self.assertFalse(settings["hasProjects"] or settings["hasPictures"] or settings["workspace"])
        self.assertNotIn(NAME,self.lib.items)
        settings = self.save(originals=self.art)
        self.assertFalse(settings["hasProjects"])
        self.assertTrue(settings["hasPictures"])
        self.assertEqual(self.lib.request("photoIndex",{})["images"][0]["path"],"手稿/a/b/c/d/a.png")
        self.assertFalse(self.save(originals=self.art,disabled=["originals"])["hasPictures"])
        self.assertEqual(self.lib.request("photoIndex",{})["images"],[])

    def test_custom_layout(self):
        ignored=self.src/"待排除的模板"
        ignored.mkdir()
        (ignored/"theme.toml").write_text(TOML.replace(NAME,"隐藏"),encoding="utf8")
        settings=self.save(projects=self.src, originals=self.art, exclude=[ignored],previewName="展示")
        self.assertNotIn("隐藏",self.lib.items)
        self.assertEqual(project_source(self.lib,self.lib.items[NAME]),self.path)
        self.assertEqual(self.lib.request("projectMeta",dict(key=NAME))["description"],"")
        photo=self.lib.request("photoIndex",dict(key=NAME))["images"][0]
        self.assertEqual(photo["owner"], NAME)
        self.lib.request("addImages",dict(key=NAME,category="预览",files=[self.art/self.sub/"a.png"]))
        self.assertTrue(list((self.path/"展示").glob("*.png")))
        again=Library(self.profile,Client(),preview=True)
        self.addCleanup(again.db.close)
        self.assertEqual(again.refresh()["settings"]["directories"],settings["directories"])
        self.save(projects=self.src)
        self.assertIn("隐藏",self.lib.items)
        with self.assertRaises(ValueError):
            self.lib.request("recyclePhoto",photo)
        self.assertFalse(self.lib.request("album",dict(key=NAME))["canSave"])
        self.assertEqual(project_source(self.lib,self.lib.items[NAME]),self.path)

    def test_shelf_and_packages(self):
        shelf=self.base/"暂停"
        folder=shelf/self.sub
        folder.mkdir(parents=True)
        package=folder/"a.wtheme"
        with ZipFile(package,"w") as archive:
            archive.writestr("theme.toml",TOML)
            archive.writestr("preview.png",PNG)
        self.save(archive=shelf)
        self.assertTrue(self.lib.items[NAME]["project"]["shelved"])
        self.assertEqual(project_source(self.lib,self.lib.items[NAME]),package)
        settings=self.save(archive=shelf,disabled=["archive"])
        self.assertEqual(settings["directories"]["archive"],str(shelf))
        self.assertNotIn(NAME,self.lib.items)
        self.save(packages=shelf)
        self.assertTrue(self.lib.items[NAME]["project"]["packageOnly"])
        self.assertEqual(project_source(self.lib,self.lib.items[NAME]),package)

    def test_extra_and_safety(self):
        self.save(extras=[self.art])
        photo=self.lib.request("photoIndex",{})["images"][0]
        with patch("manager.recycle") as recycle:
            self.lib.request("recyclePhoto", photo)
            recycle.assert_called_once_with(self.art/self.sub/"a.png")
        for change in (dict(projects="relative"),dict(previewName="../outside"),dict(extras=[self.art,self.art])):
            with self.assertRaises(ValueError):
                self.save(**change)
        self.assertEqual(detect(self.src,Workspace({})),{"projects":str(self.src)})
        self.assertEqual(detect(self.art,Workspace({})),{})
        with self.assertRaises(ValueError):
            self.lib.layout.resolve("手稿/../outside.png")
