/**
 * ping 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 *    `as const satisfies` 在编译期保证 `en` 与 `zh` 同构。
 */
export default {
    zh: {
      singleTab: "单次 Ping",
      monitorTab: "持续监控",
      speedTab: "网速测试",
      hostLabel: "主机地址：",
      timeoutLabel: "超时(ms)：",
      packetSizeLabel: "包大小：",
      timesLabel: "次数：",
      start: "开始 Ping",
      outputPlaceholder: "Ping 结果将实时显示在这里",
      bridgeUnavailable: "宿主桥接不可用",
      needHost: "请输入主机地址",
      pingFailed: "Ping 失败：{msg}",
    },
    en: {
      singleTab: "Single ping",
      monitorTab: "Continuous monitor",
      speedTab: "Speed test",
      hostLabel: "Host:",
      timeoutLabel: "Timeout (ms):",
      packetSizeLabel: "Packet size:",
      timesLabel: "Count:",
      start: "Start ping",
      outputPlaceholder: "Ping results appear here in real time",
      bridgeUnavailable: "The host bridge is unavailable",
      needHost: "Please enter a host address",
      pingFailed: "Ping failed: {msg}",
    },
}
