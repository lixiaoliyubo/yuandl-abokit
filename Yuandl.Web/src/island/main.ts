// 【模块】Yuandl.Web/src/island/main.ts
// 【性质】灵动岛独立入口（island.html）—— 轻量挂载，不含 router/pinia/i18n/Element Plus
// 【宿主】由 DynamicIslandWindow 的 WebView2 加载，配合 island.ts 契约收发状态

import { createApp } from 'vue'
import IslandApp from './IslandApp.vue'
import './island.scss'

createApp(IslandApp).mount('#app')
