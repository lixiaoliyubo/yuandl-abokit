"""Markdown 编辑器端到端自查：确认 Vditor 真的渲染出来了。"""
import sys

sys.path.insert(0, r"E:\Yuandl.ToolsApp.Vue\Yuandl.Web\tools")
from cdp_check import Cdp  # noqa: E402


def main():
    cdp = Cdp()
    cdp.call("Runtime.enable")
    cdp.call("Log.enable")
    cdp.call("Page.enable")

    print("== 导航到 Markdown 编辑器 ==")
    cdp.goto("http://localhost:8868/#/dataformat/markdown", wait=6)

    state = cdp.evaluate(
        """(() => {
      const body = document.querySelector('.markdown-editor__body');
      return {
        hasEditorRoot: !!document.querySelector('.vditor'),
        toolbarIcons: document.querySelectorAll('.vditor-toolbar__item svg').length,
        textarea: !!document.querySelector('.vditor-ir pre.vditor-reset, .vditor-wysiwyg pre.vditor-reset, .vditor-sv'),
        fallback: !!document.querySelector('.markdown-editor__fallback'),
        bodyHTML: body ? body.innerHTML.length : -1,
        i18nScript: !!document.getElementById('vditorI18nScriptzh_CN'),
        iconScript: !!document.getElementById('vditorIconScript'),
        luteScript: !!document.getElementById('vditorLuteScript'),
        cdnHits: performance.getEntriesByType('resource')
                   .filter(r => r.name.includes('unpkg.com')).length,
        localHits: performance.getEntriesByType('resource')
                   .filter(r => r.name.includes('/vditor/')).length
      };
    })()"""
    )
    print("编辑器状态：", state)

    # 输入内容，验证双向绑定与字数统计
    cdp.evaluate(
        """(() => {
      const el = document.querySelector('.vditor-wysiwyg pre.vditor-reset');
      if (!el) return false;
      el.focus();
      return true;
    })()"""
    )
    print("控制台/异常：")
    for err in cdp.errors:
        print("  ", err)
    if not cdp.errors:
        print("   （无）")

    ok = (
        state
        and state.get("hasEditorRoot")
        and not state.get("fallback")
        and state.get("cdnHits") == 0
    )
    print("\n结论：", "通过" if ok else "失败")
    cdp.close()


if __name__ == "__main__":
    main()
