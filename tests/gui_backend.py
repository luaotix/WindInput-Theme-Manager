from pathlib import Path
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from manager import Library, Wind, serve


class ReadOnly(Wind):
    def cli(self, *args):
        if args != ("theme", "list"):
            raise RuntimeError("界面测试禁止日用写操作")
        return super().cli(*args)


with tempfile.TemporaryDirectory() as folder:
    library = Library(Path(folder), ReadOnly(), preview=True)
    try:
        serve(library)
    finally:
        library.db.close()
