"""素材目录只读，使用合成工程。"""
from pathlib import Path
import unittest
from unittest.mock import patch
from test_project_meta import Project
from manager import Library
import works


class SourceTests(Project, unittest.TestCase):
    def setUp(self):
        super().setUp()
        self.base = self.root/"source"
        self.folder = self.base/"系列/夜/初稿"
        self.folder.mkdir(parents=True)
        self.lib = Library(self.root/"private", self.wind, preview=True)
        self.addCleanup(self.lib.db.close)
        self.lib.creator = True
        self.lib.items = {"night":self.item}
        self.lib.project = self.root
        with self.lib.db:
            self.lib.put("workspace",str(self.root))

    def index(self):
        return self.lib.request("sourceIndex",{})

    def test_paths_owners_and_formats(self):
        for path in (self.base/"单图.webp",self.folder/"01.PNG",self.folder/"图.svg", self.folder/"a.py"):
            path.write_bytes(b"test")
        result = self.index()
        self.assertEqual(len(result["files"]),3)
        self.assertEqual(result["owners"],{"系列/夜":"night"})
        for image in result["images"]:
            self.assertEqual(Path(result["files"][image["id"]]), self.base / image["path"])
            self.assertEqual(image["owner"],None if image["folder"]=="." else "night")
            self.assertNotIn(str(self.root),image["path"])
        self.assertEqual(self.index(),result)

    def test_alias(self):
        with patch.object(works,"LOCAL",{}),patch.object(works,"HISTORIC",{"系列/夜":"旧目录"}):
            (self.base/"旧目录").mkdir()
            (self.base/"旧目录/封面.png").write_bytes(b"data")
            self.assertEqual(self.index()["images"][0]["owner"],"night")

    def test_reader_cannot_access(self):
        self.lib.creator = False
        with self.assertRaises(ValueError):
            self.index()

    def test_missing_empty_and_external(self):
        self.assertEqual(self.index()["images"],[])
        self.base.rename(self.root/"outside")
        with self.assertRaises(ValueError):
            self.index()

    def test_no_links(self):
        out = self.root/"outside.png"
        out.write_bytes(b"data")
        try:
            (self.folder/"link.png").symlink_to(out)
        except OSError:
            self.skipTest("系统不支持当前用户创建符号链接")
        self.assertEqual(self.index()["images"],[])
