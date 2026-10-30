/**
 * 页面任务接入助手（配合 `stores/pageTasks`）。
 * ---------------------------------------------------------------------------
 * 页面只需声明「什么状态算有任务 + 怎么停」，登记 / 注销的时机由这里统一处理：
 *
 *   usePageTask({
 *     id: 'redis-conn',
 *     label: 'pages.redis.taskConnected',
 *     active: computed(() => connection.value !== null),
 *     stop: () => disconnect(),
 *   })
 *
 * 约定：
 * · `active` 为真 → 登记；变假 → 注销；组件卸载 → 注销（防注册表残留）。
 * · `label` 存词条 key，确认框展示时才 t()，切语言不会拿到旧文案。
 * · `stop` 必须是**幂等且静默**的：关闭确认里点「停止并关闭」不该再弹成功提示，
 *   用户已经知道自己在关页面了。
 */
import { onScopeDispose, watch, type WatchSource } from "vue";
import { useRoute } from "vue-router";
import { usePageTasksStore, type PageTask } from "@/stores/pageTasks";

/** `usePageTask` 的入参。 */
export interface UsePageTaskOptions {
  /** 页面内唯一标识，如 `redis-conn` */
  id: string;
  /** 任务描述词条 key（如 `pages.mockServer.taskRunning`） */
  label: string;
  /** 判定「任务正在运行」的响应式来源 */
  active: WatchSource<boolean>;
  /** 停止 / 释放动作（幂等、静默） */
  stop: () => void | Promise<void>;
}

/**
 * 把一个页面状态接入任务注册中心。
 *
 * 🔴 必须在 setup 期调用一次（内部依赖 onScopeDispose 做卸载清理）。
 * @param options 任务定义
 */
export function usePageTask(options: UsePageTaskOptions): void {
  const route = useRoute();
  const store = usePageTasksStore();
  // 注册键在 setup 期固定：keep-alive 缓存的实例，其所在路由不会变
  const path = route.path;
  const task: PageTask = { id: options.id, label: options.label, stop: options.stop };

  let unregister: (() => void) | null = null;

  watch(
    options.active,
    (active) => {
      if (active && !unregister) {
        unregister = store.register(path, task);
        return;
      }
      if (!active && unregister) {
        unregister();
        unregister = null;
      }
    },
    { immediate: true },
  );

  onScopeDispose(() => {
    unregister?.();
    unregister = null;
  });
}
