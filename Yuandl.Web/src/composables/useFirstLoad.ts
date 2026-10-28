import { ref } from "vue";

/**
 * 首屏加载态（配合 `PageSkeleton` 使用）。
 * ---------------------------------------------------------------------------
 * 为什么需要它：页面的 `loading` 通常**同时**承担两种语义 ——
 *   1. 首屏进入时的初次加载（此时页面是空的，只有一张骨架屏更合适）；
 *   2. 用户点「刷新」后的重新拉取（此时页面已有内容，应该保留结构 + 转圈遮罩）。
 * 用同一个 `loading` 渲染骨架屏，会导致每次刷新都把整页内容换成骨架屏，
 * 用户看到的是「表格闪一下变成骨架再变回来」，比不显示更糟。
 *
 * 用法：
 *   const { firstLoad, markLoaded } = useFirstLoad();
 *   // 模板：<PageSkeleton v-if="firstLoad" variant="list" :rows="8" />
 *   //      <el-table v-else v-loading="loading" ...>
 *   async function load() {
 *     try { ... } finally { markLoaded(); }
 *   }
 *
 * `markLoaded()` 是幂等的 —— 可以在 `finally` 里无条件调用，
 * 失败时也会结束首屏骨架（页面随后显示空列表 + 错误提示，而不是卡在骨架屏）。
 */
export function useFirstLoad() {
  /** 首屏是否仍在加载（true 时应显示骨架屏）。 */
  const firstLoad = ref(true);

  /**
   * 标记首屏加载结束。
   * 无论成功还是失败都应调用，避免失败时永久停留在骨架屏。
   */
  function markLoaded(): void {
    firstLoad.value = false;
  }

  return { firstLoad, markLoaded };
}
