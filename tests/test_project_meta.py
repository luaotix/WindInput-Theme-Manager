from pathlib import Path
import sys
import tomllib
import unittest
from unittest.mock import patch

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
import project_meta
from manager import Library
from tempfile import TemporaryDirectory
from test_room import FakeWind
import works


class Project:
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = root = Path(tmp.name).resolve()
        self.addCleanup(works.configure, works.PROJECT)
        works.configure(root)
        self.wind = FakeWind()
        self.wind.user = root / "installed"
        self.config = '[meta]\nname="night"\nversion="0.99.3"\nauthor="示例"\n[bar]\nimage="assets/x.png"\n'
        self.item = dict(id="night", version="0.99.3", builtin=False, installed=True,
                         project=dict(path="themes/系列/夜", version="0.99.3", packages=[]))
        self.source = root / self.item["project"]["path"]
        self.live = self.wind.user / "night"
        for target in (self.source, self.live):
            (target/"assets").mkdir(parents=True)
            (target/"theme.toml").write_text(self.config, encoding="utf-8")
            (target/"assets/x.png").write_bytes(b"png")


class MetadataTests(Project, unittest.TestCase):
    def setUp(self):
        super().setUp()
        self.path=self.source/"theme.toml"
        self.profile=self.root/"private"
        self.lib=Library(self.profile,self.wind,preview=True)
        self.addCleanup(self.lib.db.close)
        self.lib.creator=True
        self.lib.items={"night":self.item}
        self.lib.project=self.root
        with self.lib.db:
            self.lib.put("workspace",str(self.root))

    def edit(self,rev,description,tags):
        return self.lib.request("saveProjectMeta",dict(key="night",revision=rev,description=description,tags=tags))

    def current(self):
        return self.lib.request("projectMeta",dict(key="night"))

    def test_preserves_comments_other_sections_and_installed(self):
        source=self.config.replace("[bar]",'description = "夜 # 1"  # 保留\n'
            "tags = '旧,配色' # 5 个\n[bar]\ndescription = '请勿修改'")
        raw=b"\xef\xbb\xbf"+source.replace("\n","\r\n").encode()
        self.path.write_bytes(raw)
        before=(self.live/"theme.toml").read_bytes()
        initial=self.current()
        self.assertEqual(initial["tags"],"旧,配色")
        result=self.edit(initial["revision"],'“夜” # "1"\n换行',"配色，浅色、图片")
        self.assertEqual(self.current()["tags"],"配色,浅色,图片")
        self.assertEqual(self.current()["description"],'“夜” # "1"\n换行')
        updated=self.path.read_bytes()
        self.assertTrue(updated.startswith(b"\xef\xbb\xbf"))
        self.assertEqual(updated.count(b"\r\n"),raw.count(b"\r\n"))
        self.assertIn('# 保留'.encode(),updated)
        self.assertIn("description = '请勿修改'".encode(),updated)
        self.assertEqual((self.profile/result["backup"]).read_bytes(),raw)
        self.assertEqual(before,(self.live/"theme.toml").read_bytes())
        self.assertFalse(self.wind.writes)

    def test_tags_only_preserve_description(self):
        raw = b"[meta]\ndescription = '  abc  '\ntags = 'one'\n"
        self.assertEqual(project_meta.rewrite(raw,"  abc  ","two"),
                         raw.replace(b"'one'",b'"two"'))

    def test_missing_fields_roundtrip(self):
        existing=self.current()
        saved=self.edit(existing["revision"],"新主题","纸面")
        self.assertTrue(saved["changed"])
        self.assertFalse(self.edit(saved["revision"],"新主题","纸面")["changed"])
        self.assertEqual(tomllib.loads(self.path.read_text("utf8"))["bar"]["image"],"assets/x.png")

    def test_external_edit_wins(self):
        existing=self.current()
        changed=self.path.read_bytes()+b"# concurrent edit\n"
        self.path.write_bytes(changed)
        with self.assertRaisesRegex(ValueError,"外部"):
            self.edit(existing["revision"],"text","图")
        self.assertEqual(self.path.read_bytes(),changed)

    def test_invalid_tags_and_reader_mode(self):
        rev=self.current()["revision"]
        for tags in ("一,二,三,四,五,六","重复,重复"):
            with self.assertRaises(ValueError):
                self.edit(rev,"a",tags)
        self.lib.creator=False
        with self.assertRaises(ValueError):
            self.edit(rev,"b","图")
        self.assertEqual(self.path.read_text("utf8"),self.config)

    def test_failed_replace_keeps_original_and_no_temp(self):
        rev=self.current()["revision"]
        with patch.object(project_meta.os,"replace",side_effect=PermissionError("in use")):
            with self.assertRaises(PermissionError):
                self.edit(rev,"新版","文")
        self.assertEqual(self.path.read_text("utf8"),self.config)
        self.assertFalse(list(self.source.glob(".wtm-*.tmp")))
