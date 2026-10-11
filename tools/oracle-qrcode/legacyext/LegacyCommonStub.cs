// 旧工程 `Yuandl.Common/Helper/ConvertHelper.cs` 里被 QRCode 相关文件用到的两个扩展方法。
//
// ⚠️ 为什么不 `Compile Include` 整个 ConvertHelper.cs：那会拖进
// `System.ComponentModel` / `DataTable` / 大量与本页无关的 `ToXxx` 转换，
// 且其中若干方法依赖 `Newtonsoft.Json` 的序列化行为，与本页无关。
// 因此按 `oracle-ico/LegacyStubs.cs` 的既有做法**逐字复制**这两个方法体，
// 使旧源码可原样编译；忠实度靠逐行对照 + 注释里的旧行号保证。
//
// 必须是 public：`BarCodeModelConverter.cs`（在 Oracle.csproj 侧）要调 `ObjToString()`。
namespace Yuandl.Common.Helper;

public static class LegacyConvertHelper
{
    /// <summary>逐字复制自旧 <c>ConvertHelper.ObjToString</c>（旧文件第 32-36 行）。</summary>
    public static string ObjToString(this object thisValue)
    {
        if (thisValue != null) return (thisValue.ToString() ?? "").Trim();
        return "";
    }

    /// <summary>逐字复制自旧 <c>ConvertHelper.IsNullOrEmpty</c>（旧文件第 564-567 行）。</summary>
    public static bool IsNullOrEmpty(this object thisValue)
    {
        return thisValue == null || thisValue?.ObjToString() == "" || thisValue?.ObjToString() == "undefined" || thisValue?.ObjToString() == "null" || thisValue?.ObjToString() == "{}" || string.IsNullOrWhiteSpace(thisValue?.ObjToString());
    }

    /// <summary>逐字复制自旧 <c>ConvertHelper.ToInt32</c>（旧文件第 58-72 行）。
    /// 只为让 <c>ImageHelper.cs</c> 里若干 <c>xxx.ToInt32()</c> 编译通过（本页并不走那些分支）。</summary>
    public static Int32 ToInt32(this object obj, Int32 value = 0)
    {
        if (!obj.IsNullOrEmpty() && obj != DBNull.Value && obj.ToString() != "NaN")
        {
            int result;
            if (Int32.TryParse(obj.ToString(), out result))
                return result;
            else
                return value;
        }
        else
        {
            return value;
        }
    }
}
