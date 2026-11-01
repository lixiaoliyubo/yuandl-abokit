/**
 * MIME 类型字典（扩展名 → MIME 类型 + 中文/英文描述，约 623 条）。
 *
 * 🔴 每条记录带 `desc`（中文）与 `descEn`（英文）两份描述，视图按当前语言二选一。
 */

export interface MimeTypeItem {
  /** 扩展名（带前导点，大小写按原始词表保留，如 `.AAC`） */
  ext: string
  /** 对应的 MIME 类型串，如 `image/png` */
  mime: string
  /** 中文描述 */
  desc: string
  /** 英文描述（英文态显示；与 desc 一一对应） */
  descEn: string
}

export const MIME_TYPES: MimeTypeItem[] = [
  { ext: ".323", mime: "text/h323", desc: "H.323多媒体通信协议文件", descEn: "H.323 protocol file" },
  { ext: ".3g2", mime: "video/3gpp2", desc: "第三代合作伙伴项目视频文件", descEn: "3GPP video file" },
  { ext: ".3gp", mime: "video/3gpp", desc: "第三代合作伙伴项目视频文件", descEn: "3GPP video file" },
  { ext: ".3gp2", mime: "video/3gpp2", desc: "第三代合作伙伴项目视频文件", descEn: "3GPP video file" },
  { ext: ".3gpp", mime: "video/3gpp", desc: "第三代合作伙伴项目视频文件", descEn: "3GPP video file" },
  { ext: ".7z", mime: "application/x-7z-compressed", desc: "7-Zip压缩文件", descEn: "7-Zip archive" },
  { ext: ".aa", mime: "audio/audible", desc: "Audible有声书文件", descEn: "Audible audiobook" },
  { ext: ".AAC", mime: "audio/aac", desc: "高级音频编码文件", descEn: "Advanced Audio Coding file" },
  { ext: ".aaf", mime: "application/octet-stream", desc: "高级制作格式文件", descEn: "Advanced Production Format" },
  { ext: ".aax", mime: "audio/vnd.audible.aax", desc: "Audible有声书文件", descEn: "Audible audiobook" },
  { ext: ".ac3", mime: "audio/ac3", desc: "AC3音频文件", descEn: "AC3 audio file" },
  { ext: ".aca", mime: "application/octet-stream", desc: "Microsoft Access加载项", descEn: "Access add-in" },
  { ext: ".accda", mime: "application/msaccess.addin", desc: "Microsoft Access加载项", descEn: "Access add-in" },
  { ext: ".accdb", mime: "application/msaccess", desc: "Microsoft Access数据库", descEn: "Access database" },
  { ext: ".accdc", mime: "application/msaccess.cab", desc: "Microsoft Access CAB文件", descEn: "Access CAB" },
  { ext: ".accde", mime: "application/msaccess", desc: "Microsoft Access执行文件", descEn: "Access executable" },
  { ext: ".accdr", mime: "application/msaccess.runtime", desc: "Microsoft Access运行时文件", descEn: "Access runtime" },
  { ext: ".accdt", mime: "application/msaccess", desc: "Microsoft Access数据库模板", descEn: "Access DB template" },
  { ext: ".accdw", mime: "application/msaccess.webapplication", desc: "Microsoft Access Web应用程序", descEn: "Access web app" },
  { ext: ".accft", mime: "application/msaccess.ftemplate", desc: "Microsoft Access文件模板", descEn: "Access file template" },
  { ext: ".acx", mime: "application/internet-property-stream", desc: "Internet属性流文件", descEn: "Internet property stream" },
  { ext: ".AddIn", mime: "text/xml", desc: "加载项文件", descEn: "add-in file" },
  { ext: ".ade", mime: "application/msaccess", desc: "Microsoft Access项目扩展", descEn: "Access project extension" },
  { ext: ".adobebridge", mime: "application/x-bridge-url", desc: "Adobe Bridge URL文件", descEn: "Adobe Bridge URL file" },
  { ext: ".adp", mime: "application/msaccess", desc: "Microsoft Access项目", descEn: "Access project" },
  { ext: ".ADT", mime: "audio/vnd.dlna.adts", desc: "DLNA ADTS音频文件", descEn: "DLNA ADTS audio file" },
  { ext: ".ADTS", mime: "audio/aac", desc: "AAC音频数据传输流", descEn: "AAC Audio Data Transport Stream" },
  { ext: ".afm", mime: "application/octet-stream", desc: "Adobe字体度量文件", descEn: "Adobe font metrics file" },
  { ext: ".ai", mime: "application/postscript", desc: "Adobe Illustrator文件", descEn: "Adobe Illustrator file" },
  { ext: ".aif", mime: "audio/aiff", desc: "音频交换文件格式", descEn: "Audio Interchange File Format" },
  { ext: ".aifc", mime: "audio/aiff", desc: "音频交换文件格式", descEn: "Audio Interchange File Format" },
  { ext: ".aiff", mime: "audio/aiff", desc: "音频交换文件格式", descEn: "Audio Interchange File Format" },
  { ext: ".air", mime: "application/vnd.adobe.air-application-installer-package+zip", desc: "Adobe AIR应用程序", descEn: "Adobe AIR application" },
  { ext: ".amc", mime: "application/mpeg", desc: "MPEG文件", descEn: "MPEG file" },
  { ext: ".anx", mime: "application/annodex", desc: "Annodex多媒体文件", descEn: "Annodex multimedia file" },
  { ext: ".apk", mime: "application/vnd.android.package-archive", desc: "Android应用包", descEn: "Android app package" },
  { ext: ".apng", mime: "image/apng", desc: "动画PNG文件", descEn: "Animated PNG" },
  { ext: ".application", mime: "application/x-ms-application", desc: "ClickOnce应用程序", descEn: "ClickOnce application" },
  { ext: ".art", mime: "image/x-jg", desc: "ART图像文件", descEn: "ART image file" },
  { ext: ".asa", mime: "application/xml", desc: "ASP应用程序文件", descEn: "ASP application file" },
  { ext: ".asax", mime: "application/xml", desc: "ASP.NET应用程序文件", descEn: "ASP.NET application file" },
  { ext: ".ascx", mime: "application/xml", desc: "ASP.NET用户控件", descEn: "ASP.NET user control" },
  { ext: ".asd", mime: "application/octet-stream", desc: "自动恢复文件", descEn: "auto-recovery file" },
  { ext: ".asf", mime: "video/x-ms-asf", desc: "高级系统格式视频文件", descEn: "Advanced Systems Format video" },
  { ext: ".ashx", mime: "application/xml", desc: "ASP.NET处理程序", descEn: "ASP.NET handler" },
  { ext: ".asi", mime: "application/octet-stream", desc: "系统输入文件", descEn: "system input file" },
  { ext: ".asm", mime: "text/plain", desc: "汇编语言源代码文件", descEn: "Assembly source" },
  { ext: ".asmx", mime: "application/xml", desc: "ASP.NET Web服务", descEn: "ASP.NET web service" },
  { ext: ".aspx", mime: "application/xml", desc: "ASP.NET网页", descEn: "ASP.NET web page" },
  { ext: ".asr", mime: "video/x-ms-asf", desc: "高级系统格式视频文件", descEn: "Advanced Systems Format video" },
  { ext: ".asx", mime: "video/x-ms-asf", desc: "高级系统格式视频文件", descEn: "Advanced Systems Format video" },
  { ext: ".atom", mime: "application/atom+xml", desc: "Atom订阅源文件", descEn: "Atom feed file" },
  { ext: ".au", mime: "audio/basic", desc: "AU音频文件", descEn: "AU audio file" },
  { ext: ".avci", mime: "image/avci", desc: "AVCI图像文件", descEn: "AVCI image file" },
  { ext: ".avcs", mime: "image/avcs", desc: "AVCS图像文件", descEn: "AVCS image file" },
  { ext: ".avi", mime: "video/x-msvideo", desc: "音频视频交错文件", descEn: "Audio Video Interleaved" },
  { ext: ".avif", mime: "image/avif", desc: "AVIF图像文件", descEn: "AVIF image file" },
  { ext: ".avifs", mime: "image/avif-sequence", desc: "AVIF序列图像文件", descEn: "AVIF image sequence" },
  { ext: ".axa", mime: "audio/annodex", desc: "Annodex音频文件", descEn: "Annodex audio file" },
  { ext: ".axs", mime: "application/olescript", desc: "OLE脚本文件", descEn: "OLE script file" },
  { ext: ".axv", mime: "video/annodex", desc: "Annodex视频文件", descEn: "Annodex video file" },
  { ext: ".bas", mime: "text/plain", desc: "Visual Basic源代码文件", descEn: "VB source" },
  { ext: ".bcpio", mime: "application/x-bcpio", desc: "BCPIO归档文件", descEn: "BCPIO archive" },
  { ext: ".bin", mime: "application/octet-stream", desc: "二进制文件", descEn: "binary file" },
  { ext: ".bmp", mime: "image/bmp", desc: "位图图像文件", descEn: "bitmap image" },
  { ext: ".c", mime: "text/plain", desc: "C/C++源代码文件", descEn: "C/C++ source" },
  { ext: ".cab", mime: "application/octet-stream", desc: "Cabinet压缩文件", descEn: "Cabinet archive" },
  { ext: ".caf", mime: "audio/x-caf", desc: "Core音频格式文件", descEn: "Core Audio Format" },
  { ext: ".calx", mime: "application/vnd.ms-office.calx", desc: "Microsoft Office Excel加载项", descEn: "Microsoft Office Excel add-in" },
  { ext: ".cat", mime: "application/vnd.ms-pki.seccat", desc: "安全目录文件", descEn: "secure directory file" },
  { ext: ".cc", mime: "text/plain", desc: "C/C++源代码文件", descEn: "C/C++ source" },
  { ext: ".cd", mime: "text/plain", desc: "Visual Basic类模块", descEn: "VB class module" },
  { ext: ".cdda", mime: "audio/aiff", desc: "音频交换文件格式", descEn: "Audio Interchange File Format" },
  { ext: ".cdf", mime: "application/x-cdf", desc: "频道定义格式文件", descEn: "Channel Definition Format" },
  { ext: ".cer", mime: "application/x-x509-ca-cert", desc: "数字证书文件", descEn: "Digital certificate" },
  { ext: ".cfg", mime: "text/plain", desc: "配置文件", descEn: "Config file" },
  { ext: ".chm", mime: "application/octet-stream", desc: "编译的HTML帮助文件", descEn: "Compiled HTML Help" },
  { ext: ".class", mime: "application/x-java-applet", desc: "Java类文件", descEn: "Java class file" },
  { ext: ".clp", mime: "application/x-msclip", desc: "剪贴板文件", descEn: "clipboard file" },
  { ext: ".cmd", mime: "text/plain", desc: "批处理脚本文件", descEn: "batch script file" },
  { ext: ".cmx", mime: "image/x-cmx", desc: "Corel交换图像文件", descEn: "Corel Exchange image" },
  { ext: ".cnf", mime: "text/plain", desc: "配置文件", descEn: "Config file" },
  { ext: ".cod", mime: "image/cis-cod", desc: "CIS编码文件", descEn: "CIS encoded file" },
  { ext: ".config", mime: "application/xml", desc: "配置文件", descEn: "Config file" },
  { ext: ".contact", mime: "text/x-ms-contact", desc: "Windows联系人文件", descEn: "Windows contacts file" },
  { ext: ".coverage", mime: "application/xml", desc: "代码覆盖率文件", descEn: "code coverage file" },
  { ext: ".cpio", mime: "application/x-cpio", desc: "CPIO归档文件", descEn: "CPIO archive" },
  { ext: ".cpp", mime: "text/plain", desc: "C/C++源代码文件", descEn: "C/C++ source" },
  { ext: ".crd", mime: "application/x-mscardfile", desc: "Windows卡片文件", descEn: "Windows Card file" },
  { ext: ".crl", mime: "application/pkix-crl", desc: "证书吊销列表", descEn: "Certificate Revocation List" },
  { ext: ".crt", mime: "application/x-x509-ca-cert", desc: "数字证书文件", descEn: "Digital certificate" },
  { ext: ".cs", mime: "text/plain", desc: "C#源代码文件", descEn: "C# source file" },
  { ext: ".csdproj", mime: "text/plain", desc: "C#项目文件", descEn: "C# project" },
  { ext: ".csh", mime: "application/x-csh", desc: "C Shell脚本", descEn: "C Shell script" },
  { ext: ".csproj", mime: "text/plain", desc: "C#项目文件", descEn: "C# project" },
  { ext: ".css", mime: "text/css", desc: "层叠样式表文件", descEn: "CSS file" },
  { ext: ".csv", mime: "text/csv", desc: "逗号分隔值文件", descEn: "Comma-Separated Values file" },
  { ext: ".cur", mime: "application/octet-stream", desc: "光标文件", descEn: "cursor file" },
  { ext: ".czx", mime: "application/x-czx", desc: "CZX文件", descEn: "CZX file" },
  { ext: ".cxx", mime: "text/plain", desc: "C/C++源代码文件", descEn: "C/C++ source" },
  { ext: ".dat", mime: "application/octet-stream", desc: "数据文件", descEn: "data file" },
  { ext: ".datasource", mime: "application/xml", desc: "数据源文件", descEn: "data source file" },
  { ext: ".dbproj", mime: "text/plain", desc: "数据库项目文件", descEn: "database project file" },
  { ext: ".dcr", mime: "application/x-director", desc: "Shockwave Director文件", descEn: "Shockwave Director file" },
  { ext: ".def", mime: "text/plain", desc: "模块定义文件", descEn: "module definition file" },
  { ext: ".deploy", mime: "application/octet-stream", desc: "ClickOnce部署清单", descEn: "ClickOnce deployment manifest" },
  { ext: ".der", mime: "application/x-x509-ca-cert", desc: "数字证书文件", descEn: "Digital certificate" },
  { ext: ".dgml", mime: "application/xml", desc: "有向图标记语言文件", descEn: "Directed Graph Markup Language" },
  { ext: ".dib", mime: "image/bmp", desc: "设备无关位图文件", descEn: "device-independent bitmap" },
  { ext: ".dif", mime: "video/x-dv", desc: "数字视频文件", descEn: "Digital video" },
  { ext: ".dir", mime: "application/x-director", desc: "Shockwave Director文件", descEn: "Shockwave Director file" },
  { ext: ".disco", mime: "text/xml", desc: "Web服务发现文件", descEn: "Web Services Discovery" },
  { ext: ".divx", mime: "video/divx", desc: "DivX视频文件", descEn: "DivX video file" },
  { ext: ".dll", mime: "application/x-msdownload", desc: "动态链接库文件", descEn: "Dynamic-Link Library" },
  { ext: ".dll.config", mime: "text/xml", desc: "DLL配置文件", descEn: "DLL config file" },
  { ext: ".dlm", mime: "text/dlm", desc: "下载管理器文件", descEn: "download manager file" },
  { ext: ".doc", mime: "application/msword", desc: "Microsoft Word文档", descEn: "Word document" },
  { ext: ".docm", mime: "application/vnd.ms-word.document.macroEnabled.12", desc: "启用宏的Microsoft Word文档", descEn: "macro-enabled Microsoft Word document" },
  { ext: ".docx", mime: "application/vnd.openxmlformats-officedocument.wordprocessingml.document", desc: "Microsoft Word文档", descEn: "Word document" },
  { ext: ".dot", mime: "application/msword", desc: "Microsoft Word模板", descEn: "Word template" },
  { ext: ".dotm", mime: "application/vnd.ms-word.template.macroEnabled.12", desc: "启用宏的Microsoft Word模板", descEn: "macro-enabled Microsoft Word template" },
  { ext: ".dotx", mime: "application/vnd.openxmlformats-officedocument.wordprocessingml.template", desc: "Microsoft Word模板", descEn: "Word template" },
  { ext: ".dsp", mime: "application/octet-stream", desc: "Visual Studio项目文件", descEn: "Visual Studio project file" },
  { ext: ".dsw", mime: "text/plain", desc: "Visual Studio工作区文件", descEn: "Visual Studio workspace file" },
  { ext: ".dtd", mime: "text/xml", desc: "文档类型定义文件", descEn: "Document Type Definition" },
  { ext: ".dtsConfig", mime: "text/xml", desc: "SSIS配置文件", descEn: "SSIS config file" },
  { ext: ".dv", mime: "video/x-dv", desc: "数字视频文件", descEn: "Digital video" },
  { ext: ".dvi", mime: "application/x-dvi", desc: "设备无关文件", descEn: "device-independent file" },
  { ext: ".dwf", mime: "drawing/x-dwf", desc: "设计Web格式文件", descEn: "Design Web Format" },
  { ext: ".dwg", mime: "application/acad", desc: "AutoCAD绘图文件", descEn: "AutoCAD drawing" },
  { ext: ".dwp", mime: "application/octet-stream", desc: "设计Web部件文件", descEn: "Design Web part" },
  { ext: ".dxf", mime: "application/x-dxf", desc: "AutoCAD交换文件", descEn: "AutoCAD exchange file" },
  { ext: ".dxr", mime: "application/x-director", desc: "Shockwave Director文件", descEn: "Shockwave Director file" },
  { ext: ".eml", mime: "message/rfc822", desc: "电子邮件消息", descEn: "email message" },
  { ext: ".emf", mime: "image/emf", desc: "增强型图元文件", descEn: "Enhanced Metafile" },
  { ext: ".emz", mime: "application/octet-stream", desc: "压缩增强型图元文件", descEn: "compressed Enhanced Metafile" },
  { ext: ".eot", mime: "application/vnd.ms-fontobject", desc: "嵌入式OpenType字体文件", descEn: "Embedded OpenType font" },
  { ext: ".eps", mime: "application/postscript", desc: "封装PostScript文件", descEn: "Encapsulated PostScript" },
  { ext: ".es", mime: "application/ecmascript", desc: "ECMAScript文件", descEn: "ECMAScript file" },
  { ext: ".etl", mime: "application/etl", desc: "事件跟踪日志文件", descEn: "Event Trace Log" },
  { ext: ".etx", mime: "text/x-setext", desc: "设置文本文件", descEn: "settings text" },
  { ext: ".evy", mime: "application/envoy", desc: "Envoy文件", descEn: "Envoy file" },
  { ext: ".exe", mime: "application/vnd.microsoft.portable-executable", desc: "可执行文件", descEn: "executable" },
  { ext: ".exe.config", mime: "text/xml", desc: "可执行文件配置", descEn: "executable config" },
  { ext: ".f4v", mime: "video/mp4", desc: "Flash MP4视频文件", descEn: "Flash MP4 video file" },
  { ext: ".fdf", mime: "application/vnd.fdf", desc: "表单数据格式文件", descEn: "Form Data Format" },
  { ext: ".fif", mime: "application/fractals", desc: "分形图像格式文件", descEn: "Fractal Image Format" },
  { ext: ".filters", mime: "application/xml", desc: "筛选器文件", descEn: "filter file" },
  { ext: ".fla", mime: "application/octet-stream", desc: "Flash源文件", descEn: "Flash source" },
  { ext: ".flac", mime: "audio/flac", desc: "无损音频编解码器文件", descEn: "lossless audio codec" },
  { ext: ".flr", mime: "x-world/x-vrml", desc: "虚拟现实建模语言文件", descEn: "VRML file" },
  { ext: ".flv", mime: "video/x-flv", desc: "Flash视频文件", descEn: "Flash video file" },
  { ext: ".fsscript", mime: "application/fsharp-script", desc: "F#脚本文件", descEn: "F# script" },
  { ext: ".fsx", mime: "application/fsharp-script", desc: "F#脚本文件", descEn: "F# script" },
  { ext: ".generictest", mime: "application/xml", desc: "通用测试文件", descEn: "general test file" },
  { ext: ".geojson", mime: "application/geo+json", desc: "地理JSON文件", descEn: "GeoJSON" },
  { ext: ".gif", mime: "image/gif", desc: "图形交换格式文件", descEn: "Graphics Interchange Format" },
  { ext: ".gpx", mime: "application/gpx+xml", desc: "GPS交换格式文件", descEn: "GPS Exchange Format" },
  { ext: ".group", mime: "text/x-ms-group", desc: "Windows组文件", descEn: "Windows group file" },
  { ext: ".gsm", mime: "audio/x-gsm", desc: "GSM音频文件", descEn: "GSM audio file" },
  { ext: ".gtar", mime: "application/x-gtar", desc: "GNU tar归档文件", descEn: "GNU tar archive" },
  { ext: ".gz", mime: "application/x-gzip", desc: "GNU压缩文件", descEn: "GNU archive" },
  { ext: ".h", mime: "text/plain", desc: "C/C++源代码文件", descEn: "C/C++ source" },
  { ext: ".hdf", mime: "application/x-hdf", desc: "分层数据格式文件", descEn: "Hierarchical Data Format" },
  { ext: ".hdml", mime: "text/x-hdml", desc: "手持设备标记语言文件", descEn: "Handheld Device Markup Language" },
  { ext: ".heic", mime: "image/heic", desc: "高效图像容器文件", descEn: "HEIF image" },
  { ext: ".heics", mime: "image/heic-sequence", desc: "高效图像容器序列文件", descEn: "HEIF sequence" },
  { ext: ".heif", mime: "image/heif", desc: "高效图像容器文件", descEn: "HEIF image" },
  { ext: ".heifs", mime: "image/heif-sequence", desc: "高效图像容器序列文件", descEn: "HEIF sequence" },
  { ext: ".hhc", mime: "application/x-oleobject", desc: "HTML帮助目录文件", descEn: "HTML help contents file" },
  { ext: ".hhk", mime: "application/octet-stream", desc: "HTML帮助索引文件", descEn: "HTML help index file" },
  { ext: ".hhp", mime: "application/octet-stream", desc: "HTML帮助项目文件", descEn: "HTML help project file" },
  { ext: ".hlp", mime: "application/winhlp", desc: "Windows帮助文件", descEn: "Windows help file" },
  { ext: ".hpp", mime: "text/plain", desc: "C/C++源代码文件", descEn: "C/C++ source" },
  { ext: ".hqx", mime: "application/mac-binhex40", desc: "BinHex编码文件", descEn: "BinHex encoded file" },
  { ext: ".hta", mime: "application/hta", desc: "HTML应用程序", descEn: "HTML application" },
  { ext: ".htc", mime: "text/x-component", desc: "HTML组件", descEn: "HTML component" },
  { ext: ".htm", mime: "text/html", desc: "HTML超文本标记语言文件", descEn: "HTML file" },
  { ext: ".html", mime: "text/html", desc: "HTML超文本标记语言文件", descEn: "HTML file" },
  { ext: ".htt", mime: "text/webviewhtml", desc: "超文本模板文件", descEn: "Hypertext template" },
  { ext: ".hxa", mime: "application/xml", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxc", mime: "application/xml", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxd", mime: "application/octet-stream", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxe", mime: "application/xml", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxf", mime: "application/xml", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxh", mime: "application/octet-stream", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxi", mime: "application/octet-stream", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxk", mime: "application/xml", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxq", mime: "application/octet-stream", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxr", mime: "application/octet-stream", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxs", mime: "application/octet-stream", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxt", mime: "text/html", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxv", mime: "application/xml", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxw", mime: "application/octet-stream", desc: "帮助文件", descEn: "Help file" },
  { ext: ".hxx", mime: "text/plain", desc: "C/C++源代码文件", descEn: "C/C++ source" },
  { ext: ".i", mime: "text/plain", desc: "C预处理器输出文件", descEn: "C preprocessor output" },
  { ext: ".ical", mime: "text/calendar", desc: "iCalendar日历文件", descEn: "iCalendar file" },
  { ext: ".icalendar", mime: "text/calendar", desc: "iCalendar日历文件", descEn: "iCalendar file" },
  { ext: ".ico", mime: "image/x-icon", desc: "图标文件", descEn: "icon file" },
  { ext: ".ics", mime: "text/calendar", desc: "iCalendar日历文件", descEn: "iCalendar file" },
  { ext: ".idl", mime: "text/plain", desc: "接口定义语言文件", descEn: "Interface Definition Language" },
  { ext: ".ief", mime: "image/ief", desc: "图像交换格式文件", descEn: "Image Interchange Format" },
  { ext: ".ifb", mime: "text/calendar", desc: "iCalendar忙闲文件", descEn: "iCalendar free/busy" },
  { ext: ".iii", mime: "application/x-iphone", desc: "iPhone应用程序文件", descEn: "iPhone application file" },
  { ext: ".inc", mime: "text/plain", desc: "包含文件", descEn: "include file" },
  { ext: ".inf", mime: "application/octet-stream", desc: "安装信息文件", descEn: "install info file" },
  { ext: ".ini", mime: "text/plain", desc: "INI配置文件", descEn: "INI config file" },
  { ext: ".inl", mime: "text/plain", desc: "C/C++源代码文件", descEn: "C/C++ source" },
  { ext: ".ins", mime: "application/x-internet-signup", desc: "Internet安装程序", descEn: "Internet installer" },
  { ext: ".ipa", mime: "application/x-itunes-ipa", desc: "iOS应用包", descEn: "iOS app package" },
  { ext: ".ipg", mime: "application/x-itunes-ipg", desc: "iPhone游戏文件", descEn: "iPhone game file" },
  { ext: ".ipproj", mime: "text/plain", desc: "安装项目文件", descEn: "install project" },
  { ext: ".ipsw", mime: "application/x-itunes-ipsw", desc: "iPhone软件文件", descEn: "iPhone software" },
  { ext: ".iqy", mime: "text/x-ms-iqy", desc: "Internet查询文件", descEn: "Internet query file" },
  { ext: ".isp", mime: "application/x-internet-signup", desc: "Internet安装程序", descEn: "Internet installer" },
  { ext: ".isma", mime: "application/octet-stream", desc: "ISMA媒体文件", descEn: "ISMA media" },
  { ext: ".ismv", mime: "application/octet-stream", desc: "ISMA媒体文件", descEn: "ISMA media" },
  { ext: ".ite", mime: "application/x-itunes-ite", desc: "iPhone电子书文件", descEn: "iPhone ebook" },
  { ext: ".itlp", mime: "application/x-itunes-itlp", desc: "iPhone电子书文件", descEn: "iPhone ebook" },
  { ext: ".itms", mime: "application/x-itunes-itms", desc: "iTunes音乐商店文件", descEn: "iTunes Music Store file" },
  { ext: ".itpc", mime: "application/x-itunes-itpc", desc: "iTunes播客文件", descEn: "iTunes podcast" },
  { ext: ".IVF", mime: "video/x-ivf", desc: "Indeo视频文件", descEn: "Indeo video file" },
  { ext: ".jar", mime: "application/java-archive", desc: "Java归档文件", descEn: "Java archive" },
  { ext: ".java", mime: "application/octet-stream", desc: "Java源代码文件", descEn: "Java source file" },
  { ext: ".jck", mime: "application/liquidmotion", desc: "Liquid Motion文件", descEn: "Liquid Motion file" },
  { ext: ".jcz", mime: "application/liquidmotion", desc: "Liquid Motion文件", descEn: "Liquid Motion file" },
  { ext: ".jfif", mime: "image/pjpeg", desc: "JPEG文件交换格式", descEn: "JPEG File Interchange Format" },
  { ext: ".jnlp", mime: "application/x-java-jnlp-file", desc: "Java网络启动协议文件", descEn: "Java Network Launch Protocol" },
  { ext: ".jpb", mime: "application/octet-stream", desc: "JPEG位图文件", descEn: "JPEG bitmap file" },
  { ext: ".jpe", mime: "image/jpeg", desc: "JPEG图像文件", descEn: "JPEG image" },
  { ext: ".jpeg", mime: "image/jpeg", desc: "JPEG图像文件", descEn: "JPEG image" },
  { ext: ".jpg", mime: "image/jpeg", desc: "JPEG图像文件", descEn: "JPEG image" },
  { ext: ".js", mime: "application/javascript", desc: "JavaScript脚本文件", descEn: "JavaScript script file" },
  { ext: ".json", mime: "application/json", desc: "JavaScript对象表示法文件", descEn: "JavaScript Object Notation" },
  { ext: ".jsx", mime: "text/jscript", desc: "React JSX文件", descEn: "React JSX file" },
  { ext: ".jsxbin", mime: "text/plain", desc: "JavaScript二进制文件", descEn: "JavaScript binary file" },
  { ext: ".key", mime: "application/vnd.apple.keynote", desc: "Apple Keynote演示文稿", descEn: "Apple Keynote presentation" },
  { ext: ".latex", mime: "application/x-latex", desc: "LaTeX文档", descEn: "LaTeX document" },
  { ext: ".library-ms", mime: "application/windows-library+xml", desc: "Windows库文件", descEn: "Windows library" },
  { ext: ".lit", mime: "application/x-ms-reader", desc: "Microsoft Reader电子书", descEn: "Microsoft Reader ebook" },
  { ext: ".loadtest", mime: "application/xml", desc: "负载测试文件", descEn: "load test file" },
  { ext: ".lpk", mime: "application/octet-stream", desc: "许可证包文件", descEn: "license package" },
  { ext: ".lsf", mime: "video/x-la-asf", desc: "LaASF文件", descEn: "LaASF file" },
  { ext: ".lst", mime: "text/plain", desc: "列表文件", descEn: "list file" },
  { ext: ".lsx", mime: "video/x-la-asf", desc: "LaASF文件", descEn: "LaASF file" },
  { ext: ".lzh", mime: "application/octet-stream", desc: "LHA压缩文件", descEn: "LHA archive" },
  { ext: ".m13", mime: "application/x-msmediaview", desc: "Windows多媒体文件", descEn: "Windows media file" },
  { ext: ".m14", mime: "application/x-msmediaview", desc: "Windows多媒体文件", descEn: "Windows media file" },
  { ext: ".m1v", mime: "video/mpeg", desc: "MPEG视频文件", descEn: "MPEG video" },
  { ext: ".m2t", mime: "video/vnd.dlna.mpeg-tts", desc: "MPEG传输流视频文件", descEn: "MPEG transport stream video" },
  { ext: ".m2ts", mime: "video/vnd.dlna.mpeg-tts", desc: "MPEG传输流视频文件", descEn: "MPEG transport stream video" },
  { ext: ".m2v", mime: "video/mpeg", desc: "MPEG视频文件", descEn: "MPEG video" },
  { ext: ".m3u", mime: "audio/x-mpegurl", desc: "M3U播放列表文件", descEn: "M3U playlist" },
  { ext: ".m3u8", mime: "audio/x-mpegurl", desc: "M3U播放列表文件", descEn: "M3U playlist" },
  { ext: ".m4a", mime: "audio/m4a", desc: "MPEG-4音频文件", descEn: "MPEG-4 audio file" },
  { ext: ".m4b", mime: "audio/m4b", desc: "MPEG-4有声书文件", descEn: "MPEG-4 audiobook" },
  { ext: ".m4p", mime: "audio/m4p", desc: "MPEG-4受保护音频文件", descEn: "MPEG-4 protected audio" },
  { ext: ".m4r", mime: "audio/x-m4r", desc: "iPhone铃声文件", descEn: "iPhone ringtone file" },
  { ext: ".m4v", mime: "video/x-m4v", desc: "MPEG-4视频文件", descEn: "MPEG-4 video" },
  { ext: ".mac", mime: "image/x-macpaint", desc: "MacPaint图像文件", descEn: "MacPaint image" },
  { ext: ".mak", mime: "text/plain", desc: "Makefile文件", descEn: "Makefile" },
  { ext: ".man", mime: "application/x-troff-man", desc: "手册页文件", descEn: "man page" },
  { ext: ".manifest", mime: "application/x-ms-manifest", desc: "应用程序清单文件", descEn: "application manifest" },
  { ext: ".map", mime: "text/plain", desc: "映射文件", descEn: "map file" },
  { ext: ".master", mime: "application/xml", desc: "主文件", descEn: "master file" },
  { ext: ".mbox", mime: "application/mbox", desc: "邮箱文件", descEn: "mailbox file" },
  { ext: ".mda", mime: "application/msaccess", desc: "Microsoft Access加载项", descEn: "Access add-in" },
  { ext: ".mdb", mime: "application/x-msaccess", desc: "Microsoft Access数据库", descEn: "Access database" },
  { ext: ".mde", mime: "application/msaccess", desc: "Microsoft Access执行文件", descEn: "Access executable" },
  { ext: ".mdp", mime: "application/octet-stream", desc: "Microsoft Access项目", descEn: "Access project" },
  { ext: ".me", mime: "application/x-troff-me", desc: "TROFF宏文件", descEn: "TROFF macro" },
  { ext: ".mfp", mime: "application/x-shockwave-flash", desc: "Macromedia Flash Paper文件", descEn: "Macromedia Flash Paper file" },
  { ext: ".mht", mime: "message/rfc822", desc: "MIME HTML文件", descEn: "MIME HTML file" },
  { ext: ".mhtml", mime: "message/rfc822", desc: "MIME HTML文件", descEn: "MIME HTML file" },
  { ext: ".mid", mime: "audio/mid", desc: "MIDI音频文件", descEn: "MIDI audio" },
  { ext: ".midi", mime: "audio/mid", desc: "MIDI音频文件", descEn: "MIDI audio" },
  { ext: ".mix", mime: "application/octet-stream", desc: "混合文件", descEn: "hybrid file" },
  { ext: ".mk", mime: "text/plain", desc: "Makefile文件", descEn: "Makefile" },
  { ext: ".mk3d", mime: "video/x-matroska-3d", desc: "3D Matroska视频文件", descEn: "3D Matroska video file" },
  { ext: ".mka", mime: "audio/x-matroska", desc: "Matroska音频文件", descEn: "Matroska audio file" },
  { ext: ".mkv", mime: "video/x-matroska", desc: "Matroska视频文件", descEn: "Matroska video file" },
  { ext: ".mmf", mime: "application/x-smaf", desc: "合成音乐移动应用文件", descEn: "Synthesized Music Mobile Application" },
  { ext: ".mno", mime: "text/xml", desc: "管理对象文件", descEn: "management object file" },
  { ext: ".mny", mime: "application/x-msmoney", desc: "Microsoft Money文件", descEn: "Microsoft Money file" },
  { ext: ".mod", mime: "video/mpeg", desc: "MPEG音频文件", descEn: "MPEG audio" },
  { ext: ".mov", mime: "video/quicktime", desc: "QuickTime视频文件", descEn: "QuickTime video" },
  { ext: ".movie", mime: "video/x-sgi-movie", desc: "QuickTime电影文件", descEn: "QuickTime movie" },
  { ext: ".mp2", mime: "video/mpeg", desc: "MPEG视频文件", descEn: "MPEG video" },
  { ext: ".mp2v", mime: "video/mpeg", desc: "MPEG视频文件", descEn: "MPEG video" },
  { ext: ".mp3", mime: "audio/mpeg", desc: "MPEG音频层3文件", descEn: "MPEG Audio Layer 3" },
  { ext: ".mp4", mime: "video/mp4", desc: "MPEG-4视频文件", descEn: "MPEG-4 video" },
  { ext: ".mp4v", mime: "video/mp4", desc: "MPEG-4视频文件", descEn: "MPEG-4 video" },
  { ext: ".mpa", mime: "video/mpeg", desc: "MPEG音频文件", descEn: "MPEG audio" },
  { ext: ".mpe", mime: "video/mpeg", desc: "MPEG视频文件", descEn: "MPEG video" },
  { ext: ".mpeg", mime: "video/mpeg", desc: "MPEG视频文件", descEn: "MPEG video" },
  { ext: ".mpf", mime: "application/vnd.ms-mediapackage", desc: "Microsoft媒体包文件", descEn: "Microsoft media package" },
  { ext: ".mpg", mime: "video/mpeg", desc: "MPEG视频文件", descEn: "MPEG video" },
  { ext: ".mpp", mime: "application/vnd.ms-project", desc: "Microsoft Project文件", descEn: "Microsoft Project file" },
  { ext: ".mpv2", mime: "video/mpeg", desc: "MPEG视频文件", descEn: "MPEG video" },
  { ext: ".mqv", mime: "video/quicktime", desc: "QuickTime视频文件", descEn: "QuickTime video" },
  { ext: ".ms", mime: "application/x-troff-ms", desc: "TROFF宏文件", descEn: "TROFF macro" },
  { ext: ".msg", mime: "application/vnd.ms-outlook", desc: "Outlook消息文件", descEn: "Outlook message" },
  { ext: ".msi", mime: "application/octet-stream", desc: "Windows安装程序", descEn: "Windows installer" },
  { ext: ".mso", mime: "application/octet-stream", desc: "Microsoft Office文件", descEn: "Microsoft Office file" },
  { ext: ".mts", mime: "video/vnd.dlna.mpeg-tts", desc: "MPEG传输流视频文件", descEn: "MPEG transport stream video" },
  { ext: ".mtx", mime: "application/xml", desc: "XML文件", descEn: "XML file" },
  { ext: ".mvb", mime: "application/x-msmediaview", desc: "Windows多媒体文件", descEn: "Windows media file" },
  { ext: ".mvc", mime: "application/x-miva-compiled", desc: "Miva编译文件", descEn: "Miva compiled file" },
  { ext: ".mxf", mime: "application/mxf", desc: "Material Exchange Format文件", descEn: "Material Exchange Format file" },
  { ext: ".mxp", mime: "application/x-mmxp", desc: "Macromedia扩展包", descEn: "Macromedia extension pack" },
  { ext: ".nc", mime: "application/x-netcdf", desc: "网络通用数据格式文件", descEn: "Network Common Data Format" },
  { ext: ".nsc", mime: "video/x-ms-asf", desc: "NetShow频道文件", descEn: "NetShow channel file" },
  { ext: ".numbers", mime: "application/vnd.apple.numbers", desc: "Apple Numbers电子表格", descEn: "Apple Numbers spreadsheet" },
  { ext: ".nws", mime: "message/rfc822", desc: "Outlook新闻文件", descEn: "Outlook news file" },
  { ext: ".ocx", mime: "application/octet-stream", desc: "ActiveX控件", descEn: "ActiveX control" },
  { ext: ".oda", mime: "application/oda", desc: "ODA文档", descEn: "ODA document" },
  { ext: ".odb", mime: "application/vnd.oasis.opendocument.database", desc: "OpenDocument数据库", descEn: "OpenDocument database" },
  { ext: ".odc", mime: "application/vnd.oasis.opendocument.chart", desc: "OpenDocument图表", descEn: "OpenDocument chart" },
  { ext: ".odf", mime: "application/vnd.oasis.opendocument.formula", desc: "OpenDocument公式", descEn: "OpenDocument formula" },
  { ext: ".odg", mime: "application/vnd.oasis.opendocument.graphics", desc: "OpenDocument图形", descEn: "OpenDocument graphics" },
  { ext: ".odh", mime: "text/plain", desc: "OpenDocument帮助文件", descEn: "OpenDocument help file" },
  { ext: ".odi", mime: "application/vnd.oasis.opendocument.image", desc: "OpenDocument图像", descEn: "OpenDocument image" },
  { ext: ".odl", mime: "text/plain", desc: "OpenDocument列表文件", descEn: "OpenDocument list file" },
  { ext: ".odm", mime: "application/vnd.oasis.opendocument.text-master", desc: "OpenDocument主文档", descEn: "OpenDocument master document" },
  { ext: ".odp", mime: "application/vnd.oasis.opendocument.presentation", desc: "OpenDocument演示文稿", descEn: "OpenDocument presentation" },
  { ext: ".ods", mime: "application/vnd.oasis.opendocument.spreadsheet", desc: "OpenDocument电子表格", descEn: "OpenDocument spreadsheet" },
  { ext: ".odt", mime: "application/vnd.oasis.opendocument.text", desc: "OpenDocument文本文档", descEn: "OpenDocument text document" },
  { ext: ".oga", mime: "audio/ogg", desc: "Ogg音频文件", descEn: "Ogg audio" },
  { ext: ".ogg", mime: "audio/ogg", desc: "Ogg音频文件", descEn: "Ogg audio" },
  { ext: ".ogv", mime: "video/ogg", desc: "Ogg视频文件", descEn: "Ogg video file" },
  { ext: ".ogx", mime: "application/ogg", desc: "Ogg多媒体文件", descEn: "Ogg multimedia file" },
  { ext: ".one", mime: "application/onenote", desc: "Microsoft OneNote文件", descEn: "OneNote file" },
  { ext: ".onea", mime: "application/onenote", desc: "Microsoft OneNote文件", descEn: "OneNote file" },
  { ext: ".onepkg", mime: "application/onenote", desc: "Microsoft OneNote包文件", descEn: "Microsoft OneNote package file" },
  { ext: ".onetmp", mime: "application/onenote", desc: "Microsoft OneNote临时文件", descEn: "Microsoft OneNote temp file" },
  { ext: ".onetoc", mime: "application/onenote", desc: "Microsoft OneNote目录文件", descEn: "OneNote TOC file" },
  { ext: ".onetoc2", mime: "application/onenote", desc: "Microsoft OneNote目录文件", descEn: "OneNote TOC file" },
  { ext: ".opus", mime: "audio/ogg", desc: "Opus音频文件", descEn: "Opus audio file" },
  { ext: ".orderedtest", mime: "application/xml", desc: "有序测试文件", descEn: "ordered test file" },
  { ext: ".osdx", mime: "application/opensearchdescription+xml", desc: "OpenSearch描述文件", descEn: "OpenSearch descriptor" },
  { ext: ".otf", mime: "application/font-sfnt", desc: "OpenType字体文件", descEn: "OpenType font file" },
  { ext: ".otg", mime: "application/vnd.oasis.opendocument.graphics-template", desc: "OpenDocument图形模板", descEn: "OpenDocument graphics template" },
  { ext: ".oth", mime: "application/vnd.oasis.opendocument.text-web", desc: "OpenDocument Web文档", descEn: "OpenDocument Web document" },
  { ext: ".otp", mime: "application/vnd.oasis.opendocument.presentation-template", desc: "OpenDocument演示文稿模板", descEn: "OpenDocument presentation template" },
  { ext: ".ots", mime: "application/vnd.oasis.opendocument.spreadsheet-template", desc: "OpenDocument电子表格模板", descEn: "OpenDocument spreadsheet template" },
  { ext: ".ott", mime: "application/vnd.oasis.opendocument.text-template", desc: "OpenDocument文本文档模板", descEn: "OpenDocument text document template" },
  { ext: ".oxps", mime: "application/oxps", desc: "OpenXML纸张规范文件", descEn: "OpenXML paper spec file" },
  { ext: ".oxt", mime: "application/vnd.openofficeorg.extension", desc: "OpenOffice扩展", descEn: "OpenOffice extension" },
  { ext: ".p10", mime: "application/pkcs10", desc: "PKCS#10证书请求", descEn: "PKCS#10 certificate request" },
  { ext: ".p12", mime: "application/x-pkcs12", desc: "PKCS#12证书文件", descEn: "PKCS#12 certificate" },
  { ext: ".p7b", mime: "application/x-pkcs7-certificates", desc: "PKCS#7证书文件", descEn: "PKCS#7 certificate" },
  { ext: ".p7c", mime: "application/pkcs7-mime", desc: "PKCS#7加密消息", descEn: "PKCS#7 encrypted message" },
  { ext: ".p7m", mime: "application/pkcs7-mime", desc: "PKCS#7加密消息", descEn: "PKCS#7 encrypted message" },
  { ext: ".p7r", mime: "application/x-pkcs7-certreqresp", desc: "PKCS#7证书请求", descEn: "PKCS#7 certificate request" },
  { ext: ".p7s", mime: "application/pkcs7-signature", desc: "PKCS#7数字签名", descEn: "PKCS#7 digital signature" },
  { ext: ".pages", mime: "application/vnd.apple.pages", desc: "Apple Pages文档", descEn: "Apple Pages document" },
  { ext: ".pbm", mime: "image/x-portable-bitmap", desc: "便携式位图文件", descEn: "Portable Bitmap" },
  { ext: ".pcast", mime: "application/x-podcast", desc: "播客文件", descEn: "podcast" },
  { ext: ".pct", mime: "image/pict", desc: "PICT图像文件", descEn: "PICT image" },
  { ext: ".pcx", mime: "application/octet-stream", desc: "PCX图像文件", descEn: "PCX image file" },
  { ext: ".pcz", mime: "application/octet-stream", desc: "PCZ文件", descEn: "PCZ file" },
  { ext: ".pdf", mime: "application/pdf", desc: "便携式文档格式文件", descEn: "Portable Document Format" },
  { ext: ".pfb", mime: "application/octet-stream", desc: "打印机字体二进制文件", descEn: "printer font binary" },
  { ext: ".pfm", mime: "application/octet-stream", desc: "打印机字体度量文件", descEn: "printer font metrics" },
  { ext: ".pfx", mime: "application/x-pkcs12", desc: "PKCS#12证书文件", descEn: "PKCS#12 certificate" },
  { ext: ".pgm", mime: "image/x-portable-graymap", desc: "便携式灰度图文件", descEn: "Portable Graymap" },
  { ext: ".pic", mime: "image/pict", desc: "PICT图像文件", descEn: "PICT image" },
  { ext: ".pict", mime: "image/pict", desc: "PICT图像文件", descEn: "PICT image" },
  { ext: ".pkgdef", mime: "text/plain", desc: "包定义文件", descEn: "package definition" },
  { ext: ".pkgundef", mime: "text/plain", desc: "包未定义文件", descEn: "package undefined file" },
  { ext: ".pko", mime: "application/vnd.ms-pki.pko", desc: "公钥对象文件", descEn: "public key object" },
  { ext: ".pls", mime: "audio/scpls", desc: "播放列表文件", descEn: "playlist" },
  { ext: ".pma", mime: "application/x-perfmon", desc: "Perforce管理文件", descEn: "Perforce file" },
  { ext: ".pmc", mime: "application/x-perfmon", desc: "Perforce管理文件", descEn: "Perforce file" },
  { ext: ".pml", mime: "application/x-perfmon", desc: "Perforce管理文件", descEn: "Perforce file" },
  { ext: ".pmr", mime: "application/x-perfmon", desc: "Perforce管理文件", descEn: "Perforce file" },
  { ext: ".pmw", mime: "application/x-perfmon", desc: "Perforce管理文件", descEn: "Perforce file" },
  { ext: ".png", mime: "image/png", desc: "便携式网络图形文件", descEn: "PNG image" },
  { ext: ".pnm", mime: "image/x-portable-anymap", desc: "便携式任意映射文件", descEn: "Portable Arbitrary Map" },
  { ext: ".pnt", mime: "image/x-macpaint", desc: "MacPaint图像文件", descEn: "MacPaint image" },
  { ext: ".pntg", mime: "image/x-macpaint", desc: "MacPaint图像文件", descEn: "MacPaint image" },
  { ext: ".pnz", mime: "image/png", desc: "便携式网络图形文件", descEn: "PNG image" },
  { ext: ".pot", mime: "application/vnd.ms-powerpoint", desc: "Microsoft PowerPoint模板", descEn: "PowerPoint template" },
  { ext: ".potm", mime: "application/vnd.ms-powerpoint.template.macroEnabled.12", desc: "启用宏的Microsoft PowerPoint模板", descEn: "macro-enabled Microsoft PowerPoint template" },
  { ext: ".potx", mime: "application/vnd.openxmlformats-officedocument.presentationml.template", desc: "Microsoft PowerPoint模板", descEn: "PowerPoint template" },
  { ext: ".ppa", mime: "application/vnd.ms-powerpoint", desc: "Microsoft PowerPoint加载项", descEn: "Microsoft PowerPoint add-in" },
  { ext: ".ppam", mime: "application/vnd.ms-powerpoint.addin.macroEnabled.12", desc: "启用宏的Microsoft PowerPoint加载项", descEn: "macro-enabled Microsoft PowerPoint add-in" },
  { ext: ".ppm", mime: "image/x-portable-pixmap", desc: "便携式像素图文件", descEn: "Portable Pixmap" },
  { ext: ".pps", mime: "application/vnd.ms-powerpoint", desc: "Microsoft PowerPoint幻灯片", descEn: "PowerPoint slide" },
  { ext: ".ppsm", mime: "application/vnd.ms-powerpoint.slideshow.macroEnabled.12", desc: "启用宏的Microsoft PowerPoint幻灯片", descEn: "macro-enabled Microsoft PowerPoint slideshow" },
  { ext: ".ppsx", mime: "application/vnd.openxmlformats-officedocument.presentationml.slideshow", desc: "Microsoft PowerPoint幻灯片", descEn: "PowerPoint slide" },
  { ext: ".ppt", mime: "application/vnd.ms-powerpoint", desc: "Microsoft PowerPoint演示文稿", descEn: "PowerPoint presentation" },
  { ext: ".pptm", mime: "application/vnd.ms-powerpoint.presentation.macroEnabled.12", desc: "启用宏的Microsoft PowerPoint演示文稿", descEn: "macro-enabled Microsoft PowerPoint presentation" },
  { ext: ".pptx", mime: "application/vnd.openxmlformats-officedocument.presentationml.presentation", desc: "Microsoft PowerPoint演示文稿", descEn: "PowerPoint presentation" },
  { ext: ".prf", mime: "application/pics-rules", desc: "配置文件", descEn: "Config file" },
  { ext: ".prm", mime: "application/octet-stream", desc: "参数文件", descEn: "parameter file" },
  { ext: ".prx", mime: "application/octet-stream", desc: "配置文件", descEn: "Config file" },
  { ext: ".ps", mime: "application/postscript", desc: "PostScript文件", descEn: "PostScript file" },
  { ext: ".psc1", mime: "application/PowerShell", desc: "PowerShell控制台文件", descEn: "PowerShell console file" },
  { ext: ".psd", mime: "application/octet-stream", desc: "Adobe Photoshop文档", descEn: "Adobe Photoshop document" },
  { ext: ".psess", mime: "application/xml", desc: "性能会话文件", descEn: "performance session" },
  { ext: ".psm", mime: "application/octet-stream", desc: "Photoshop测量文件", descEn: "Photoshop measurement file" },
  { ext: ".psp", mime: "application/octet-stream", desc: "Paint Shop Pro文件", descEn: "Paint Shop Pro file" },
  { ext: ".pst", mime: "application/vnd.ms-outlook", desc: "Outlook数据文件", descEn: "Outlook data file" },
  { ext: ".pub", mime: "application/x-mspublisher", desc: "Microsoft Publisher文档", descEn: "Microsoft Publisher document" },
  { ext: ".pwz", mime: "application/vnd.ms-powerpoint", desc: "PowerPoint向导文件", descEn: "PowerPoint wizard" },
  { ext: ".qht", mime: "text/x-html-insertion", desc: "QuickHelp模板文件", descEn: "QuickHelp template" },
  { ext: ".qhtm", mime: "text/x-html-insertion", desc: "QuickHelp模板文件", descEn: "QuickHelp template" },
  { ext: ".qt", mime: "video/quicktime", desc: "QuickTime电影文件", descEn: "QuickTime movie" },
  { ext: ".qti", mime: "image/x-quicktime", desc: "QuickTime图像文件", descEn: "QuickTime image" },
  { ext: ".qtif", mime: "image/x-quicktime", desc: "QuickTime图像文件", descEn: "QuickTime image" },
  { ext: ".qtl", mime: "application/x-quicktime", desc: "QuickTime链接文件", descEn: "QuickTime link" },
  { ext: ".ra", mime: "audio/vnd.rn-realaudio", desc: "RealAudio文件", descEn: "RealAudio file" },
  { ext: ".ram", mime: "audio/x-pn-realaudio", desc: "RealAudio元文件", descEn: "RealAudio metafile" },
  { ext: ".ras", mime: "image/x-cmu-raster", desc: "光栅图像文件", descEn: "raster image" },
  { ext: ".ratdvd", mime: "audio/x-pn-realaudio", desc: "RealDVD文件", descEn: "RealDVD file" },
  { ext: ".rb", mime: "text/plain", desc: "Ruby源代码文件", descEn: "Ruby source file" },
  { ext: ".rc", mime: "text/plain", desc: "资源脚本文件", descEn: "Resource script" },
  { ext: ".rc2", mime: "text/plain", desc: "资源脚本文件", descEn: "Resource script" },
  { ext: ".rct", mime: "text/plain", desc: "资源模板文件", descEn: "resource template" },
  { ext: ".rdlc", mime: "application/xml", desc: "报表定义语言客户端文件", descEn: "Report Definition Language client" },
  { ext: ".reg", mime: "application/octet-stream", desc: "注册表文件", descEn: "registry file" },
  { ext: ".resx", mime: "application/xml", desc: "资源文件", descEn: "Resource file" },
  { ext: ".rf", mime: "image/vnd.rn-realflash", desc: "RichFrame文件", descEn: "RichFrame file" },
  { ext: ".rgb", mime: "image/x-rgb", desc: "RGB图像文件", descEn: "RGB image file" },
  { ext: ".rhtml", mime: "text/html", desc: "Ruby HTML文件", descEn: "Ruby HTML file" },
  { ext: ".rjs", mime: "application/javascript", desc: "Ruby JavaScript文件", descEn: "Ruby JavaScript file" },
  { ext: ".rjt", mime: "text/plain", desc: "Ruby JavaScript模板文件", descEn: "Ruby JavaScript template file" },
  { ext: ".rmi", mime: "audio/mid", desc: "RIFF MIDI文件", descEn: "RIFF MIDI file" },
  { ext: ".rmp", mime: "application/vnd.rn-rn_music_package", desc: "RealMedia播放列表文件", descEn: "RealMedia playlist" },
  { ext: ".roq", mime: "video/x-roq", desc: "RoQ视频文件", descEn: "RoQ video file" },
  { ext: ".rqy", mime: "text/x-ms-rqy", desc: "查询文件", descEn: "query file" },
  { ext: ".rs", mime: "text/plain", desc: "Rust源代码文件", descEn: "Rust source file" },
  { ext: ".rsc", mime: "application/octet-stream", desc: "资源文件", descEn: "Resource file" },
  { ext: ".rvt", mime: "application/octet-stream", desc: "Revit文件", descEn: "Revit file" },
  { ext: ".s", mime: "text/plain", desc: "汇编语言源代码文件", descEn: "Assembly source" },
  { ext: ".safariextz", mime: "application/octet-stream", desc: "Safari扩展", descEn: "Safari extension" },
  { ext: ".scd", mime: "application/octet-stream", desc: "SQL Server数据文件", descEn: "SQL Server data file" },
  { ext: ".sct", mime: "text/scriptlet", desc: "Windows脚本组件", descEn: "Windows Script Component" },
  { ext: ".sd2", mime: "audio/x-sd2", desc: "Sound Designer 2音频文件", descEn: "Sound Designer 2 audio file" },
  { ext: ".sdp", mime: "application/sdp", desc: "会话描述协议文件", descEn: "Session Description Protocol" },
  { ext: ".sea", mime: "application/x-sea", desc: "自解压归档文件", descEn: "self-extracting archive" },
  { ext: ".setreg", mime: "application/octet-stream", desc: "安全设置文件", descEn: "security settings" },
  { ext: ".sldx", mime: "application/vnd.openxmlformats-officedocument.presentationml.slide", desc: "PowerPoint幻灯片文件", descEn: "PowerPoint slide file" },
  { ext: ".sldm", mime: "application/vnd.ms-powerpoint.slide.macroEnabled.12", desc: "启用宏的PowerPoint幻灯片文件", descEn: "macro-enabled PowerPoint slide file" },
  { ext: ".sln", mime: "text/plain", desc: "Visual Studio解决方案文件", descEn: "Visual Studio solution file" },
  { ext: ".slupkg-ms", mime: "application/x-ms-silverlight", desc: "Silverlight包文件", descEn: "Silverlight package file" },
  { ext: ".smd", mime: "application/octet-stream", desc: "Steam游戏文件", descEn: "Steam game file" },
  { ext: ".smi", mime: "application/smil", desc: "SMIL文件", descEn: "SMIL file" },
  { ext: ".smx", mime: "application/smil", desc: "SMIL文件", descEn: "SMIL file" },
  { ext: ".smz", mime: "application/smil", desc: "SMIL压缩文件", descEn: "SMIL archive" },
  { ext: ".snd", mime: "audio/basic", desc: "音频文件", descEn: "audio file" },
  { ext: ".snippet", mime: "application/xml", desc: "代码片段文件", descEn: "code snippet file" },
  { ext: ".snp", mime: "application/octet-stream", desc: "Microsoft Access报告快照", descEn: "Access report snapshot" },
  { ext: ".sol", mime: "text/plain", desc: "解决方案文件", descEn: "solution file" },
  { ext: ".sor", mime: "text/plain", desc: "排序文件", descEn: "sort file" },
  { ext: ".spc", mime: "application/x-pkcs7-certificates", desc: "安全证书文件", descEn: "security certificate" },
  { ext: ".spl", mime: "application/futuresplash", desc: "Shockwave Flash对象", descEn: "Shockwave Flash object" },
  { ext: ".src", mime: "application/x-wais-source", desc: "源代码文件", descEn: "source file" },
  { ext: ".srf", mime: "text/plain", desc: "服务器响应文件", descEn: "server response file" },
  { ext: ".ssisdeploymentmanifest", mime: "text/xml", desc: "SSIS部署清单", descEn: "SSIS deployment manifest" },
  { ext: ".ssm", mime: "application/streamingmedia", desc: "流媒体文件", descEn: "streaming media file" },
  { ext: ".sst", mime: "application/vnd.ms-pki.certstore", desc: "序列化证书存储", descEn: "serialized certificate store" },
  { ext: ".stl", mime: "application/vnd.ms-pki.stl", desc: "立体光刻文件", descEn: "stereolithography file" },
  { ext: ".sv4cpio", mime: "application/x-sv4cpio", desc: "System V CPIO归档", descEn: "System V CPIO archive" },
  { ext: ".sv4crc", mime: "application/x-sv4crc", desc: "System V CPIO校验和", descEn: "System V CPIO checksum" },
  { ext: ".svc", mime: "application/xml", desc: "Visual C++文件", descEn: "Visual C++ file" },
  { ext: ".svg", mime: "image/svg+xml", desc: "可缩放矢量图形文件", descEn: "Scalable Vector Graphics" },
  { ext: ".svgz", mime: "image/svg+xml", desc: "压缩SVG文件", descEn: "compress SVG file" },
  { ext: ".swf", mime: "application/x-shockwave-flash", desc: "Shockwave Flash文件", descEn: "Shockwave Flash file" },
  { ext: ".t", mime: "application/x-troff", desc: "TROFF文件", descEn: "TROFF file" },
  { ext: ".tar", mime: "application/x-tar", desc: "磁带归档文件", descEn: "tape archive" },
  { ext: ".tcl", mime: "application/x-tcl", desc: "Tcl脚本文件", descEn: "Tcl script file" },
  { ext: ".testrunconfig", mime: "application/xml", desc: "测试运行配置文件", descEn: "test run config" },
  { ext: ".testsettings", mime: "application/xml", desc: "测试设置文件", descEn: "test settings" },
  { ext: ".tex", mime: "application/x-tex", desc: "LaTeX文档", descEn: "LaTeX document" },
  { ext: ".texi", mime: "application/x-texinfo", desc: "TeXinfo文档", descEn: "Texinfo document" },
  { ext: ".texinfo", mime: "application/x-texinfo", desc: "TeXinfo文档", descEn: "Texinfo document" },
  { ext: ".text", mime: "text/plain", desc: "纯文本文件", descEn: "Plain text" },
  { ext: ".tgz", mime: "application/x-gzip", desc: "Gzip压缩的tar归档", descEn: "Gzipped tar archive" },
  { ext: ".thmx", mime: "application/vnd.ms-officetheme", desc: "Office主题文件", descEn: "Office theme file" },
  { ext: ".thn", mime: "application/octet-stream", desc: "缩略图文件", descEn: "thumbnail file" },
  { ext: ".tif", mime: "image/tiff", desc: "标记图像文件格式", descEn: "TIFF image" },
  { ext: ".tiff", mime: "image/tiff", desc: "标记图像文件格式", descEn: "TIFF image" },
  { ext: ".tlh", mime: "text/plain", desc: "C++头文件", descEn: "C++ header file" },
  { ext: ".tli", mime: "text/plain", desc: "C++内联文件", descEn: "C++ inline file" },
  { ext: ".toc", mime: "application/octet-stream", desc: "目录文件", descEn: "catalog file" },
  { ext: ".tr", mime: "application/x-troff", desc: "TROFF文件", descEn: "TROFF file" },
  { ext: ".trm", mime: "application/x-msterminal", desc: "终端文件", descEn: "terminal file" },
  { ext: ".trx", mime: "application/xml", desc: "测试结果文件", descEn: "test results file" },
  { ext: ".ts", mime: "video/vnd.dlna.mpeg-tts", desc: "MPEG传输流视频文件", descEn: "MPEG transport stream video" },
  { ext: ".tsv", mime: "text/tab-separated-values", desc: "制表符分隔值文件", descEn: "Tab-Separated Values" },
  { ext: ".ttf", mime: "application/font-sfnt", desc: "TrueType字体文件", descEn: "TrueType font file" },
  { ext: ".tts", mime: "video/vnd.dlna.mpeg-tts", desc: "文本到语音文件", descEn: "text-to-speech" },
  { ext: ".txt", mime: "text/plain", desc: "纯文本文件", descEn: "Plain text" },
  { ext: ".u32", mime: "application/octet-stream", desc: "U32文件", descEn: "U32 file" },
  { ext: ".uls", mime: "text/iuls", desc: "用户语言服务文件", descEn: "user language service" },
  { ext: ".user", mime: "text/plain", desc: "用户文件", descEn: "user file" },
  { ext: ".ustar", mime: "application/x-ustar", desc: "tar归档文件", descEn: "tar archive" },
  { ext: ".vb", mime: "text/plain", desc: "Visual Basic源代码文件", descEn: "VB source" },
  { ext: ".vbdproj", mime: "text/plain", desc: "Visual Basic部署项目", descEn: "Visual Basic deployment project" },
  { ext: ".vbk", mime: "video/mpeg", desc: "Visual Basic备份文件", descEn: "Visual Basic backup file" },
  { ext: ".vbproj", mime: "text/plain", desc: "Visual Basic项目文件", descEn: "Visual Basic project file" },
  { ext: ".vbs", mime: "text/vbscript", desc: "Visual Basic脚本文件", descEn: "Visual Basic script file" },
  { ext: ".vcf", mime: "text/x-vcard", desc: "vCard联系人文件", descEn: "vCard contacts file" },
  { ext: ".vcproj", mime: "application/xml", desc: "Visual C++项目文件", descEn: "VC++ project" },
  { ext: ".vcs", mime: "text/plain", desc: "vCalendar日历文件", descEn: "vCalendar calendar file" },
  { ext: ".vcxproj", mime: "application/xml", desc: "Visual C++项目文件", descEn: "VC++ project" },
  { ext: ".vddproj", mime: "text/plain", desc: "Visual Studio部署项目", descEn: "VS deployment project" },
  { ext: ".vdp", mime: "text/plain", desc: "Visual Studio部署项目", descEn: "VS deployment project" },
  { ext: ".vdproj", mime: "text/plain", desc: "Visual Studio部署项目", descEn: "VS deployment project" },
  { ext: ".vdx", mime: "application/vnd.ms-visio.viewer", desc: "Visio绘图文件", descEn: "Visio drawing" },
  { ext: ".vml", mime: "text/xml", desc: "矢量标记语言文件", descEn: "Vector Markup Language" },
  { ext: ".vscontent", mime: "application/xml", desc: "Visual Studio内容文件", descEn: "Visual Studio content file" },
  { ext: ".vsct", mime: "text/xml", desc: "Visual Studio命令表文件", descEn: "Visual Studio command table file" },
  { ext: ".vsd", mime: "application/vnd.visio", desc: "Visio绘图文件", descEn: "Visio drawing" },
  { ext: ".vsi", mime: "application/ms-vsi", desc: "Visual Studio安装程序", descEn: "Visual Studio installer" },
  { ext: ".vsix", mime: "application/vsix", desc: "Visual Studio扩展", descEn: "VS extension" },
  { ext: ".vsixlangpack", mime: "text/xml", desc: "Visual Studio语言包", descEn: "Visual Studio language pack" },
  { ext: ".vsixmanifest", mime: "text/xml", desc: "Visual Studio扩展清单", descEn: "Visual Studio extension manifest" },
  { ext: ".vsmdi", mime: "application/xml", desc: "Visual Studio测试管理文件", descEn: "Visual Studio test management file" },
  { ext: ".vspscc", mime: "text/plain", desc: "Visual Studio源代码控制文件", descEn: "VS source control file" },
  { ext: ".vss", mime: "application/vnd.visio", desc: "Visio模板文件", descEn: "Visio template" },
  { ext: ".vsscc", mime: "text/plain", desc: "Visual Studio源代码控制文件", descEn: "VS source control file" },
  { ext: ".vssettings", mime: "text/xml", desc: "Visual Studio设置文件", descEn: "Visual Studio settings file" },
  { ext: ".vssscc", mime: "text/plain", desc: "Visual Studio源代码控制文件", descEn: "VS source control file" },
  { ext: ".vst", mime: "application/vnd.visio", desc: "Visio模板文件", descEn: "Visio template" },
  { ext: ".vstemplate", mime: "text/xml", desc: "Visual Studio模板文件", descEn: "Visual Studio template file" },
  { ext: ".vsto", mime: "application/x-ms-vsto", desc: "Visual Studio工具", descEn: "Visual Studio tools" },
  { ext: ".vsw", mime: "application/vnd.visio", desc: "Visio工作区文件", descEn: "Visio workspace" },
  { ext: ".vsx", mime: "application/vnd.visio", desc: "Visio模板文件", descEn: "Visio template" },
  { ext: ".vtt", mime: "text/vtt", desc: "WebVTT字幕文件", descEn: "WebVTT subtitles" },
  { ext: ".vtx", mime: "application/vnd.visio", desc: "Visio模板文件", descEn: "Visio template" },
  { ext: ".wasm", mime: "application/wasm", desc: "WebAssembly文件", descEn: "WebAssembly file" },
  { ext: ".wav", mime: "audio/wav", desc: "波形音频文件", descEn: "Waveform audio" },
  { ext: ".wave", mime: "audio/wav", desc: "波形音频文件", descEn: "Waveform audio" },
  { ext: ".wax", mime: "audio/x-ms-wax", desc: "Windows媒体音频重定向文件", descEn: "Windows Media Audio redirect" },
  { ext: ".wbk", mime: "application/msword", desc: "Word备份文件", descEn: "Word backup file" },
  { ext: ".wbmp", mime: "image/vnd.wap.wbmp", desc: "无线位图文件", descEn: "Wireless Bitmap" },
  { ext: ".wcm", mime: "application/vnd.ms-works", desc: "Windows颜色管理文件", descEn: "Windows color management" },
  { ext: ".wdb", mime: "application/vnd.ms-works", desc: "Microsoft Works数据库", descEn: "Microsoft Works database" },
  { ext: ".wdp", mime: "image/vnd.ms-photo", desc: "Windows媒体照片文件", descEn: "Windows Media photo" },
  { ext: ".webarchive", mime: "application/x-safari-webarchive", desc: "Web归档文件", descEn: "Web archive" },
  { ext: ".webloc", mime: "application/x-safari-webarchive", desc: "Web位置文件", descEn: "Web location file" },
  { ext: ".webm", mime: "video/webm", desc: "Web媒体视频文件", descEn: "Web media video file" },
  { ext: ".webp", mime: "image/webp", desc: "WebP图像文件", descEn: "WebP image file" },
  { ext: ".webtest", mime: "application/xml", desc: "Web测试文件", descEn: "Web test file" },
  { ext: ".website", mime: "application/x-safari-webarchive", desc: "网站文件", descEn: "website file" },
  { ext: ".wiq", mime: "application/xml", desc: "查询文件", descEn: "query file" },
  { ext: ".wiz", mime: "application/msword", desc: "PowerPoint向导文件", descEn: "PowerPoint wizard" },
  { ext: ".wks", mime: "application/vnd.ms-works", desc: "Microsoft Works电子表格", descEn: "Microsoft Works spreadsheet" },
  { ext: ".WLMP", mime: "application/wlmoviemaker", desc: "Windows Live Movie Maker项目", descEn: "Windows Live Movie Maker project" },
  { ext: ".wlpginstall", mime: "application/x-wlpg-detect", desc: "Windows Live照片库安装程序", descEn: "Windows Live Photo Gallery installer" },
  { ext: ".wlpginstall3", mime: "application/x-wlpg3-detect", desc: "Windows Live照片库安装程序", descEn: "Windows Live Photo Gallery installer" },
  { ext: ".wm", mime: "video/x-ms-wm", desc: "Windows媒体文件", descEn: "Windows media file" },
  { ext: ".wma", mime: "audio/x-ms-wma", desc: "Windows媒体音频文件", descEn: "Windows Media Audio" },
  { ext: ".wmd", mime: "application/x-ms-wmd", desc: "Windows媒体下载包", descEn: "Windows Media download package" },
  { ext: ".wmf", mime: "application/x-msmetafile", desc: "Windows图元文件", descEn: "Windows Metafile" },
  { ext: ".wml", mime: "text/vnd.wap.wml", desc: "无线标记语言文件", descEn: "Wireless Markup Language" },
  { ext: ".wmlc", mime: "application/vnd.wap.wmlc", desc: "编译的无线标记语言文件", descEn: "compiled WML" },
  { ext: ".wmls", mime: "text/vnd.wap.wmlscript", desc: "无线标记语言脚本文件", descEn: "WML script" },
  { ext: ".wmlsc", mime: "application/vnd.wap.wmlscriptc", desc: "编译的无线标记语言脚本文件", descEn: "compiled WML script" },
  { ext: ".wmp", mime: "video/x-ms-wmp", desc: "Windows媒体播放列表", descEn: "Windows Media playlist" },
  { ext: ".wmv", mime: "video/x-ms-wmv", desc: "Windows媒体视频文件", descEn: "Windows media video file" },
  { ext: ".wmx", mime: "video/x-ms-wmx", desc: "Windows媒体重定向文件", descEn: "Windows Media redirect" },
  { ext: ".wmz", mime: "application/x-ms-wmz", desc: "压缩Windows媒体文件", descEn: "compress Windows media file" },
  { ext: ".woff", mime: "application/font-woff", desc: "Web开放字体格式文件", descEn: "Web Open Font Format" },
  { ext: ".woff2", mime: "application/font-woff2", desc: "Web开放字体格式2文件", descEn: "Web Open Font Format 2" },
  { ext: ".wpl", mime: "application/vnd.ms-wpl", desc: "Windows播放列表文件", descEn: "Windows playlist" },
  { ext: ".wps", mime: "application/vnd.ms-works", desc: "Microsoft Works文档", descEn: "Microsoft Works document" },
  { ext: ".wri", mime: "application/x-mswrite", desc: "Windows Write文档", descEn: "Windows Write document" },
  { ext: ".wrl", mime: "x-world/x-vrml", desc: "虚拟现实建模语言文件", descEn: "VRML file" },
  { ext: ".wrz", mime: "x-world/x-vrml", desc: "压缩虚拟现实建模语言文件", descEn: "compressed VRML" },
  { ext: ".wsc", mime: "text/scriptlet", desc: "Windows脚本组件", descEn: "Windows Script Component" },
  { ext: ".wsdl", mime: "text/xml", desc: "Web服务描述语言文件", descEn: "WSDL file" },
  { ext: ".wvx", mime: "video/x-ms-wvx", desc: "Windows媒体视频重定向文件", descEn: "Windows Media Video redirect" },
  { ext: ".x", mime: "application/directx", desc: "DirectX文件", descEn: "DirectX file" },
  { ext: ".xaf", mime: "x-world/x-vrml", desc: "XAF文件", descEn: "XAF file" },
  { ext: ".xaml", mime: "application/xaml+xml", desc: "可扩展应用程序标记语言文件", descEn: "XAML file" },
  { ext: ".xap", mime: "application/x-silverlight-app", desc: "Silverlight应用程序包", descEn: "Silverlight application package" },
  { ext: ".xar", mime: "application/x-xar", desc: "XAR归档文件", descEn: "XAR archive" },
  { ext: ".xbap", mime: "application/x-ms-xbap", desc: "XAML浏览器应用程序", descEn: "XAML browser application" },
  { ext: ".xbd", mime: "application/vnd.adobe.xdp+xml", desc: "XBD文件", descEn: "XBD file" },
  { ext: ".xbm", mime: "image/x-xbitmap", desc: "X位图文件", descEn: "X bitmap file" },
  { ext: ".xdr", mime: "text/plain", desc: "XML数据精简文件", descEn: "XML data reduced file" },
  { ext: ".xht", mime: "application/xhtml+xml", desc: "XHTML文件", descEn: "XHTML file" },
  { ext: ".xhtml", mime: "application/xhtml+xml", desc: "XHTML文件", descEn: "XHTML file" },
  { ext: ".xla", mime: "application/vnd.ms-excel", desc: "Excel加载项", descEn: "Excel add-in" },
  { ext: ".xlam", mime: "application/vnd.ms-excel.addin.macroEnabled.12", desc: "启用宏的Excel加载项", descEn: "macro-enabled Excel add-in" },
  { ext: ".xlc", mime: "application/vnd.ms-excel", desc: "Microsoft Excel图表", descEn: "Microsoft Excel chart" },
  { ext: ".xld", mime: "application/vnd.ms-excel", desc: "Microsoft Excel对话框", descEn: "Excel dialog" },
  { ext: ".xlk", mime: "application/vnd.ms-excel", desc: "Excel备份文件", descEn: "Excel backup file" },
  { ext: ".xll", mime: "application/vnd.ms-excel", desc: "Excel加载项", descEn: "Excel add-in" },
  { ext: ".xlm", mime: "application/vnd.ms-excel", desc: "Excel宏", descEn: "Excel macro" },
  { ext: ".xls", mime: "application/vnd.ms-excel", desc: "Microsoft Excel工作簿", descEn: "Excel workbook" },
  { ext: ".xlsb", mime: "application/vnd.ms-excel.sheet.binary.macroEnabled.12", desc: "Microsoft Excel二进制工作簿", descEn: "Excel binary workbook" },
  { ext: ".xlsm", mime: "application/vnd.ms-excel.sheet.macroEnabled.12", desc: "启用宏的Microsoft Excel工作簿", descEn: "macro-enabled Microsoft Excel workbook" },
  { ext: ".xlsx", mime: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", desc: "Microsoft Excel工作簿", descEn: "Excel workbook" },
  { ext: ".xlt", mime: "application/vnd.ms-excel", desc: "Microsoft Excel模板", descEn: "Excel template" },
  { ext: ".xltm", mime: "application/vnd.ms-excel.template.macroEnabled.12", desc: "启用宏的Microsoft Excel模板", descEn: "macro-enabled Microsoft Excel template" },
  { ext: ".xltx", mime: "application/vnd.openxmlformats-officedocument.spreadsheetml.template", desc: "Microsoft Excel模板", descEn: "Excel template" },
  { ext: ".xlw", mime: "application/vnd.ms-excel", desc: "Microsoft Excel工作区", descEn: "Microsoft Excel workspace" },
  { ext: ".xml", mime: "text/xml", desc: "XML可扩展标记语言文件", descEn: "XML file" },
  { ext: ".xmp", mime: "application/octet-stream", desc: "XMP元数据文件", descEn: "XMP metadata file" },
  { ext: ".xmt", mime: "application/xml", desc: "XMT文件", descEn: "XMT file" },
  { ext: ".xof", mime: "x-world/x-vrml", desc: "XOF文件", descEn: "XOF file" },
  { ext: ".XOML", mime: "text/plain", desc: "XOML文件", descEn: "XOML file" },
  { ext: ".xpm", mime: "image/x-xpixmap", desc: "X像素图文件", descEn: "X pixmap file" },
  { ext: ".xps", mime: "application/vnd.ms-xpsdocument", desc: "XML纸张规范文件", descEn: "XML paper spec file" },
  { ext: ".xrb", mime: "application/xml", desc: "XRB文件", descEn: "XRB file" },
  { ext: ".xrm-ms", mime: "text/xml", desc: "XRM文件", descEn: "XRM file" },
  { ext: ".xsc", mime: "application/xml", desc: "XSC文件", descEn: "XSC file" },
  { ext: ".xsd", mime: "text/xml", desc: "XML架构定义文件", descEn: "XML schema definition file" },
  { ext: ".xsf", mime: "text/xml", desc: "XSF文件", descEn: "XSF file" },
  { ext: ".xsl", mime: "text/xml", desc: "可扩展样式表语言文件", descEn: "XSL file" },
  { ext: ".xslt", mime: "text/xml", desc: "XSL转换文件", descEn: "XSL transform" },
  { ext: ".xsn", mime: "application/octet-stream", desc: "InfoPath表单模板", descEn: "InfoPath form template" },
  { ext: ".xss", mime: "application/xml", desc: "XSS文件", descEn: "XSS file" },
  { ext: ".xspf", mime: "application/xspf+xml", desc: "XSPF播放列表文件", descEn: "XSPF playlist" },
  { ext: ".xtp", mime: "application/octet-stream", desc: "XTP文件", descEn: "XTP file" },
  { ext: ".xwd", mime: "image/x-xwindowdump", desc: "X窗口转储文件", descEn: "X window dump" },
  { ext: ".z", mime: "application/x-compress", desc: "compress压缩文件", descEn: "compress archive" },
  { ext: ".zip", mime: "application/zip", desc: "ZIP压缩文件", descEn: "ZIP archive" },
]

/**
 * 按扩展名推断 MIME 类型（API 客户端发请求时使用）。
 *
 * 🔴 与 `MIME_TYPES` 字典取值口径不同（`.js` / `.yaml` / `.csv` 等多处不一致），
 * 两者各自独立使用，不可混用。
 *
 * @param ext 扩展名，**带前导点**（如 `.png`），大小写不敏感
 * @returns MIME 类型；未匹配时兜底 `application/octet-stream`，故本函数**永不返回空**
 */
export function mimeForExtension(ext: string): string {
  const e = (ext || '').toLowerCase()
  switch (e) {
    // 文档类型
    case '.pdf':
      return 'application/pdf'
    case '.doc':
      return 'application/msword'
    case '.docx':
      return 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
    case '.xls':
      return 'application/vnd.ms-excel'
    case '.xlsx':
      return 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'
    case '.ppt':
      return 'application/vnd.ms-powerpoint'
    case '.pptx':
      return 'application/vnd.openxmlformats-officedocument.presentationml.presentation'
    case '.odt':
      return 'application/vnd.oasis.opendocument.text'
    case '.ods':
      return 'application/vnd.oasis.opendocument.spreadsheet'
    case '.odp':
      return 'application/vnd.oasis.opendocument.presentation'
    case '.rtf':
      return 'application/rtf'

    // 图片类型
    case '.jpg':
    case '.jpeg':
      return 'image/jpeg'
    case '.png':
      return 'image/png'
    case '.gif':
      return 'image/gif'
    case '.bmp':
      return 'image/bmp'
    case '.webp':
      return 'image/webp'
    case '.svg':
      return 'image/svg+xml'
    case '.ico':
      return 'image/x-icon'
    case '.tiff':
    case '.tif':
      return 'image/tiff'

    // 音频类型
    case '.mp3':
      return 'audio/mpeg'
    case '.wav':
      return 'audio/wav'
    case '.ogg':
      return 'audio/ogg'
    case '.m4a':
      return 'audio/mp4'
    case '.wma':
      return 'audio/x-ms-wma'
    case '.flac':
      return 'audio/flac'
    case '.aac':
      return 'audio/aac'

    // 视频类型
    case '.mp4':
      return 'video/mp4'
    case '.avi':
      return 'video/x-msvideo'
    case '.wmv':
      return 'video/x-ms-wmv'
    case '.flv':
      return 'video/x-flv'
    case '.mov':
      return 'video/quicktime'
    case '.mkv':
      return 'video/x-matroska'
    case '.webm':
      return 'video/webm'
    case '.m4v':
      return 'video/mp4'

    // 压缩文件
    case '.zip':
      return 'application/zip'
    case '.rar':
      return 'application/x-rar-compressed'
    case '.7z':
      return 'application/x-7z-compressed'
    case '.tar':
      return 'application/x-tar'
    case '.gz':
      return 'application/gzip'

    // 文本类型
    case '.txt':
      return 'text/plain'
    case '.csv':
      return 'text/csv'
    case '.xml':
      return 'application/xml'
    case '.json':
      return 'application/json'
    case '.html':
    case '.htm':
      return 'text/html'
    case '.css':
      return 'text/css'
    case '.js':
      return 'application/javascript'
    case '.md':
      return 'text/markdown'
    case '.yaml':
    case '.yml':
      return 'application/yaml'

    // 开发相关
    case '.java':
      return 'text/x-java-source'
    case '.py':
      return 'text/x-python'
    case '.cs':
      return 'text/x-csharp'
    case '.cpp':
    case '.c':
      return 'text/x-c'
    case '.h':
      return 'text/x-c'
    case '.sql':
      return 'application/sql'
    case '.php':
      return 'application/x-httpd-php'
    case '.rb':
      return 'application/x-ruby'

    // 字体
    case '.ttf':
      return 'font/ttf'
    case '.otf':
      return 'font/otf'
    case '.woff':
      return 'font/woff'
    case '.woff2':
      return 'font/woff2'
    case '.eot':
      return 'application/vnd.ms-fontobject'

    // 其他常见类型
    case '.exe':
    case '.dll':
      return 'application/x-msdownload'
    case '.iso':
      return 'application/x-iso9660-image'
    case '.apk':
      return 'application/vnd.android.package-archive'
    case '.swf':
      return 'application/x-shockwave-flash'

    // 默认二进制流
    default:
      return 'application/octet-stream'
  }
}
