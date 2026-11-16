import { createApp, nextTick } from 'vue'
import { ElLoadingDirective } from 'element-plus'
import * as ElementPlusIconsVue from '@element-plus/icons-vue'

import 'element-plus/dist/index.css'
import 'element-plus/theme-chalk/dark/css-vars.css'
import '@/styles/index.scss'

import App from '@/App.vue'
import router from '@/router'
import { hostApi, isDomainAvailable } from '@/api/host'
import { useThemeStore } from '@/stores/theme'
import { vDropLoad } from '@/directives/dropLoad'
import { installButtonRipple } from '@/utils/buttonRipple'
import { installTextareaFocusRing } from '@/utils/textareaFocusRing'
import { installDesktopShell } from '@/composables/desktopShell'
import i18n from '@/locales'

const app = createApp(App)

// 桌面化行为：禁浏览器缩放 / 拦拖入导航 / 接管右键菜单 / 外壳上的 Ctrl+A。
// 🔴 必须在挂载前装配 —— 它要在 CodeMirror、Element Plus 各自的事件处理之前
//    抢到 capture 阶段的滚轮与按键。
installDesktopShell()

// 按钮点击涟漪（WPF Ripple 语义：点击点起、1.2s ease-in 生长、松开后淡出）。
// 全局 document 级监听，组件侧零改动；样式见 _fluent.scss `.yd-ripple`。
installButtonRipple()

// textarea 焦点描边环：聚焦时沿边框匀速描满一圈，未满松开回弹清空。
// 全局 focusin 委托，首次聚焦时注入 SVG 环；样式见 _fluent.scss `.ydl-textarea-ring`。
installTextareaFocusRing()

// 「拖入文件载入」通用指令（文本工具页根容器上一行接入）
app.directive('drop-load', vDropLoad)

// 全量注册 Element Plus 图标。
for (const [name, component] of Object.entries(ElementPlusIconsVue)) {
  app.component(name, component)
}

app.use(createPinia())
app.use(router)
app.use(i18n)
// Element Plus 组件不再全量注册（unplugin-vue-components 按需注入 import，
// 见 vite.config.ts）；EP 内置文案由 App.vue 的 el-config-provider 随语言切换。
// 🔴 指令不会被 unplugin 解析（它只处理模板里的组件标签），v-loading 仍需在此
//    手工注册 —— 这是全项目唯一保留的 EP 全局装配。
app.directive('loading', ElLoadingDirective)

// 主题初始化。
//
// 🔴 首帧主题已由 index.html 的内联脚本在样式解析之前设好（防 FOUC），
//    此处只做**幂等重放**：把 localStorage 里的值同步到 store，并保证
//    「store 状态」与「DOM 属性」一致（内联脚本已设过 DOM，这里补 store）。
//
//    这行替换了原先写死的 `document.documentElement.classList.add('dark')`——
//    职责完全相同（都是「主题初始化」），只是取值来源由常量变为持久化值。
//    改的是实现，不是行为：默认值仍是 dark，未设置过的用户观感完全不变。
const themeStore = useThemeStore()
themeStore.setTheme(themeStore.theme)

// 全局渲染异常兜底
// 所有页面都是懒加载：任一页面组件在 setup / 渲染阶段抛出，异常会冒到渲染树
// 顶层，整个 <router-view> 被卸载 —— 表现为「打开某个页面后整页空白，连菜单
// 点别处也打不开」。这里把异常转成一条 DOM 事件，由 App.vue 在内容区渲染
// 可重试的兜底页（侧栏与页头保持可用）。
//
// 🔴 用事件而不是直接改 store：App.vue 是根组件，不能在 main.ts 里反向 import
//    它的内部状态，否则形成 main → App → main 的循环依赖。
app.config.errorHandler = (error, _instance, info) => {
  console.error(`[全局] 渲染异常（${info}）：`, error)
  window.dispatchEvent(new CustomEvent('yd:route-error', { detail: error }))
}

// 未被 catch 的 Promise 拒绝。
//
// 🔴 为什么还要 `preventDefault()`：WebView2 的 host object 代理在宿主方法
//    返回失败时，拒绝值是一个**非 Error 的普通对象**（控制台表现为
//    `Uncaught (in promise) #<Object>` 或 `Object`）。这类拒绝绝大多数来自
//    「宿主域暂未就绪时的一次探测调用」，业务代码已在各自的 catch 里降级；
//    漏网的那些再打印一次只会把控制台刷满，反而盖住真正的错误。
//    这里统一转成带上下文的 warn 并吞掉默认上报 —— 仍然留痕，但不再以
//    「未捕获」的红色错误形态干扰排查。
window.addEventListener('unhandledrejection', (event) => {
  const reason = event.reason as unknown

  // WebView2 代理抛出的宿主侧错误对象：不是 Error 实例，带 code/message 字段
  const isHostObject =
    typeof reason === 'object' && reason !== null && !(reason instanceof Error)

  if (isHostObject) {
    console.warn('[全局] 宿主调用未及处理（已降级）：', reason)
    event.preventDefault()
    return
  }

  console.error('[全局] 未处理的 Promise 拒绝：', reason)
})

app.mount('#app')

// 首屏揭幕信号（宿主收到即显示主窗口、关闭启动加载动画，见 ShellBridge.SetFrontendReady）。
//
// 🔴 「页面加载完成」的定义 = **路由首屏组件渲染完成**，而不是 Vue 根组件挂载、
//    更不是业务数据就绪：根组件挂载时懒加载的首屏 chunk 可能还在下载，
//    那时揭幕用户看到的是「侧栏 + 空白内容区」；connectHost / 设置读取等都是
//    挂载后的异步任务，与揭幕无关 —— 页面画出来了就该显示主窗口。
//
// 🔴 信号只能走**微任务**（nextTick）：主窗口在启动期间停在屏幕外，Chromium 判定
//    窗口被遮挡 → 宏任务定时器被节流到秒级、rAF 直接停发（实测两者都让信号迟到
//    1.3s+，被宿主 800ms 兜底抢先）。nextTick 不受节流，且保证首屏组件已渲染进
//    DOM；揭幕把窗口挪回屏幕会立即解除遮挡、恢复正常合成，此时上屏只差 1~2 帧。
void router.isReady().then(() => {
  nextTick().then(() => {
    if (!isDomainAvailable('shell')) return
    void hostApi.shell.setFrontendReady().catch(() => {})
  })
})
