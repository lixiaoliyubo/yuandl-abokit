/**
 * 页面级任务注册中心（关闭标签页时统一停止 / 释放资源）。
 * ---------------------------------------------------------------------------
 * 背景：页面被 keep-alive 缓存，切走不会卸载；关闭标签页才真正 unmount。
 * 但「哪些页面还挂着任务」这件事，壳层（App.vue）必须能**主动查询**：
 *   · 关闭前要弹确认，并列出具体任务名；
 *   · 关闭 / 刷新要先显式停止任务，而不是依赖各页面自己在 onBeforeUnmount 里清理
 *     （散落在 60+ 个页面里，漏写一个就是一次资源泄漏）。
 *
 * 因此这里只做三件事：登记、查询、停止。任务的生命周期仍归页面所有。
 *
 * 🔴 用 Pinia 而不是模块级变量：App.vue 与页面组件不在同一个 scope，
 *    只有 store 能在两边共享同一份注册表。
 * 🔴 `reactive(new Map())`：Map 的 get / set / delete 都在追踪范围内，
 *    将来要在标签页上渲染「有任务在跑」的小圆点，不需要改这里的数据结构。
 */
import { defineStore } from "pinia";
import { reactive } from "vue";

/** 一个可被壳层停止的页面级任务。 */
export interface PageTask {
  /** 页面内唯一标识，如 `redis-conn`；同 id 重复注册视为覆盖 */
  id: string;
  /** 任务描述**词条 key**（不存成品文案，确认框里按当前语言 t() 解析） */
  label: string;
  /** 停止 / 释放：连接断开、扫描取消、服务关闭等 */
  stop: () => void | Promise<void>;
}

export const usePageTasksStore = defineStore("pageTasks", () => {
  /** 路由 path → (任务 id → 任务) */
  const registry = reactive(new Map<string, Map<string, PageTask>>());

  /**
   * 登记一个任务，返回注销函数。
   *
   * 🔴 页面应在 `watch(active)` 里成对调用：任务开始 → register，任务结束 → 注销函数。
   *    这样壳层看到的状态始终等于「此刻真的在跑」。
   * @param path 所属页面路由（一般取 `route.path`）
   * @param task 任务定义
   */
  function register(path: string, task: PageTask): () => void {
    let bucket = registry.get(path);
    if (!bucket) {
      bucket = new Map<string, PageTask>();
      registry.set(path, bucket);
    }
    bucket.set(task.id, task);
    return () => {
      const current = registry.get(path);
      if (!current) return;
      current.delete(task.id);
      // 空桶及时移除，避免关闭过的页面在注册表里残留死条目
      if (current.size === 0) registry.delete(path);
    };
  }

  /**
   * 该页当前所有活跃任务（关闭确认框逐条列出）。
   * @param path 页面路由
   */
  function activeTasks(path: string): PageTask[] {
    return [...(registry.get(path)?.values() ?? [])];
  }

  /**
   * 该页是否有活跃任务（关闭前的快速判断、LRU 裁剪时的保护）。
   * @param path 页面路由
   */
  function hasActive(path: string): boolean {
    return (registry.get(path)?.size ?? 0) > 0;
  }

  /**
   * 过滤出有活跃任务的页面（批量关闭时合并成一次确认）。
   * @param paths 待关闭的页面路由
   */
  function pathsWithActive(paths: readonly string[]): string[] {
    return paths.filter((path) => hasActive(path));
  }

  /**
   * 停止某页全部任务。
   *
   * 🔴 先注销再逐个调用：stop 里通常会把 `connected/running` 置 false，
   *    触发页面的 watch 再次注销 —— 先清桶可避免重复停止同一任务。
   * 🔴 单个任务失败不阻断其余：断开一个已经失效的连接不应该让扫描继续跑。
   * @param path 页面路由
   */
  async function stopAll(path: string): Promise<void> {
    const tasks = activeTasks(path);
    registry.delete(path);
    for (const task of tasks) {
      try {
        await task.stop();
      } catch (error) {
        console.warn(`[pageTasks] 停止任务失败：${path} / ${task.id}`, error);
      }
    }
  }

  return { registry, register, activeTasks, hasActive, pathsWithActive, stopAll };
});
