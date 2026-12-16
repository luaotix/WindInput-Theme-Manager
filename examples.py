"""右侧预览单独调度。只渲染最后一个请求，PNG 经管道返回，不保存到磁盘。"""
import json
from pathlib import Path
from queue import Queue, Empty
import subprocess
import sys
from threading import Thread

ROOT = Path(__file__).resolve().parent
MODES = ("candidate_top", "candidate_inline", "app_inline")


class PreviewSession:
    """进程只接收已验证的主题标识与显示参数。超时不会卡住主题库和试打退出。"""
    def __init__(self):
        self.proc = subprocess.Popen(
            [sys.executable, "-B", "-X", "utf8", "-u", "sample_windows.py"],
            cwd=ROOT, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
            stderr=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW)
        self.responses = Queue()
        Thread(target=self._read, daemon=True).start()

    def _read(self):
        try:
            with self.proc.stdout as stream:
                for line in stream:
                    self.responses.put(line)
        finally:
            self.responses.put(None)

    def render(self, job, mode):
        self.proc.stdin.write(json.dumps(dict(job, mode=mode)).encode() + b"\n")
        self.proc.stdin.flush()
        try:
            raw = self.responses.get(timeout=20)
        except Empty:
            raise TimeoutError("隔离清风渲染超时，请稍后重试。") from None
        if not raw:
            raise RuntimeError("隔离预览未能启动，请检查清风和项目工具。")
        response = json.loads(raw)
        if "error" in response:
            raise RuntimeError(response["error"] or "隔离清风渲染失败，请重试。")
        return response["frame"]

    def close(self):
        # 关闭输入流，由隔离工具自行回收它创建的客户端、测试桌面与临时数据。
        try:
            self.proc.stdin.close()
        except OSError:
            pass
        try:
            self.proc.wait(timeout=2)
        except subprocess.TimeoutExpired:
            pass


class Examples:
    def __init__(self):
        self.queue = Queue()
        self.worker = None
        self.latest = None

    def submit(self, request, item, args, reply):
        if not item or item["revision"] != args["revision"]:
            raise ValueError("主题版本已变化，请刷新后重试。")
        if args["layout"] not in ("horizontal", "vertical") or args["style"] not in ("light", "dark"):
            raise ValueError("无效的预览布局")
        job = dict(key=item["id"], revision=item["revision"], builtin=item["builtin"],
                   layout=args["layout"], style=args["style"])
        self.latest = request
        self.queue.put((request, job, reply))
        if not self.worker or not self.worker.is_alive():
            self.worker = Thread(target=self._render, daemon=True)
            self.worker.start()

    def cancel(self):
        self.latest = None

    def close(self):
        self.cancel()
        if self.worker:
            self.queue.put(None)
            self.worker.join(timeout=1.2)

    def _render(self):
        session = None
        try:
            while True:
                try:
                    task = self.queue.get(timeout=4 if session else None)
                except Empty:
                    session.close()
                    session = None
                    continue
                if task is None:
                    break
                request, job, reply = task
                try:
                    first = None
                    for index, mode in enumerate(MODES):
                        if request != self.latest:
                            break
                        if not session:
                            session = PreviewSession()
                        frame = session.render(job, mode)
                        if request != self.latest:
                            break
                        if index == 0:
                            first = frame
                        elif mode == "app_inline" and first == frame:
                            raise RuntimeError("未确认应用内和顶部编码的区别，请重试。")
                        reply(dict(id=request, index=index, frame=frame))
                    reply(dict(id=request, data=request == self.latest))
                except (KeyError, OSError, ValueError, RuntimeError, subprocess.SubprocessError) as exc:
                    reply(dict(id=request, error=str(exc)))
                    if session:
                        session.close()
                        session = None
                finally:
                    first = frame = None
        finally:
            if session:
                session.close()
