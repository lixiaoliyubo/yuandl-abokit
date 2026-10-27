/**
 * textToSpeech 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - `pickFilter*` 是原生文件对话框的过滤器。`|` 是 vue-i18n 的复数分隔符，
 *   所以词条里**不存 `|`**，由页面用 `join('|')` 拼回去。
 * - `sampleText*` 是示例文本（会被朗读），英文态给英文样例。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  basicSettings: "基本设置",
  gender: "性别：",
  female: "女性",
  male: "男性",
  language: "语言：",
  character: "人物：",
  voiceTypePlaceholder: "声音类型",
  volume: "音量：",
  speed: "语速：",
  saveLocation: "保存位置：",
  saveLocationPlaceholder: "留空则只试听",
  select: "选择",
  batch: "批量操作",
  folder: "文件夹：",
  stopRun: "停止执行",
  startRun: "开始执行",
  progress: "执行进度：",
  batchTip:
    "说明：将需处理的本文放在一个文件夹，系统会根据文件夹下的本文转换为语音文件，音频文件名称会根据本文名称命名",
  input: "输入",
  stop: "停止",
  play: "播放",
  paste: "粘贴",
  openFile: "打开文件",
  download: "下载",
  inputPlaceholder: "输入要转换为语音的文本…",
  selectVoiceFirst: "请先选择语言、人物",
  selectBatchDir: "请选择批量处理的文件夹",
  localFallbackWarn:
    "在线语音服务不可用，已改用本机语音「{voice}」朗读。注意：本机语音仅用于试听，不能保存为音频文件。",
  localSpeakFailed: "本机语音朗读失败",
  saved: "保存成功",
  readFileError: "读取文件时出错: {msg}",
  openFileTitle: "打开文本文件",
  saveAudioTitle: "保存音频文件",
  pickSaveDirTitle: "选择保存文件位置",
  pickBatchDirTitle: "批量处理文件夹位置",
  pickFilterText: "文本文件 (*.txt)",
  pickFilterTextPattern: "*.txt",
  pickFilterAll: "所有文件 (*.*)",
  pickFilterAllPattern: "*.*",
  pickFilterAudioAll: "所有音频文件",
  pickFilterAudioAllPattern: "*.mp3;*.wav;*.flac;*.aac;*.ogg",
  pickFilterMp3: "MP3 文件 (*.mp3)",
  pickFilterMp3Pattern: "*.mp3",
  pickFilterWav: "WAV 文件 (*.wav)",
  pickFilterWavPattern: "*.wav",
  pickFilterFlac: "FLAC 文件 (*.flac)",
  pickFilterFlacPattern: "*.flac",
  pickFilterAac: "AAC 文件 (*.aac)",
  pickFilterAacPattern: "*.aac",
  pickFilterOgg: "OGG 文件 (*.ogg)",
  pickFilterOggPattern: "*.ogg",
  sampleText:
    "在一片宁静的森林里，住着一只毛茸茸的小白兔，它浑身雪白，就像冬日里最纯净的雪花，两只长长的耳朵总是竖着，红宝石般的眼睛闪烁着好奇与灵动的光芒。每天，小白兔都会在森林里玩耍，它最爱去森林深处的那片草地，那里有五颜六色的花朵，像一个个小太阳，散发着迷人的香气，吸引着蝴蝶和蜜蜂在花丛中翩翩起舞。小白兔会在草地上欢快地奔跑，和小动物们一起分享快乐。有一天，森林里突然传来一阵可怕的消息：一场凶猛的暴风雨即将来临。小动物们都陷入了恐慌，它们纷纷躲进自己的小窝里，不敢出门。小白兔却没有躲起来，它想起森林边缘住着一位行动不便的兔奶奶。兔奶奶年纪大了，家里的储备可能不够应对这场暴风雨。小白兔决定去帮助兔奶奶。它顶着呼呼作响的大风，艰难地向兔奶奶家走去。豆大的雨点噼里啪啦地砸下来，打在小白兔身上，疼得它直哆嗦。但小白兔没有退缩，它努力睁大眼睛，在雨中辨认着道路。终于，小白兔来到了兔奶奶家。它帮兔奶奶把窗户关好，用木板挡住门口，防止雨水灌进去。然后，小白兔又拿出自己带来的食物，和兔奶奶一起分享。暴风雨过去了，阳光重新洒在森林里。小动物们都走出家门，看到小白兔帮助了兔奶奶，大家都对它竖起了大拇指。从那以后，小白兔成了森林里的小英雄，它的勇敢和善良被大家铭记，也激励着森林里的每一个小动物，在别人需要帮助的时候，勇敢地伸出援手。",
  sampleTextEn:
    "In a quiet forest there lived a little white rabbit, all fluffy and snow-white, as pure as the first snow of winter, with two long ears always standing up and ruby-red eyes sparkling with curiosity. Every day the rabbit played in the woods, and its favourite spot was the meadow deep in the forest, where flowers in every colour stood like little suns, spreading a wonderful scent that drew butterflies and bees to dance among the petals. The rabbit would race happily across the grass and share its joy with the other animals. One day terrible news reached the forest: a violent storm was coming. The animals panicked and hid in their burrows, afraid to go out. But the little rabbit did not hide. It remembered Grandmother Rabbit, who lived at the edge of the forest and could not move around easily. She was old now, and her pantry might not hold enough for the storm. So the rabbit decided to help her. It walked through the howling wind towards her house, raindrops as big as beans pounding down and making it shiver. It did not give up, keeping its eyes open to find the path through the rain. At last it reached Grandmother Rabbit's home, closed the windows, and blocked the doorway with planks so no water would get in. Then it shared the food it had brought with her. When the storm passed, sunlight poured back into the forest. All the animals came out of their homes, saw what the little rabbit had done, and gave it a thumbs-up. From that day on the rabbit became the hero of the forest, and its courage and kindness were never forgotten.",
  /** 批量进度（宿主只回 progressKey + 参数） */
  batchProgress: {
    processing: "正在处理：({current}/{total})",
    itemFailed: "处理 {file} 发生错误",
    done: "全部处理完成，完成 {count} 个",
    canceled: "已取消",
  },
  errors: {
    inputRequired: "请输入要转换的文本，并选择语言和人物",
    saveLocationRequired: "请先选择保存位置",
    batchInputRequired: "请先选择批量文件夹，并选择语言和人物",
    canceled: "语音合成已取消",
    http401: "语音服务拒绝访问（HTTP 401：客户端令牌已失效）。请更新程序版本。",
    http403:
      "语音服务拒绝访问（HTTP 403：来源校验未通过）。该服务会按 User-Agent 的浏览器大版本校验，请更新程序版本；若刚更新仍报此错，说明微软再次调整了校验规则。",
    http429: "语音服务限流（HTTP 429），请稍后再试。",
    httpStatus: "语音服务返回 HTTP {code}。",
    noAudio: "语音合成未返回音频数据（服务端未返回任何音频帧）。",
    failed: "语音合成失败：{detail}",
  },
} as const;

