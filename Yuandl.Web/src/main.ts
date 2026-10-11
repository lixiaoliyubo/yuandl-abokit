import { createApp } from 'vue'
import { createPinia } from 'pinia'
import ElementPlus from 'element-plus'
import zhCn from 'element-plus/es/locale/lang/zh-cn'
import * as ElementPlusIconsVue from '@element-plus/icons-vue'

import 'element-plus/dist/index.css'
import 'element-plus/theme-chalk/dark/css-vars.css'
import '@/styles/index.scss'

import App from '@/App.vue'
import router from '@/router'
import { useThemeStore } from '@/stores/theme'

const app = createApp(App)

// 全量注册 Element Plus 图标。
// 注：原 WPF 端实测只用到 38 种字形，阶段 3 迁移页面时可改为按需注册以进一步瘦身。
for (const [name, component] of Object.entries(ElementPlusIconsVue)) {
  app.component(name, component)
}

app.use(createPinia())
app.use(router)
app.use(ElementPlus, { locale: zhCn })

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

app.mount('#app')
