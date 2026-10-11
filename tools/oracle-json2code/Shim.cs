// 旧工程 `Yuandl.Common.Helper.ConvertHelper.IsNullOrEmpty` 的等价打桩。
// 原文（Object 扩展方法）逐字复刻，只补了一个 ObjToString 以便独立编译。

namespace Yuandl.Common.Helper;

public static class ConvertHelper
{
    private static string ObjToString(object? value)
    {
        return value?.ToString() ?? string.Empty;
    }

    /// <summary>原方法：见 Yuandl.Common/Helper/ConvertHelper.cs 第 564 行</summary>
    public static bool IsNullOrEmpty(this object? thisValue)
    {
        return thisValue == null
            || ObjToString(thisValue) == ""
            || ObjToString(thisValue) == "undefined"
            || ObjToString(thisValue) == "null"
            || ObjToString(thisValue) == "{}"
            || string.IsNullOrWhiteSpace(ObjToString(thisValue));
    }
}