const en: PageMessages<typeof zh> = {
  basicSettings: "Basic settings",
  gender: "Gender: ",
  female: "Female",
  male: "Male",
  language: "Language: ",
  character: "Voice: ",
  voiceTypePlaceholder: "Voice type",
  volume: "Volume: ",
  speed: "Rate: ",
  saveLocation: "Save to: ",
  saveLocationPlaceholder: "Leave empty to only preview",
  select: "Browse",
  batch: "Batch",
  folder: "Folder: ",
  stopRun: "Stop",
  startRun: "Start",
  progress: "Progress: ",
  batchTip:
    "Put the text files to process into one folder — the system converts each file to an audio clip named after the source file.",
  input: "Input",
  stop: "Stop",
  play: "Play",
  paste: "Paste",
  openFile: "Open file",
  download: "Download",
  inputPlaceholder: "Enter the text to convert to speech…",
  selectVoiceFirst: "Please pick a language and a voice first",
  selectBatchDir: "Please pick a folder for the batch job",
  localFallbackWarn:
    "The online speech service is unavailable, so the local system voice “{voice}” is used instead. Note: the local voice is for preview only and cannot be saved as an audio file.",
  localSpeakFailed: "Local speech playback failed",
  saved: "Saved",
  readFileError: "Failed to read the file: {msg}",
  openFileTitle: "Open text file",
  saveAudioTitle: "Save audio file",
  pickSaveDirTitle: "Choose where to save the file",
  pickBatchDirTitle: "Choose the batch folder",
  pickFilterText: "Text files (*.txt)",
  pickFilterTextPattern: "*.txt",
  pickFilterAll: "All files (*.*)",
  pickFilterAllPattern: "*.*",
  pickFilterAudioAll: "All audio files",
  pickFilterAudioAllPattern: "*.mp3;*.wav;*.flac;*.aac;*.ogg",
  pickFilterMp3: "MP3 files (*.mp3)",
  pickFilterMp3Pattern: "*.mp3",
  pickFilterWav: "WAV files (*.wav)",
  pickFilterWavPattern: "*.wav",
  pickFilterFlac: "FLAC files (*.flac)",
  pickFilterFlacPattern: "*.flac",
  pickFilterAac: "AAC files (*.aac)",
  pickFilterAacPattern: "*.aac",
  pickFilterOgg: "OGG files (*.ogg)",
  pickFilterOggPattern: "*.ogg",
  sampleText:
    "In a quiet forest there lived a little white rabbit, all fluffy and snow-white, as pure as the first snow of winter, with two long ears always standing up and ruby-red eyes sparkling with curiosity. Every day the rabbit played in the woods, and its favourite spot was the meadow deep in the forest, where flowers in every colour stood like little suns, spreading a wonderful scent that drew butterflies and bees to dance among the petals. The rabbit would race happily across the grass and share its joy with the other animals. One day terrible news reached the forest: a violent storm was coming. The animals panicked and hid in their burrows, afraid to go out. But the little rabbit did not hide. It remembered Grandmother Rabbit, who lived at the edge of the forest and could not move around easily. She was old now, and her pantry might not hold enough for the storm. So the rabbit decided to help her. It walked through the howling wind towards her house, raindrops as big as beans pounding down and making it shiver. It did not give up, keeping its eyes open to find the path through the rain. At last it reached Grandmother Rabbit's home, closed the windows, and blocked the doorway with planks so no water would get in. Then it shared the food it had brought with her. When the storm passed, sunlight poured back into the forest. All the animals came out of their homes, saw what the little rabbit had done, and gave it a thumbs-up. From that day on the rabbit became the hero of the forest, and its courage and kindness were never forgotten.",
  sampleTextEn:
    "In a quiet forest there lived a little white rabbit, all fluffy and snow-white, as pure as the first snow of winter, with two long ears always standing up and ruby-red eyes sparkling with curiosity. Every day the rabbit played in the woods, and its favourite spot was the meadow deep in the forest, where flowers in every colour stood like little suns, spreading a wonderful scent that drew butterflies and bees to dance among the petals. The rabbit would race happily across the grass and share its joy with the other animals. One day terrible news reached the forest: a violent storm was coming. The animals panicked and hid in their burrows, afraid to go out. But the little rabbit did not hide. It remembered Grandmother Rabbit, who lived at the edge of the forest and could not move around easily. She was old now, and her pantry might not hold enough for the storm. So the rabbit decided to help her. It walked through the howling wind towards her house, raindrops as big as beans pounding down and making it shiver. It did not give up, keeping its eyes open to find the path through the rain. At last it reached Grandmother Rabbit's home, closed the windows, and blocked the doorway with planks so no water would get in. Then it shared the food it had brought with her. When the storm passed, sunlight poured back into the forest. All the animals came out of their homes, saw what the little rabbit had done, and gave it a thumbs-up. From that day on the rabbit became the hero of the forest, and its courage and kindness were never forgotten.",
  /** 批量进度（宿主只回 progressKey + 参数） */
  batchProgress: {
    processing: "Processing ({current}/{total})",
    itemFailed: "An error occurred while processing {file}",
    done: "All done — {count} file(s) processed",
    canceled: "Canceled",
  },
  errors: {
    inputRequired: "Enter the text to convert and select a language and voice",
    saveLocationRequired: "Choose a save location first",
    batchInputRequired:
      "Choose a batch folder and select a language and voice first",
    canceled: "Speech synthesis was canceled",
    http401:
      "The speech service denied access (HTTP 401: the client token has expired). Update the application.",
    http403:
      "The speech service denied access (HTTP 403: origin validation failed). The service validates the browser major version in the User-Agent; update the application. If it still fails right after updating, Microsoft has changed the validation rules again.",
    http429: "The speech service is rate limiting (HTTP 429). Try again later.",
    httpStatus: "The speech service returned HTTP {code}.",
    noAudio:
      "Speech synthesis returned no audio data (the server sent no audio frames).",
    failed: "Speech synthesis failed: {detail}",
  },
};

export default { zh, en };

