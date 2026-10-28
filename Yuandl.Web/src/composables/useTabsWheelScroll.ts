import { onBeforeUnmount, onMounted } from "vue";

/**
 * el-tabs 标签栏的「竖向滚轮 → 横向滚动」增强。
 * ---------------------------------------------------------------------------
 * 为什么需要它：
 *   Element Plus 2.14 的标签栏确实内置了滚轮支持，但 `useWheel` 在横向布局下
 *   **只认 `deltaX`**（见 element-plus/es/components/virtual-list/src/hooks/use-wheel.mjs）。
 *   普通鼠标只有 `deltaY`，于是「标签多到放不下」时用户只能去点左右箭头，
 *   滚轮完全没反应 —— 手感和浏览器标签页不一致。
 *
 * 做法：
 *   监听文档级 `wheel`（冒泡阶段、`passive: false`），命中可滚动的标签栏时
 *   把竖向增量换算成一次带 `deltaX` 的**合成 wheel 事件**，派发给 EP 自己的
 *   `.el-tabs__nav`，让它的滚动逻辑（含边界夹取、平滑 transform）照常生效。
 *   👉 不自己改 `transform`：EP 内部持有 `navOffset` 状态，外部直接改样式会在
 *      下一次 `onUpdated` 被覆盖，只有走它的事件入口才是稳的。
 *
 * 边界：
 *   · 横向增量（触控板横扫 / Shift+滚轮）原样交给 EP，不拦截；
 *   · 已滚到头/尾时**不拦截**，让页面接着滚动，避免"滚轮被标签栏吃掉"；
 *   · `deltaMode !== 0`（按行/按页滚动）不做换算，直接放行。
 */
export function useTabsWheelScroll() {
  /**
   * 合成事件登记表。
   * 派发出去的 wheel 会再次冒泡到本监听器，用弱引用登记可避免二次换算（死循环）。
   */
  const syntheticEvents = new WeakSet<Event>();

  /**
   * 找到滚轮所在的可滚动标签栏里的 `.el-tabs__nav`。
   * @param target 事件目标
   * @returns 可滚动时返回 nav 元素，否则 null
   */
  function resolveNav(target: EventTarget | null): HTMLElement | null {
    // 只有元素节点才有 closest
    if (!(target instanceof Element)) return null;

    const wrap = target.closest<HTMLElement>(".el-tabs__nav-wrap");
    // 未溢出时 EP 不加 is-scrollable，也没有箭头按钮，无需接管
    if (!wrap || !wrap.classList.contains("is-scrollable")) return null;

    return wrap.querySelector<HTMLElement>(".el-tabs__nav");
  }

  /**
   * 判断某个方向的滚动是否已经到头（到头就把滚轮还给页面）。
   * @param wrap 标签栏外层容器
   * @param direction 滚动方向：正数 = 向右
   * @returns 已到边界返回 true
   */
  function isAtEdge(wrap: HTMLElement, direction: number): boolean {
    const btnSelector = direction > 0 ? ".el-tabs__nav-next" : ".el-tabs__nav-prev";
    const button = wrap.querySelector<HTMLElement>(btnSelector);
    // 按钮不存在或带 is-disabled 都视为到头
    return !button || button.classList.contains("is-disabled");
  }

  /**
   * 文档级滚轮处理：把竖向滚动换成标签栏的横向滚动。
   * @param event 原始 wheel 事件
   */
  function onWheel(event: WheelEvent): void {
    try {
      // 自己派发的合成事件不再处理
      if (syntheticEvents.has(event)) return;

      const nav = resolveNav(event.target);
      if (!nav) return;

      // 横向增量优先（触控板横扫 / Shift+滚轮）：EP 原生支持，交给它
      if (Math.abs(event.deltaX) >= Math.abs(event.deltaY)) return;

      const delta = event.deltaY;
      // deltaMode 非 0 表示按行/按页滚动，语义不是像素，不做换算
      if (!delta || event.deltaMode !== 0) return;

      const wrap = nav.closest<HTMLElement>(".el-tabs__nav-wrap");
      if (!wrap) return;

      // 已到边界：放行给页面滚动
      if (isAtEdge(wrap, delta)) return;

      // 接管本次滚轮，避免页面同时上下滚动
      event.preventDefault();

      // 派发带 deltaX 的合成事件，由 EP 的滚动逻辑真正执行
      const synthetic = new WheelEvent("wheel", {
        bubbles: true,
        cancelable: true,
        deltaX: delta,
        deltaY: 0,
        deltaMode: 0,
      });
      syntheticEvents.add(synthetic);
      nav.dispatchEvent(synthetic);
    } catch (error) {
      // 单次滚轮增强失败不影响页面，记录后忽略
      console.warn("[tabs] 标签栏滚轮横向滚动失败（已忽略）：", error);
    }
  }

  onMounted(() => {
    // passive: false —— 需要 preventDefault 阻止页面跟着竖滚
    document.addEventListener("wheel", onWheel, { passive: false });
  });

  onBeforeUnmount(() => {
    document.removeEventListener("wheel", onWheel);
  });
}
