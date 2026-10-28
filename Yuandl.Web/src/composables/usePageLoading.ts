import { ref } from "vue";

/**
 * 页面级「首次数据加载」态（配合 `v-loading` 使用）。
 * ---------------------------------------------------------------------------
 * 与 `useFirstLoad` 的分工：
 *   · `useFirstLoad` → 骨架屏（`PageSkeleton`）：适合首屏就是一张列表/表单，
 *     加载期间用骨架占位，避免"先空后跳"；
 *   · `usePageLoading` → 遮罩 loading：适合页面结构已经渲染、只是数据还没到
 *     （例如协议页要先拉一份宿主下发的配置/选项），用遮罩盖住不可交互的控件。
 *
 * 用法（把挂载期的初始化整段包进 try，`finally` 里收尾，失败也一定会关掉）：
 *   const { pageLoading, markLoaded } = usePageLoading();
 *   onMounted(async () => {
 *     try {
 *       // …宿主调用…
 *     } finally {
 *       markLoaded();
 *     }
 *   });
 *   模板：<div class="xxx-page" v-loading="pageLoading">
 *
 * 🔴 `markLoaded()` 幂等，且必须在 `finally` 里调用：页面里常有
 *    「桥不可用直接 return」的分支，漏掉它会让遮罩一直转。
 */
export function usePageLoading() {
  /** 是否仍在首次加载（true 时页面覆盖 loading 遮罩）。 */
  const pageLoading = ref(true);

  /**
   * 标记首次加载结束（成功、失败、提前返回都要调）。
   */
  function markLoaded(): void {
    pageLoading.value = false;
  }

  return { pageLoading, markLoaded };
}
