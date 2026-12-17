"""Windows Shell 单文件回收。拒绝不走回收站的删除通知。"""
import ctypes as c
from uuid import UUID

PTR = c.c_void_p
HRESULT = c.c_long


def guid(value):
    return (c.c_byte * 16).from_buffer_copy(UUID(value).bytes_le)


def recycle(path):
    ole = c.OleDLL("ole32")
    shell = c.OleDLL("shell32")
    callback = c.WINFUNCTYPE
    operation, item = PTR(), PTR()

    def call(obj, slot, *args):
        table = c.cast(obj, c.POINTER(c.POINTER(PTR))).contents
        method = callback(HRESULT, PTR, *(type(a) for a in args))(table[slot])
        status = method(obj, *args)
        if status < 0:
            raise OSError("图片未能移入回收站，请检查权限或文件占用。")

    # IFileOperationProgressSink。对象与回调在同步 PerformOperations 返回后一起释放。
    supported = {UUID(x).bytes_le for x in ("00000000-0000-0000-C000-000000000046",
                                           "04b0f1a7-9490-44bc-96e1-4296a31252e2")}
    def query(this, iid, out):
        if c.string_at(iid, 16) not in supported:
            out[0] = None
            return -2147467262  # E_NOINTERFACE
        out[0] = this
        return 0

    def before_delete(this, flags, source):
        return 0 if flags & 0x80 else -2147467260  # TSF_DELETE_RECYCLE_IF_POSSIBLE / E_ABORT

    recycled = False
    def after_delete(this, flags, source, result, destination):
        nonlocal recycled
        recycled = result >= 0 and bool(flags & 0x80)
        return 0

    # Windows x64 使用统一调用约定，未使用的事件只返回 S_OK。
    noop = callback(HRESULT, PTR)(lambda this: 0)
    reference = callback(c.c_ulong, PTR)(lambda this: 1)
    methods = [callback(HRESULT, PTR, PTR, c.POINTER(PTR))(query), reference, reference,
               *([noop] * 8),
               callback(HRESULT, PTR, c.c_uint, PTR)(before_delete),
               callback(HRESULT, PTR, c.c_uint, PTR, HRESULT, PTR)(after_delete),
               *([noop] * 6)]
    table = (PTR * len(methods))(*(c.cast(m, PTR) for m in methods))
    sink = c.cast(c.pointer(c.cast(table, PTR)), PTR)
    ole.CoInitializeEx(None, 2)
    try:
        ole.CoCreateInstance(guid("3ad05575-8857-4850-9277-11b85bdb8e09"), None, 1,
                             guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), c.byref(operation))
        shell.SHCreateItemFromParsingName(c.c_wchar_p(str(path)), None,
                                          guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), c.byref(item))
        # FOFX_RECYCLEONDELETE | FOFX_EARLYFAILURE | FOF_NOERRORUI | FOF_NOCONFIRMATION | FOF_SILENT
        call(operation, 5, c.c_uint(0x180414))
        call(operation, 18, item, sink)  # DeleteItem
        call(operation, 21)  # PerformOperations
        if not recycled or path.exists():
            raise OSError("未能确认图片已移入回收站，请刷新检查。")
    finally:
        if item:
            call(item, 2)
        if operation:
            call(operation, 2)
        ole.CoUninitialize()
