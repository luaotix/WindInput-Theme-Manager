using System.Security.Cryptography;

namespace Wtm.Core;

// 窗口内待确认操作和编辑记录的临时标识，与持久化的方案编号无关。
internal static class OperationToken
{
    internal static string Create()
    {
        var bytes = new byte[16];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        return PathUtil.ToHex(bytes);
    }
}
