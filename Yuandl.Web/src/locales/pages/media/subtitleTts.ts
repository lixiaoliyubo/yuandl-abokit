// 【模块】locales/pages/media/subtitleTts.ts —— 字幕转语音页词条（glob 自动发现）
// 🔴 必须默认导出 `{ zh, en }`（pages/index.ts 按 mod.default 发现），命名导出会被跳过
const subtitleTts = {
  zh: {
    title: "字幕转语音",

    // 参数表单
    sectionSource: "来源",
    labelSrt: "字幕文件",
    btnPickSrt: "选择 SRT",
    srtPlaceholder: "尚未选择字幕文件",
    srtInfo: "共 {count} 句 · 时间轴 {duration}",

    sectionVoice: "音色",
    labelVoice: "音色",
    labelRate: "语速（%）",
    labelVolume: "音量",

    sectionFit: "超长句",
    labelMaxSpeed: "变速上限",
    maxSpeedHint: "朗读超过字幕槽位的句子按此倍率压缩（atempo）",

    sectionOutput: "输出",
    labelFormat: "格式",
    labelOutput: "输出目录",
    btnChangeOutput: "更改目录",
    btnPickOutputTitle: "选择输出目录",

    // 操作
    btnStart: "开始转换",
    btnStop: "停止",
    probing: "正在检测 ffmpeg 环境…",
    loadingVoices: "正在加载音色清单…",

    // 进度
    phaseSynth: "合成 {current}/{total} 句",
    phaseFit: "第 {current}/{total} 句变速",
    phaseEncode: "拼接与编码",
    doneSummary: "完成：{cues} 句（{adjusted} 句变速），音频 {seconds}",

    // 结果
    actionOpen: "播放",
    actionLocate: "打开目录",
    actionMenu: "操作",

    // 提示
    pipelineHint:
      "流程：解析 SRT → Edge TTS 逐句合成 → 实测时长 → 超长句变速 → 按起始时间拼接 → 编码成品；可在「HTML 转视频」里把成品音频合入视频",
    emptySrt: "选择 SRT 字幕文件后开始",

    errors: {
      inputRequired: "请填写字幕文件与音色",
      srtNotFound: "字幕文件不存在",
      outputFolderNotFound: "输出目录不存在",
      noFfmpeg: "未找到 ffmpeg，无法测量时长与编码",
      busy: "已有转换任务在执行，请先等待完成或停止",
      parseFailed: "字幕解析失败：{detail}",
    },
  },
  en: {
    title: "Subtitle to Speech",

    sectionSource: "Source",
    labelSrt: "Subtitle file",
    btnPickSrt: "Pick SRT",
    srtPlaceholder: "No subtitle selected",
    srtInfo: "{count} cues · timeline {duration}",

    sectionVoice: "Voice",
    labelVoice: "Voice",
    labelRate: "Rate (%)",
    labelVolume: "Volume",

    sectionFit: "Oversized cues",
    labelMaxSpeed: "Speed-up cap",
    maxSpeedHint: "Cues longer than their slot are compressed by atempo up to this factor",

    sectionOutput: "Output",
    labelFormat: "Format",
    labelOutput: "Output folder",
    btnChangeOutput: "Change",
    btnPickOutputTitle: "Choose output folder",

    btnStart: "Start",
    btnStop: "Stop",
    probing: "Detecting ffmpeg…",
    loadingVoices: "Loading voices…",

    phaseSynth: "Synthesizing {current}/{total}",
    phaseFit: "Fitting cue {current}/{total}",
    phaseEncode: "Assembling & encoding",
    doneSummary: "Done: {cues} cues ({adjusted} sped up), audio {seconds}",

    actionOpen: "Play",
    actionLocate: "Show in folder",
    actionMenu: "Actions",

    pipelineHint:
      "Parse SRT → synthesize per cue via Edge TTS → measure real duration → speed up oversized cues → place by start time → encode. Mix the result into video via HTML to Video",
    emptySrt: "Pick an SRT file to start",

    errors: {
      inputRequired: "Subtitle file and voice are required",
      srtNotFound: "Subtitle file not found",
      outputFolderNotFound: "Output folder not found",
      noFfmpeg: "ffmpeg not found; duration measuring and encoding unavailable",
      busy: "A conversion is already running; wait or stop it first",
      parseFailed: "Failed to parse subtitle: {detail}",
    },
  },
};

export default subtitleTts;
