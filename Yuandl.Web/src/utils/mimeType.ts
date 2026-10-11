/**
 * MIME 类型字典 —— 转录自旧工程 `Yuandl.Common/Helper/MimeTypeHelper.cs`
 * （扩展名 → MIME 类型 + 中文描述，约 623 条，保持旧版插入顺序）。
 */

export interface MimeTypeItem {
  ext: string
  mime: string
  desc: string
}

export const MIME_TYPES: MimeTypeItem[] = [
  { ext: ".323", mime: "text/h323", desc: "H.323多媒体通信协议文件" },
  { ext: ".3g2", mime: "video/3gpp2", desc: "第三代合作伙伴项目视频文件" },
  { ext: ".3gp", mime: "video/3gpp", desc: "第三代合作伙伴项目视频文件" },
  { ext: ".3gp2", mime: "video/3gpp2", desc: "第三代合作伙伴项目视频文件" },
  { ext: ".3gpp", mime: "video/3gpp", desc: "第三代合作伙伴项目视频文件" },
  { ext: ".7z", mime: "application/x-7z-compressed", desc: "7-Zip压缩文件" },
  { ext: ".aa", mime: "audio/audible", desc: "Audible有声书文件" },
  { ext: ".AAC", mime: "audio/aac", desc: "高级音频编码文件" },
  { ext: ".aaf", mime: "application/octet-stream", desc: "高级制作格式文件" },
  { ext: ".aax", mime: "audio/vnd.audible.aax", desc: "Audible有声书文件" },
  { ext: ".ac3", mime: "audio/ac3", desc: "AC3音频文件" },
  { ext: ".aca", mime: "application/octet-stream", desc: "Microsoft Access加载项" },
  { ext: ".accda", mime: "application/msaccess.addin", desc: "Microsoft Access加载项" },
  { ext: ".accdb", mime: "application/msaccess", desc: "Microsoft Access数据库" },
  { ext: ".accdc", mime: "application/msaccess.cab", desc: "Microsoft Access CAB文件" },
  { ext: ".accde", mime: "application/msaccess", desc: "Microsoft Access执行文件" },
  { ext: ".accdr", mime: "application/msaccess.runtime", desc: "Microsoft Access运行时文件" },
  { ext: ".accdt", mime: "application/msaccess", desc: "Microsoft Access数据库模板" },
  { ext: ".accdw", mime: "application/msaccess.webapplication", desc: "Microsoft Access Web应用程序" },
  { ext: ".accft", mime: "application/msaccess.ftemplate", desc: "Microsoft Access文件模板" },
  { ext: ".acx", mime: "application/internet-property-stream", desc: "Internet属性流文件" },
  { ext: ".AddIn", mime: "text/xml", desc: "加载项文件" },
  { ext: ".ade", mime: "application/msaccess", desc: "Microsoft Access项目扩展" },
  { ext: ".adobebridge", mime: "application/x-bridge-url", desc: "Adobe Bridge URL文件" },
  { ext: ".adp", mime: "application/msaccess", desc: "Microsoft Access项目" },
  { ext: ".ADT", mime: "audio/vnd.dlna.adts", desc: "DLNA ADTS音频文件" },
  { ext: ".ADTS", mime: "audio/aac", desc: "AAC音频数据传输流" },
  { ext: ".afm", mime: "application/octet-stream", desc: "Adobe字体度量文件" },
  { ext: ".ai", mime: "application/postscript", desc: "Adobe Illustrator文件" },
  { ext: ".aif", mime: "audio/aiff", desc: "音频交换文件格式" },
  { ext: ".aifc", mime: "audio/aiff", desc: "音频交换文件格式" },
  { ext: ".aiff", mime: "audio/aiff", desc: "音频交换文件格式" },
  { ext: ".air", mime: "application/vnd.adobe.air-application-installer-package+zip", desc: "Adobe AIR应用程序" },
  { ext: ".amc", mime: "application/mpeg", desc: "MPEG文件" },
  { ext: ".anx", mime: "application/annodex", desc: "Annodex多媒体文件" },
  { ext: ".apk", mime: "application/vnd.android.package-archive", desc: "Android应用包" },
  { ext: ".apng", mime: "image/apng", desc: "动画PNG文件" },
  { ext: ".application", mime: "application/x-ms-application", desc: "ClickOnce应用程序" },
  { ext: ".art", mime: "image/x-jg", desc: "ART图像文件" },
  { ext: ".asa", mime: "application/xml", desc: "ASP应用程序文件" },
  { ext: ".asax", mime: "application/xml", desc: "ASP.NET应用程序文件" },
  { ext: ".ascx", mime: "application/xml", desc: "ASP.NET用户控件" },
  { ext: ".asd", mime: "application/octet-stream", desc: "自动恢复文件" },
  { ext: ".asf", mime: "video/x-ms-asf", desc: "高级系统格式视频文件" },
  { ext: ".ashx", mime: "application/xml", desc: "ASP.NET处理程序" },
  { ext: ".asi", mime: "application/octet-stream", desc: "系统输入文件" },
  { ext: ".asm", mime: "text/plain", desc: "汇编语言源代码文件" },
  { ext: ".asmx", mime: "application/xml", desc: "ASP.NET Web服务" },
  { ext: ".aspx", mime: "application/xml", desc: "ASP.NET网页" },
  { ext: ".asr", mime: "video/x-ms-asf", desc: "高级系统格式视频文件" },
  { ext: ".asx", mime: "video/x-ms-asf", desc: "高级系统格式视频文件" },
  { ext: ".atom", mime: "application/atom+xml", desc: "Atom订阅源文件" },
  { ext: ".au", mime: "audio/basic", desc: "AU音频文件" },
  { ext: ".avci", mime: "image/avci", desc: "AVCI图像文件" },
  { ext: ".avcs", mime: "image/avcs", desc: "AVCS图像文件" },
  { ext: ".avi", mime: "video/x-msvideo", desc: "音频视频交错文件" },
  { ext: ".avif", mime: "image/avif", desc: "AVIF图像文件" },
  { ext: ".avifs", mime: "image/avif-sequence", desc: "AVIF序列图像文件" },
  { ext: ".axa", mime: "audio/annodex", desc: "Annodex音频文件" },
  { ext: ".axs", mime: "application/olescript", desc: "OLE脚本文件" },
  { ext: ".axv", mime: "video/annodex", desc: "Annodex视频文件" },
  { ext: ".bas", mime: "text/plain", desc: "Visual Basic源代码文件" },
  { ext: ".bcpio", mime: "application/x-bcpio", desc: "BCPIO归档文件" },
  { ext: ".bin", mime: "application/octet-stream", desc: "二进制文件" },
  { ext: ".bmp", mime: "image/bmp", desc: "位图图像文件" },
  { ext: ".c", mime: "text/plain", desc: "C/C++源代码文件" },
  { ext: ".cab", mime: "application/octet-stream", desc: "Cabinet压缩文件" },
  { ext: ".caf", mime: "audio/x-caf", desc: "Core音频格式文件" },
  { ext: ".calx", mime: "application/vnd.ms-office.calx", desc: "Microsoft Office Excel加载项" },
  { ext: ".cat", mime: "application/vnd.ms-pki.seccat", desc: "安全目录文件" },
  { ext: ".cc", mime: "text/plain", desc: "C/C++源代码文件" },
  { ext: ".cd", mime: "text/plain", desc: "Visual Basic类模块" },
  { ext: ".cdda", mime: "audio/aiff", desc: "音频交换文件格式" },
  { ext: ".cdf", mime: "application/x-cdf", desc: "频道定义格式文件" },
  { ext: ".cer", mime: "application/x-x509-ca-cert", desc: "数字证书文件" },
  { ext: ".cfg", mime: "text/plain", desc: "配置文件" },
  { ext: ".chm", mime: "application/octet-stream", desc: "编译的HTML帮助文件" },
  { ext: ".class", mime: "application/x-java-applet", desc: "Java类文件" },
  { ext: ".clp", mime: "application/x-msclip", desc: "剪贴板文件" },
  { ext: ".cmd", mime: "text/plain", desc: "批处理脚本文件" },
  { ext: ".cmx", mime: "image/x-cmx", desc: "Corel交换图像文件" },
  { ext: ".cnf", mime: "text/plain", desc: "配置文件" },
  { ext: ".cod", mime: "image/cis-cod", desc: "CIS编码文件" },
  { ext: ".config", mime: "application/xml", desc: "配置文件" },
  { ext: ".contact", mime: "text/x-ms-contact", desc: "Windows联系人文件" },
  { ext: ".coverage", mime: "application/xml", desc: "代码覆盖率文件" },
  { ext: ".cpio", mime: "application/x-cpio", desc: "CPIO归档文件" },
  { ext: ".cpp", mime: "text/plain", desc: "C/C++源代码文件" },
  { ext: ".crd", mime: "application/x-mscardfile", desc: "Windows卡片文件" },
  { ext: ".crl", mime: "application/pkix-crl", desc: "证书吊销列表" },
  { ext: ".crt", mime: "application/x-x509-ca-cert", desc: "数字证书文件" },
  { ext: ".cs", mime: "text/plain", desc: "C#源代码文件" },
  { ext: ".csdproj", mime: "text/plain", desc: "C#项目文件" },
  { ext: ".csh", mime: "application/x-csh", desc: "C Shell脚本" },
  { ext: ".csproj", mime: "text/plain", desc: "C#项目文件" },
  { ext: ".css", mime: "text/css", desc: "层叠样式表文件" },
  { ext: ".csv", mime: "text/csv", desc: "逗号分隔值文件" },
  { ext: ".cur", mime: "application/octet-stream", desc: "光标文件" },
  { ext: ".czx", mime: "application/x-czx", desc: "CZX文件" },
  { ext: ".cxx", mime: "text/plain", desc: "C/C++源代码文件" },
  { ext: ".dat", mime: "application/octet-stream", desc: "数据文件" },
  { ext: ".datasource", mime: "application/xml", desc: "数据源文件" },
  { ext: ".dbproj", mime: "text/plain", desc: "数据库项目文件" },
  { ext: ".dcr", mime: "application/x-director", desc: "Shockwave Director文件" },
  { ext: ".def", mime: "text/plain", desc: "模块定义文件" },
  { ext: ".deploy", mime: "application/octet-stream", desc: "ClickOnce部署清单" },
  { ext: ".der", mime: "application/x-x509-ca-cert", desc: "数字证书文件" },
  { ext: ".dgml", mime: "application/xml", desc: "有向图标记语言文件" },
  { ext: ".dib", mime: "image/bmp", desc: "设备无关位图文件" },
  { ext: ".dif", mime: "video/x-dv", desc: "数字视频文件" },
  { ext: ".dir", mime: "application/x-director", desc: "Shockwave Director文件" },
  { ext: ".disco", mime: "text/xml", desc: "Web服务发现文件" },
  { ext: ".divx", mime: "video/divx", desc: "DivX视频文件" },
  { ext: ".dll", mime: "application/x-msdownload", desc: "动态链接库文件" },
  { ext: ".dll.config", mime: "text/xml", desc: "DLL配置文件" },
  { ext: ".dlm", mime: "text/dlm", desc: "下载管理器文件" },
  { ext: ".doc", mime: "application/msword", desc: "Microsoft Word文档" },
  { ext: ".docm", mime: "application/vnd.ms-word.document.macroEnabled.12", desc: "启用宏的Microsoft Word文档" },
  { ext: ".docx", mime: "application/vnd.openxmlformats-officedocument.wordprocessingml.document", desc: "Microsoft Word文档" },
  { ext: ".dot", mime: "application/msword", desc: "Microsoft Word模板" },
  { ext: ".dotm", mime: "application/vnd.ms-word.template.macroEnabled.12", desc: "启用宏的Microsoft Word模板" },
  { ext: ".dotx", mime: "application/vnd.openxmlformats-officedocument.wordprocessingml.template", desc: "Microsoft Word模板" },
  { ext: ".dsp", mime: "application/octet-stream", desc: "Visual Studio项目文件" },
  { ext: ".dsw", mime: "text/plain", desc: "Visual Studio工作区文件" },
  { ext: ".dtd", mime: "text/xml", desc: "文档类型定义文件" },
  { ext: ".dtsConfig", mime: "text/xml", desc: "SSIS配置文件" },
  { ext: ".dv", mime: "video/x-dv", desc: "数字视频文件" },
  { ext: ".dvi", mime: "application/x-dvi", desc: "设备无关文件" },
  { ext: ".dwf", mime: "drawing/x-dwf", desc: "设计Web格式文件" },
  { ext: ".dwg", mime: "application/acad", desc: "AutoCAD绘图文件" },
  { ext: ".dwp", mime: "application/octet-stream", desc: "设计Web部件文件" },
  { ext: ".dxf", mime: "application/x-dxf", desc: "AutoCAD交换文件" },
  { ext: ".dxr", mime: "application/x-director", desc: "Shockwave Director文件" },
  { ext: ".eml", mime: "message/rfc822", desc: "电子邮件消息" },
  { ext: ".emf", mime: "image/emf", desc: "增强型图元文件" },
  { ext: ".emz", mime: "application/octet-stream", desc: "压缩增强型图元文件" },
  { ext: ".eot", mime: "application/vnd.ms-fontobject", desc: "嵌入式OpenType字体文件" },
  { ext: ".eps", mime: "application/postscript", desc: "封装PostScript文件" },
  { ext: ".es", mime: "application/ecmascript", desc: "ECMAScript文件" },
  { ext: ".etl", mime: "application/etl", desc: "事件跟踪日志文件" },
  { ext: ".etx", mime: "text/x-setext", desc: "设置文本文件" },
  { ext: ".evy", mime: "application/envoy", desc: "Envoy文件" },
  { ext: ".exe", mime: "application/vnd.microsoft.portable-executable", desc: "可执行文件" },
  { ext: ".exe.config", mime: "text/xml", desc: "可执行文件配置" },
  { ext: ".f4v", mime: "video/mp4", desc: "Flash MP4视频文件" },
  { ext: ".fdf", mime: "application/vnd.fdf", desc: "表单数据格式文件" },
  { ext: ".fif", mime: "application/fractals", desc: "分形图像格式文件" },
  { ext: ".filters", mime: "application/xml", desc: "筛选器文件" },
  { ext: ".fla", mime: "application/octet-stream", desc: "Flash源文件" },
  { ext: ".flac", mime: "audio/flac", desc: "无损音频编解码器文件" },
  { ext: ".flr", mime: "x-world/x-vrml", desc: "虚拟现实建模语言文件" },
  { ext: ".flv", mime: "video/x-flv", desc: "Flash视频文件" },
  { ext: ".fsscript", mime: "application/fsharp-script", desc: "F#脚本文件" },
  { ext: ".fsx", mime: "application/fsharp-script", desc: "F#脚本文件" },
  { ext: ".generictest", mime: "application/xml", desc: "通用测试文件" },
  { ext: ".geojson", mime: "application/geo+json", desc: "地理JSON文件" },
  { ext: ".gif", mime: "image/gif", desc: "图形交换格式文件" },
  { ext: ".gpx", mime: "application/gpx+xml", desc: "GPS交换格式文件" },
  { ext: ".group", mime: "text/x-ms-group", desc: "Windows组文件" },
  { ext: ".gsm", mime: "audio/x-gsm", desc: "GSM音频文件" },
  { ext: ".gtar", mime: "application/x-gtar", desc: "GNU tar归档文件" },
  { ext: ".gz", mime: "application/x-gzip", desc: "GNU压缩文件" },
  { ext: ".h", mime: "text/plain", desc: "C/C++源代码文件" },
  { ext: ".hdf", mime: "application/x-hdf", desc: "分层数据格式文件" },
  { ext: ".hdml", mime: "text/x-hdml", desc: "手持设备标记语言文件" },
  { ext: ".heic", mime: "image/heic", desc: "高效图像容器文件" },
  { ext: ".heics", mime: "image/heic-sequence", desc: "高效图像容器序列文件" },
  { ext: ".heif", mime: "image/heif", desc: "高效图像容器文件" },
  { ext: ".heifs", mime: "image/heif-sequence", desc: "高效图像容器序列文件" },
  { ext: ".hhc", mime: "application/x-oleobject", desc: "HTML帮助目录文件" },
  { ext: ".hhk", mime: "application/octet-stream", desc: "HTML帮助索引文件" },
  { ext: ".hhp", mime: "application/octet-stream", desc: "HTML帮助项目文件" },
  { ext: ".hlp", mime: "application/winhlp", desc: "Windows帮助文件" },
  { ext: ".hpp", mime: "text/plain", desc: "C/C++源代码文件" },
  { ext: ".hqx", mime: "application/mac-binhex40", desc: "BinHex编码文件" },
  { ext: ".hta", mime: "application/hta", desc: "HTML应用程序" },
  { ext: ".htc", mime: "text/x-component", desc: "HTML组件" },
  { ext: ".htm", mime: "text/html", desc: "HTML超文本标记语言文件" },
  { ext: ".html", mime: "text/html", desc: "HTML超文本标记语言文件" },
  { ext: ".htt", mime: "text/webviewhtml", desc: "超文本模板文件" },
  { ext: ".hxa", mime: "application/xml", desc: "帮助文件" },
  { ext: ".hxc", mime: "application/xml", desc: "帮助文件" },
  { ext: ".hxd", mime: "application/octet-stream", desc: "帮助文件" },
  { ext: ".hxe", mime: "application/xml", desc: "帮助文件" },
  { ext: ".hxf", mime: "application/xml", desc: "帮助文件" },
  { ext: ".hxh", mime: "application/octet-stream", desc: "帮助文件" },
  { ext: ".hxi", mime: "application/octet-stream", desc: "帮助文件" },
  { ext: ".hxk", mime: "application/xml", desc: "帮助文件" },
  { ext: ".hxq", mime: "application/octet-stream", desc: "帮助文件" },
  { ext: ".hxr", mime: "application/octet-stream", desc: "帮助文件" },
  { ext: ".hxs", mime: "application/octet-stream", desc: "帮助文件" },
  { ext: ".hxt", mime: "text/html", desc: "帮助文件" },
  { ext: ".hxv", mime: "application/xml", desc: "帮助文件" },
  { ext: ".hxw", mime: "application/octet-stream", desc: "帮助文件" },
  { ext: ".hxx", mime: "text/plain", desc: "C/C++源代码文件" },
  { ext: ".i", mime: "text/plain", desc: "C预处理器输出文件" },
  { ext: ".ical", mime: "text/calendar", desc: "iCalendar日历文件" },
  { ext: ".icalendar", mime: "text/calendar", desc: "iCalendar日历文件" },
  { ext: ".ico", mime: "image/x-icon", desc: "图标文件" },
  { ext: ".ics", mime: "text/calendar", desc: "iCalendar日历文件" },
  { ext: ".idl", mime: "text/plain", desc: "接口定义语言文件" },
  { ext: ".ief", mime: "image/ief", desc: "图像交换格式文件" },
  { ext: ".ifb", mime: "text/calendar", desc: "iCalendar忙闲文件" },
  { ext: ".iii", mime: "application/x-iphone", desc: "iPhone应用程序文件" },
  { ext: ".inc", mime: "text/plain", desc: "包含文件" },
  { ext: ".inf", mime: "application/octet-stream", desc: "安装信息文件" },
  { ext: ".ini", mime: "text/plain", desc: "INI配置文件" },
  { ext: ".inl", mime: "text/plain", desc: "C/C++源代码文件" },
  { ext: ".ins", mime: "application/x-internet-signup", desc: "Internet安装程序" },
  { ext: ".ipa", mime: "application/x-itunes-ipa", desc: "iOS应用包" },
  { ext: ".ipg", mime: "application/x-itunes-ipg", desc: "iPhone游戏文件" },
  { ext: ".ipproj", mime: "text/plain", desc: "安装项目文件" },
  { ext: ".ipsw", mime: "application/x-itunes-ipsw", desc: "iPhone软件文件" },
  { ext: ".iqy", mime: "text/x-ms-iqy", desc: "Internet查询文件" },
  { ext: ".isp", mime: "application/x-internet-signup", desc: "Internet安装程序" },
  { ext: ".isma", mime: "application/octet-stream", desc: "ISMA媒体文件" },
  { ext: ".ismv", mime: "application/octet-stream", desc: "ISMA媒体文件" },
  { ext: ".ite", mime: "application/x-itunes-ite", desc: "iPhone电子书文件" },
  { ext: ".itlp", mime: "application/x-itunes-itlp", desc: "iPhone电子书文件" },
  { ext: ".itms", mime: "application/x-itunes-itms", desc: "iTunes音乐商店文件" },
  { ext: ".itpc", mime: "application/x-itunes-itpc", desc: "iTunes播客文件" },
  { ext: ".IVF", mime: "video/x-ivf", desc: "Indeo视频文件" },
  { ext: ".jar", mime: "application/java-archive", desc: "Java归档文件" },
  { ext: ".java", mime: "application/octet-stream", desc: "Java源代码文件" },
  { ext: ".jck", mime: "application/liquidmotion", desc: "Liquid Motion文件" },
  { ext: ".jcz", mime: "application/liquidmotion", desc: "Liquid Motion文件" },
  { ext: ".jfif", mime: "image/pjpeg", desc: "JPEG文件交换格式" },
  { ext: ".jnlp", mime: "application/x-java-jnlp-file", desc: "Java网络启动协议文件" },
  { ext: ".jpb", mime: "application/octet-stream", desc: "JPEG位图文件" },
  { ext: ".jpe", mime: "image/jpeg", desc: "JPEG图像文件" },
  { ext: ".jpeg", mime: "image/jpeg", desc: "JPEG图像文件" },
  { ext: ".jpg", mime: "image/jpeg", desc: "JPEG图像文件" },
  { ext: ".js", mime: "application/javascript", desc: "JavaScript脚本文件" },
  { ext: ".json", mime: "application/json", desc: "JavaScript对象表示法文件" },
  { ext: ".jsx", mime: "text/jscript", desc: "React JSX文件" },
  { ext: ".jsxbin", mime: "text/plain", desc: "JavaScript二进制文件" },
  { ext: ".key", mime: "application/vnd.apple.keynote", desc: "Apple Keynote演示文稿" },
  { ext: ".latex", mime: "application/x-latex", desc: "LaTeX文档" },
  { ext: ".library-ms", mime: "application/windows-library+xml", desc: "Windows库文件" },
  { ext: ".lit", mime: "application/x-ms-reader", desc: "Microsoft Reader电子书" },
  { ext: ".loadtest", mime: "application/xml", desc: "负载测试文件" },
  { ext: ".lpk", mime: "application/octet-stream", desc: "许可证包文件" },
  { ext: ".lsf", mime: "video/x-la-asf", desc: "LaASF文件" },
  { ext: ".lst", mime: "text/plain", desc: "列表文件" },
  { ext: ".lsx", mime: "video/x-la-asf", desc: "LaASF文件" },
  { ext: ".lzh", mime: "application/octet-stream", desc: "LHA压缩文件" },
  { ext: ".m13", mime: "application/x-msmediaview", desc: "Windows多媒体文件" },
  { ext: ".m14", mime: "application/x-msmediaview", desc: "Windows多媒体文件" },
  { ext: ".m1v", mime: "video/mpeg", desc: "MPEG视频文件" },
  { ext: ".m2t", mime: "video/vnd.dlna.mpeg-tts", desc: "MPEG传输流视频文件" },
  { ext: ".m2ts", mime: "video/vnd.dlna.mpeg-tts", desc: "MPEG传输流视频文件" },
  { ext: ".m2v", mime: "video/mpeg", desc: "MPEG视频文件" },
  { ext: ".m3u", mime: "audio/x-mpegurl", desc: "M3U播放列表文件" },
  { ext: ".m3u8", mime: "audio/x-mpegurl", desc: "M3U播放列表文件" },
  { ext: ".m4a", mime: "audio/m4a", desc: "MPEG-4音频文件" },
  { ext: ".m4b", mime: "audio/m4b", desc: "MPEG-4有声书文件" },
  { ext: ".m4p", mime: "audio/m4p", desc: "MPEG-4受保护音频文件" },
  { ext: ".m4r", mime: "audio/x-m4r", desc: "iPhone铃声文件" },
  { ext: ".m4v", mime: "video/x-m4v", desc: "MPEG-4视频文件" },
  { ext: ".mac", mime: "image/x-macpaint", desc: "MacPaint图像文件" },
  { ext: ".mak", mime: "text/plain", desc: "Makefile文件" },
  { ext: ".man", mime: "application/x-troff-man", desc: "手册页文件" },
  { ext: ".manifest", mime: "application/x-ms-manifest", desc: "应用程序清单文件" },
  { ext: ".map", mime: "text/plain", desc: "映射文件" },
  { ext: ".master", mime: "application/xml", desc: "主文件" },
  { ext: ".mbox", mime: "application/mbox", desc: "邮箱文件" },
  { ext: ".mda", mime: "application/msaccess", desc: "Microsoft Access加载项" },
  { ext: ".mdb", mime: "application/x-msaccess", desc: "Microsoft Access数据库" },
  { ext: ".mde", mime: "application/msaccess", desc: "Microsoft Access执行文件" },
  { ext: ".mdp", mime: "application/octet-stream", desc: "Microsoft Access项目" },
  { ext: ".me", mime: "application/x-troff-me", desc: "TROFF宏文件" },
  { ext: ".mfp", mime: "application/x-shockwave-flash", desc: "Macromedia Flash Paper文件" },
  { ext: ".mht", mime: "message/rfc822", desc: "MIME HTML文件" },
  { ext: ".mhtml", mime: "message/rfc822", desc: "MIME HTML文件" },
  { ext: ".mid", mime: "audio/mid", desc: "MIDI音频文件" },
  { ext: ".midi", mime: "audio/mid", desc: "MIDI音频文件" },
  { ext: ".mix", mime: "application/octet-stream", desc: "混合文件" },
  { ext: ".mk", mime: "text/plain", desc: "Makefile文件" },
  { ext: ".mk3d", mime: "video/x-matroska-3d", desc: "3D Matroska视频文件" },
  { ext: ".mka", mime: "audio/x-matroska", desc: "Matroska音频文件" },
  { ext: ".mkv", mime: "video/x-matroska", desc: "Matroska视频文件" },
  { ext: ".mmf", mime: "application/x-smaf", desc: "合成音乐移动应用文件" },
  { ext: ".mno", mime: "text/xml", desc: "管理对象文件" },
  { ext: ".mny", mime: "application/x-msmoney", desc: "Microsoft Money文件" },
  { ext: ".mod", mime: "video/mpeg", desc: "MPEG音频文件" },
  { ext: ".mov", mime: "video/quicktime", desc: "QuickTime视频文件" },
  { ext: ".movie", mime: "video/x-sgi-movie", desc: "QuickTime电影文件" },
  { ext: ".mp2", mime: "video/mpeg", desc: "MPEG视频文件" },
  { ext: ".mp2v", mime: "video/mpeg", desc: "MPEG视频文件" },
  { ext: ".mp3", mime: "audio/mpeg", desc: "MPEG音频层3文件" },
  { ext: ".mp4", mime: "video/mp4", desc: "MPEG-4视频文件" },
  { ext: ".mp4v", mime: "video/mp4", desc: "MPEG-4视频文件" },
  { ext: ".mpa", mime: "video/mpeg", desc: "MPEG音频文件" },
  { ext: ".mpe", mime: "video/mpeg", desc: "MPEG视频文件" },
  { ext: ".mpeg", mime: "video/mpeg", desc: "MPEG视频文件" },
  { ext: ".mpf", mime: "application/vnd.ms-mediapackage", desc: "Microsoft媒体包文件" },
  { ext: ".mpg", mime: "video/mpeg", desc: "MPEG视频文件" },
  { ext: ".mpp", mime: "application/vnd.ms-project", desc: "Microsoft Project文件" },
  { ext: ".mpv2", mime: "video/mpeg", desc: "MPEG视频文件" },
  { ext: ".mqv", mime: "video/quicktime", desc: "QuickTime视频文件" },
  { ext: ".ms", mime: "application/x-troff-ms", desc: "TROFF宏文件" },
  { ext: ".msg", mime: "application/vnd.ms-outlook", desc: "Outlook消息文件" },
  { ext: ".msi", mime: "application/octet-stream", desc: "Windows安装程序" },
  { ext: ".mso", mime: "application/octet-stream", desc: "Microsoft Office文件" },
  { ext: ".mts", mime: "video/vnd.dlna.mpeg-tts", desc: "MPEG传输流视频文件" },
  { ext: ".mtx", mime: "application/xml", desc: "XML文件" },
  { ext: ".mvb", mime: "application/x-msmediaview", desc: "Windows多媒体文件" },
  { ext: ".mvc", mime: "application/x-miva-compiled", desc: "Miva编译文件" },
  { ext: ".mxf", mime: "application/mxf", desc: "Material Exchange Format文件" },
  { ext: ".mxp", mime: "application/x-mmxp", desc: "Macromedia扩展包" },
  { ext: ".nc", mime: "application/x-netcdf", desc: "网络通用数据格式文件" },
  { ext: ".nsc", mime: "video/x-ms-asf", desc: "NetShow频道文件" },
  { ext: ".numbers", mime: "application/vnd.apple.numbers", desc: "Apple Numbers电子表格" },
  { ext: ".nws", mime: "message/rfc822", desc: "Outlook新闻文件" },
  { ext: ".ocx", mime: "application/octet-stream", desc: "ActiveX控件" },
  { ext: ".oda", mime: "application/oda", desc: "ODA文档" },
  { ext: ".odb", mime: "application/vnd.oasis.opendocument.database", desc: "OpenDocument数据库" },
  { ext: ".odc", mime: "application/vnd.oasis.opendocument.chart", desc: "OpenDocument图表" },
  { ext: ".odf", mime: "application/vnd.oasis.opendocument.formula", desc: "OpenDocument公式" },
  { ext: ".odg", mime: "application/vnd.oasis.opendocument.graphics", desc: "OpenDocument图形" },
  { ext: ".odh", mime: "text/plain", desc: "OpenDocument帮助文件" },
  { ext: ".odi", mime: "application/vnd.oasis.opendocument.image", desc: "OpenDocument图像" },
  { ext: ".odl", mime: "text/plain", desc: "OpenDocument列表文件" },
  { ext: ".odm", mime: "application/vnd.oasis.opendocument.text-master", desc: "OpenDocument主文档" },
  { ext: ".odp", mime: "application/vnd.oasis.opendocument.presentation", desc: "OpenDocument演示文稿" },
  { ext: ".ods", mime: "application/vnd.oasis.opendocument.spreadsheet", desc: "OpenDocument电子表格" },
  { ext: ".odt", mime: "application/vnd.oasis.opendocument.text", desc: "OpenDocument文本文档" },
  { ext: ".oga", mime: "audio/ogg", desc: "Ogg音频文件" },
  { ext: ".ogg", mime: "audio/ogg", desc: "Ogg音频文件" },
  { ext: ".ogv", mime: "video/ogg", desc: "Ogg视频文件" },
  { ext: ".ogx", mime: "application/ogg", desc: "Ogg多媒体文件" },
  { ext: ".one", mime: "application/onenote", desc: "Microsoft OneNote文件" },
  { ext: ".onea", mime: "application/onenote", desc: "Microsoft OneNote文件" },
  { ext: ".onepkg", mime: "application/onenote", desc: "Microsoft OneNote包文件" },
  { ext: ".onetmp", mime: "application/onenote", desc: "Microsoft OneNote临时文件" },
  { ext: ".onetoc", mime: "application/onenote", desc: "Microsoft OneNote目录文件" },
  { ext: ".onetoc2", mime: "application/onenote", desc: "Microsoft OneNote目录文件" },
  { ext: ".opus", mime: "audio/ogg", desc: "Opus音频文件" },
  { ext: ".orderedtest", mime: "application/xml", desc: "有序测试文件" },
  { ext: ".osdx", mime: "application/opensearchdescription+xml", desc: "OpenSearch描述文件" },
  { ext: ".otf", mime: "application/font-sfnt", desc: "OpenType字体文件" },
  { ext: ".otg", mime: "application/vnd.oasis.opendocument.graphics-template", desc: "OpenDocument图形模板" },
  { ext: ".oth", mime: "application/vnd.oasis.opendocument.text-web", desc: "OpenDocument Web文档" },
  { ext: ".otp", mime: "application/vnd.oasis.opendocument.presentation-template", desc: "OpenDocument演示文稿模板" },
  { ext: ".ots", mime: "application/vnd.oasis.opendocument.spreadsheet-template", desc: "OpenDocument电子表格模板" },
  { ext: ".ott", mime: "application/vnd.oasis.opendocument.text-template", desc: "OpenDocument文本文档模板" },
  { ext: ".oxps", mime: "application/oxps", desc: "OpenXML纸张规范文件" },
  { ext: ".oxt", mime: "application/vnd.openofficeorg.extension", desc: "OpenOffice扩展" },
  { ext: ".p10", mime: "application/pkcs10", desc: "PKCS#10证书请求" },
  { ext: ".p12", mime: "application/x-pkcs12", desc: "PKCS#12证书文件" },
  { ext: ".p7b", mime: "application/x-pkcs7-certificates", desc: "PKCS#7证书文件" },
  { ext: ".p7c", mime: "application/pkcs7-mime", desc: "PKCS#7加密消息" },
  { ext: ".p7m", mime: "application/pkcs7-mime", desc: "PKCS#7加密消息" },
  { ext: ".p7r", mime: "application/x-pkcs7-certreqresp", desc: "PKCS#7证书请求" },
  { ext: ".p7s", mime: "application/pkcs7-signature", desc: "PKCS#7数字签名" },
  { ext: ".pages", mime: "application/vnd.apple.pages", desc: "Apple Pages文档" },
  { ext: ".pbm", mime: "image/x-portable-bitmap", desc: "便携式位图文件" },
  { ext: ".pcast", mime: "application/x-podcast", desc: "播客文件" },
  { ext: ".pct", mime: "image/pict", desc: "PICT图像文件" },
  { ext: ".pcx", mime: "application/octet-stream", desc: "PCX图像文件" },
  { ext: ".pcz", mime: "application/octet-stream", desc: "PCZ文件" },
  { ext: ".pdf", mime: "application/pdf", desc: "便携式文档格式文件" },
  { ext: ".pfb", mime: "application/octet-stream", desc: "打印机字体二进制文件" },
  { ext: ".pfm", mime: "application/octet-stream", desc: "打印机字体度量文件" },
  { ext: ".pfx", mime: "application/x-pkcs12", desc: "PKCS#12证书文件" },
  { ext: ".pgm", mime: "image/x-portable-graymap", desc: "便携式灰度图文件" },
  { ext: ".pic", mime: "image/pict", desc: "PICT图像文件" },
  { ext: ".pict", mime: "image/pict", desc: "PICT图像文件" },
  { ext: ".pkgdef", mime: "text/plain", desc: "包定义文件" },
  { ext: ".pkgundef", mime: "text/plain", desc: "包未定义文件" },
  { ext: ".pko", mime: "application/vnd.ms-pki.pko", desc: "公钥对象文件" },
  { ext: ".pls", mime: "audio/scpls", desc: "播放列表文件" },
  { ext: ".pma", mime: "application/x-perfmon", desc: "Perforce管理文件" },
  { ext: ".pmc", mime: "application/x-perfmon", desc: "Perforce管理文件" },
  { ext: ".pml", mime: "application/x-perfmon", desc: "Perforce管理文件" },
  { ext: ".pmr", mime: "application/x-perfmon", desc: "Perforce管理文件" },
  { ext: ".pmw", mime: "application/x-perfmon", desc: "Perforce管理文件" },
  { ext: ".png", mime: "image/png", desc: "便携式网络图形文件" },
  { ext: ".pnm", mime: "image/x-portable-anymap", desc: "便携式任意映射文件" },
  { ext: ".pnt", mime: "image/x-macpaint", desc: "MacPaint图像文件" },
  { ext: ".pntg", mime: "image/x-macpaint", desc: "MacPaint图像文件" },
  { ext: ".pnz", mime: "image/png", desc: "便携式网络图形文件" },
  { ext: ".pot", mime: "application/vnd.ms-powerpoint", desc: "Microsoft PowerPoint模板" },
  { ext: ".potm", mime: "application/vnd.ms-powerpoint.template.macroEnabled.12", desc: "启用宏的Microsoft PowerPoint模板" },
  { ext: ".potx", mime: "application/vnd.openxmlformats-officedocument.presentationml.template", desc: "Microsoft PowerPoint模板" },
  { ext: ".ppa", mime: "application/vnd.ms-powerpoint", desc: "Microsoft PowerPoint加载项" },
  { ext: ".ppam", mime: "application/vnd.ms-powerpoint.addin.macroEnabled.12", desc: "启用宏的Microsoft PowerPoint加载项" },
  { ext: ".ppm", mime: "image/x-portable-pixmap", desc: "便携式像素图文件" },
  { ext: ".pps", mime: "application/vnd.ms-powerpoint", desc: "Microsoft PowerPoint幻灯片" },
  { ext: ".ppsm", mime: "application/vnd.ms-powerpoint.slideshow.macroEnabled.12", desc: "启用宏的Microsoft PowerPoint幻灯片" },
  { ext: ".ppsx", mime: "application/vnd.openxmlformats-officedocument.presentationml.slideshow", desc: "Microsoft PowerPoint幻灯片" },
  { ext: ".ppt", mime: "application/vnd.ms-powerpoint", desc: "Microsoft PowerPoint演示文稿" },
  { ext: ".pptm", mime: "application/vnd.ms-powerpoint.presentation.macroEnabled.12", desc: "启用宏的Microsoft PowerPoint演示文稿" },
  { ext: ".pptx", mime: "application/vnd.openxmlformats-officedocument.presentationml.presentation", desc: "Microsoft PowerPoint演示文稿" },
  { ext: ".prf", mime: "application/pics-rules", desc: "配置文件" },
  { ext: ".prm", mime: "application/octet-stream", desc: "参数文件" },
  { ext: ".prx", mime: "application/octet-stream", desc: "配置文件" },
  { ext: ".ps", mime: "application/postscript", desc: "PostScript文件" },
  { ext: ".psc1", mime: "application/PowerShell", desc: "PowerShell控制台文件" },
  { ext: ".psd", mime: "application/octet-stream", desc: "Adobe Photoshop文档" },
  { ext: ".psess", mime: "application/xml", desc: "性能会话文件" },
  { ext: ".psm", mime: "application/octet-stream", desc: "Photoshop测量文件" },
  { ext: ".psp", mime: "application/octet-stream", desc: "Paint Shop Pro文件" },
  { ext: ".pst", mime: "application/vnd.ms-outlook", desc: "Outlook数据文件" },
  { ext: ".pub", mime: "application/x-mspublisher", desc: "Microsoft Publisher文档" },
  { ext: ".pwz", mime: "application/vnd.ms-powerpoint", desc: "PowerPoint向导文件" },
  { ext: ".qht", mime: "text/x-html-insertion", desc: "QuickHelp模板文件" },
  { ext: ".qhtm", mime: "text/x-html-insertion", desc: "QuickHelp模板文件" },
  { ext: ".qt", mime: "video/quicktime", desc: "QuickTime电影文件" },
  { ext: ".qti", mime: "image/x-quicktime", desc: "QuickTime图像文件" },
  { ext: ".qtif", mime: "image/x-quicktime", desc: "QuickTime图像文件" },
  { ext: ".qtl", mime: "application/x-quicktime", desc: "QuickTime链接文件" },
  { ext: ".ra", mime: "audio/vnd.rn-realaudio", desc: "RealAudio文件" },
  { ext: ".ram", mime: "audio/x-pn-realaudio", desc: "RealAudio元文件" },
  { ext: ".ras", mime: "image/x-cmu-raster", desc: "光栅图像文件" },
  { ext: ".ratdvd", mime: "audio/x-pn-realaudio", desc: "RealDVD文件" },
  { ext: ".rb", mime: "text/plain", desc: "Ruby源代码文件" },
  { ext: ".rc", mime: "text/plain", desc: "资源脚本文件" },
  { ext: ".rc2", mime: "text/plain", desc: "资源脚本文件" },
  { ext: ".rct", mime: "text/plain", desc: "资源模板文件" },
  { ext: ".rdlc", mime: "application/xml", desc: "报表定义语言客户端文件" },
  { ext: ".reg", mime: "application/octet-stream", desc: "注册表文件" },
  { ext: ".resx", mime: "application/xml", desc: "资源文件" },
  { ext: ".rf", mime: "image/vnd.rn-realflash", desc: "RichFrame文件" },
  { ext: ".rgb", mime: "image/x-rgb", desc: "RGB图像文件" },
  { ext: ".rhtml", mime: "text/html", desc: "Ruby HTML文件" },
  { ext: ".rjs", mime: "application/javascript", desc: "Ruby JavaScript文件" },
  { ext: ".rjt", mime: "text/plain", desc: "Ruby JavaScript模板文件" },
  { ext: ".rmi", mime: "audio/mid", desc: "RIFF MIDI文件" },
  { ext: ".rmp", mime: "application/vnd.rn-rn_music_package", desc: "RealMedia播放列表文件" },
  { ext: ".roq", mime: "video/x-roq", desc: "RoQ视频文件" },
  { ext: ".rqy", mime: "text/x-ms-rqy", desc: "查询文件" },
  { ext: ".rs", mime: "text/plain", desc: "Rust源代码文件" },
  { ext: ".rsc", mime: "application/octet-stream", desc: "资源文件" },
  { ext: ".rvt", mime: "application/octet-stream", desc: "Revit文件" },
  { ext: ".s", mime: "text/plain", desc: "汇编语言源代码文件" },
  { ext: ".safariextz", mime: "application/octet-stream", desc: "Safari扩展" },
  { ext: ".scd", mime: "application/octet-stream", desc: "SQL Server数据文件" },
  { ext: ".sct", mime: "text/scriptlet", desc: "Windows脚本组件" },
  { ext: ".sd2", mime: "audio/x-sd2", desc: "Sound Designer 2音频文件" },
  { ext: ".sdp", mime: "application/sdp", desc: "会话描述协议文件" },
  { ext: ".sea", mime: "application/x-sea", desc: "自解压归档文件" },
  { ext: ".setreg", mime: "application/octet-stream", desc: "安全设置文件" },
  { ext: ".sldx", mime: "application/vnd.openxmlformats-officedocument.presentationml.slide", desc: "PowerPoint幻灯片文件" },
  { ext: ".sldm", mime: "application/vnd.ms-powerpoint.slide.macroEnabled.12", desc: "启用宏的PowerPoint幻灯片文件" },
  { ext: ".sln", mime: "text/plain", desc: "Visual Studio解决方案文件" },
  { ext: ".slupkg-ms", mime: "application/x-ms-silverlight", desc: "Silverlight包文件" },
  { ext: ".smd", mime: "application/octet-stream", desc: "Steam游戏文件" },
  { ext: ".smi", mime: "application/smil", desc: "SMIL文件" },
  { ext: ".smx", mime: "application/smil", desc: "SMIL文件" },
  { ext: ".smz", mime: "application/smil", desc: "SMIL压缩文件" },
  { ext: ".snd", mime: "audio/basic", desc: "音频文件" },
  { ext: ".snippet", mime: "application/xml", desc: "代码片段文件" },
  { ext: ".snp", mime: "application/octet-stream", desc: "Microsoft Access报告快照" },
  { ext: ".sol", mime: "text/plain", desc: "解决方案文件" },
  { ext: ".sor", mime: "text/plain", desc: "排序文件" },
  { ext: ".spc", mime: "application/x-pkcs7-certificates", desc: "安全证书文件" },
  { ext: ".spl", mime: "application/futuresplash", desc: "Shockwave Flash对象" },
  { ext: ".src", mime: "application/x-wais-source", desc: "源代码文件" },
  { ext: ".srf", mime: "text/plain", desc: "服务器响应文件" },
  { ext: ".ssisdeploymentmanifest", mime: "text/xml", desc: "SSIS部署清单" },
  { ext: ".ssm", mime: "application/streamingmedia", desc: "流媒体文件" },
  { ext: ".sst", mime: "application/vnd.ms-pki.certstore", desc: "序列化证书存储" },
  { ext: ".stl", mime: "application/vnd.ms-pki.stl", desc: "立体光刻文件" },
  { ext: ".sv4cpio", mime: "application/x-sv4cpio", desc: "System V CPIO归档" },
  { ext: ".sv4crc", mime: "application/x-sv4crc", desc: "System V CPIO校验和" },
  { ext: ".svc", mime: "application/xml", desc: "Visual C++文件" },
  { ext: ".svg", mime: "image/svg+xml", desc: "可缩放矢量图形文件" },
  { ext: ".svgz", mime: "image/svg+xml", desc: "压缩SVG文件" },
  { ext: ".swf", mime: "application/x-shockwave-flash", desc: "Shockwave Flash文件" },
  { ext: ".t", mime: "application/x-troff", desc: "TROFF文件" },
  { ext: ".tar", mime: "application/x-tar", desc: "磁带归档文件" },
  { ext: ".tcl", mime: "application/x-tcl", desc: "Tcl脚本文件" },
  { ext: ".testrunconfig", mime: "application/xml", desc: "测试运行配置文件" },
  { ext: ".testsettings", mime: "application/xml", desc: "测试设置文件" },
  { ext: ".tex", mime: "application/x-tex", desc: "LaTeX文档" },
  { ext: ".texi", mime: "application/x-texinfo", desc: "TeXinfo文档" },
  { ext: ".texinfo", mime: "application/x-texinfo", desc: "TeXinfo文档" },
  { ext: ".text", mime: "text/plain", desc: "纯文本文件" },
  { ext: ".tgz", mime: "application/x-gzip", desc: "Gzip压缩的tar归档" },
  { ext: ".thmx", mime: "application/vnd.ms-officetheme", desc: "Office主题文件" },
  { ext: ".thn", mime: "application/octet-stream", desc: "缩略图文件" },
  { ext: ".tif", mime: "image/tiff", desc: "标记图像文件格式" },
  { ext: ".tiff", mime: "image/tiff", desc: "标记图像文件格式" },
  { ext: ".tlh", mime: "text/plain", desc: "C++头文件" },
  { ext: ".tli", mime: "text/plain", desc: "C++内联文件" },
  { ext: ".toc", mime: "application/octet-stream", desc: "目录文件" },
  { ext: ".tr", mime: "application/x-troff", desc: "TROFF文件" },
  { ext: ".trm", mime: "application/x-msterminal", desc: "终端文件" },
  { ext: ".trx", mime: "application/xml", desc: "测试结果文件" },
  { ext: ".ts", mime: "video/vnd.dlna.mpeg-tts", desc: "MPEG传输流视频文件" },
  { ext: ".tsv", mime: "text/tab-separated-values", desc: "制表符分隔值文件" },
  { ext: ".ttf", mime: "application/font-sfnt", desc: "TrueType字体文件" },
  { ext: ".tts", mime: "video/vnd.dlna.mpeg-tts", desc: "文本到语音文件" },
  { ext: ".txt", mime: "text/plain", desc: "纯文本文件" },
  { ext: ".u32", mime: "application/octet-stream", desc: "U32文件" },
  { ext: ".uls", mime: "text/iuls", desc: "用户语言服务文件" },
  { ext: ".user", mime: "text/plain", desc: "用户文件" },
  { ext: ".ustar", mime: "application/x-ustar", desc: "tar归档文件" },
  { ext: ".vb", mime: "text/plain", desc: "Visual Basic源代码文件" },
  { ext: ".vbdproj", mime: "text/plain", desc: "Visual Basic部署项目" },
  { ext: ".vbk", mime: "video/mpeg", desc: "Visual Basic备份文件" },
  { ext: ".vbproj", mime: "text/plain", desc: "Visual Basic项目文件" },
  { ext: ".vbs", mime: "text/vbscript", desc: "Visual Basic脚本文件" },
  { ext: ".vcf", mime: "text/x-vcard", desc: "vCard联系人文件" },
  { ext: ".vcproj", mime: "application/xml", desc: "Visual C++项目文件" },
  { ext: ".vcs", mime: "text/plain", desc: "vCalendar日历文件" },
  { ext: ".vcxproj", mime: "application/xml", desc: "Visual C++项目文件" },
  { ext: ".vddproj", mime: "text/plain", desc: "Visual Studio部署项目" },
  { ext: ".vdp", mime: "text/plain", desc: "Visual Studio部署项目" },
  { ext: ".vdproj", mime: "text/plain", desc: "Visual Studio部署项目" },
  { ext: ".vdx", mime: "application/vnd.ms-visio.viewer", desc: "Visio绘图文件" },
  { ext: ".vml", mime: "text/xml", desc: "矢量标记语言文件" },
  { ext: ".vscontent", mime: "application/xml", desc: "Visual Studio内容文件" },
  { ext: ".vsct", mime: "text/xml", desc: "Visual Studio命令表文件" },
  { ext: ".vsd", mime: "application/vnd.visio", desc: "Visio绘图文件" },
  { ext: ".vsi", mime: "application/ms-vsi", desc: "Visual Studio安装程序" },
  { ext: ".vsix", mime: "application/vsix", desc: "Visual Studio扩展" },
  { ext: ".vsixlangpack", mime: "text/xml", desc: "Visual Studio语言包" },
  { ext: ".vsixmanifest", mime: "text/xml", desc: "Visual Studio扩展清单" },
  { ext: ".vsmdi", mime: "application/xml", desc: "Visual Studio测试管理文件" },
  { ext: ".vspscc", mime: "text/plain", desc: "Visual Studio源代码控制文件" },
  { ext: ".vss", mime: "application/vnd.visio", desc: "Visio模板文件" },
  { ext: ".vsscc", mime: "text/plain", desc: "Visual Studio源代码控制文件" },
  { ext: ".vssettings", mime: "text/xml", desc: "Visual Studio设置文件" },
  { ext: ".vssscc", mime: "text/plain", desc: "Visual Studio源代码控制文件" },
  { ext: ".vst", mime: "application/vnd.visio", desc: "Visio模板文件" },
  { ext: ".vstemplate", mime: "text/xml", desc: "Visual Studio模板文件" },
  { ext: ".vsto", mime: "application/x-ms-vsto", desc: "Visual Studio工具" },
  { ext: ".vsw", mime: "application/vnd.visio", desc: "Visio工作区文件" },
  { ext: ".vsx", mime: "application/vnd.visio", desc: "Visio模板文件" },
  { ext: ".vtt", mime: "text/vtt", desc: "WebVTT字幕文件" },
  { ext: ".vtx", mime: "application/vnd.visio", desc: "Visio模板文件" },
  { ext: ".wasm", mime: "application/wasm", desc: "WebAssembly文件" },
  { ext: ".wav", mime: "audio/wav", desc: "波形音频文件" },
  { ext: ".wave", mime: "audio/wav", desc: "波形音频文件" },
  { ext: ".wax", mime: "audio/x-ms-wax", desc: "Windows媒体音频重定向文件" },
  { ext: ".wbk", mime: "application/msword", desc: "Word备份文件" },
  { ext: ".wbmp", mime: "image/vnd.wap.wbmp", desc: "无线位图文件" },
  { ext: ".wcm", mime: "application/vnd.ms-works", desc: "Windows颜色管理文件" },
  { ext: ".wdb", mime: "application/vnd.ms-works", desc: "Microsoft Works数据库" },
  { ext: ".wdp", mime: "image/vnd.ms-photo", desc: "Windows媒体照片文件" },
  { ext: ".webarchive", mime: "application/x-safari-webarchive", desc: "Web归档文件" },
  { ext: ".webloc", mime: "application/x-safari-webarchive", desc: "Web位置文件" },
  { ext: ".webm", mime: "video/webm", desc: "Web媒体视频文件" },
  { ext: ".webp", mime: "image/webp", desc: "WebP图像文件" },
  { ext: ".webtest", mime: "application/xml", desc: "Web测试文件" },
  { ext: ".website", mime: "application/x-safari-webarchive", desc: "网站文件" },
  { ext: ".wiq", mime: "application/xml", desc: "查询文件" },
  { ext: ".wiz", mime: "application/msword", desc: "PowerPoint向导文件" },
  { ext: ".wks", mime: "application/vnd.ms-works", desc: "Microsoft Works电子表格" },
  { ext: ".WLMP", mime: "application/wlmoviemaker", desc: "Windows Live Movie Maker项目" },
  { ext: ".wlpginstall", mime: "application/x-wlpg-detect", desc: "Windows Live照片库安装程序" },
  { ext: ".wlpginstall3", mime: "application/x-wlpg3-detect", desc: "Windows Live照片库安装程序" },
  { ext: ".wm", mime: "video/x-ms-wm", desc: "Windows媒体文件" },
  { ext: ".wma", mime: "audio/x-ms-wma", desc: "Windows媒体音频文件" },
  { ext: ".wmd", mime: "application/x-ms-wmd", desc: "Windows媒体下载包" },
  { ext: ".wmf", mime: "application/x-msmetafile", desc: "Windows图元文件" },
  { ext: ".wml", mime: "text/vnd.wap.wml", desc: "无线标记语言文件" },
  { ext: ".wmlc", mime: "application/vnd.wap.wmlc", desc: "编译的无线标记语言文件" },
  { ext: ".wmls", mime: "text/vnd.wap.wmlscript", desc: "无线标记语言脚本文件" },
  { ext: ".wmlsc", mime: "application/vnd.wap.wmlscriptc", desc: "编译的无线标记语言脚本文件" },
  { ext: ".wmp", mime: "video/x-ms-wmp", desc: "Windows媒体播放列表" },
  { ext: ".wmv", mime: "video/x-ms-wmv", desc: "Windows媒体视频文件" },
  { ext: ".wmx", mime: "video/x-ms-wmx", desc: "Windows媒体重定向文件" },
  { ext: ".wmz", mime: "application/x-ms-wmz", desc: "压缩Windows媒体文件" },
  { ext: ".woff", mime: "application/font-woff", desc: "Web开放字体格式文件" },
  { ext: ".woff2", mime: "application/font-woff2", desc: "Web开放字体格式2文件" },
  { ext: ".wpl", mime: "application/vnd.ms-wpl", desc: "Windows播放列表文件" },
  { ext: ".wps", mime: "application/vnd.ms-works", desc: "Microsoft Works文档" },
  { ext: ".wri", mime: "application/x-mswrite", desc: "Windows Write文档" },
  { ext: ".wrl", mime: "x-world/x-vrml", desc: "虚拟现实建模语言文件" },
  { ext: ".wrz", mime: "x-world/x-vrml", desc: "压缩虚拟现实建模语言文件" },
  { ext: ".wsc", mime: "text/scriptlet", desc: "Windows脚本组件" },
  { ext: ".wsdl", mime: "text/xml", desc: "Web服务描述语言文件" },
  { ext: ".wvx", mime: "video/x-ms-wvx", desc: "Windows媒体视频重定向文件" },
  { ext: ".x", mime: "application/directx", desc: "DirectX文件" },
  { ext: ".xaf", mime: "x-world/x-vrml", desc: "XAF文件" },
  { ext: ".xaml", mime: "application/xaml+xml", desc: "可扩展应用程序标记语言文件" },
  { ext: ".xap", mime: "application/x-silverlight-app", desc: "Silverlight应用程序包" },
  { ext: ".xar", mime: "application/x-xar", desc: "XAR归档文件" },
  { ext: ".xbap", mime: "application/x-ms-xbap", desc: "XAML浏览器应用程序" },
  { ext: ".xbd", mime: "application/vnd.adobe.xdp+xml", desc: "XBD文件" },
  { ext: ".xbm", mime: "image/x-xbitmap", desc: "X位图文件" },
  { ext: ".xdr", mime: "text/plain", desc: "XML数据精简文件" },
  { ext: ".xht", mime: "application/xhtml+xml", desc: "XHTML文件" },
  { ext: ".xhtml", mime: "application/xhtml+xml", desc: "XHTML文件" },
  { ext: ".xla", mime: "application/vnd.ms-excel", desc: "Excel加载项" },
  { ext: ".xlam", mime: "application/vnd.ms-excel.addin.macroEnabled.12", desc: "启用宏的Excel加载项" },
  { ext: ".xlc", mime: "application/vnd.ms-excel", desc: "Microsoft Excel图表" },
  { ext: ".xld", mime: "application/vnd.ms-excel", desc: "Microsoft Excel对话框" },
  { ext: ".xlk", mime: "application/vnd.ms-excel", desc: "Excel备份文件" },
  { ext: ".xll", mime: "application/vnd.ms-excel", desc: "Excel加载项" },
  { ext: ".xlm", mime: "application/vnd.ms-excel", desc: "Excel宏" },
  { ext: ".xls", mime: "application/vnd.ms-excel", desc: "Microsoft Excel工作簿" },
  { ext: ".xlsb", mime: "application/vnd.ms-excel.sheet.binary.macroEnabled.12", desc: "Microsoft Excel二进制工作簿" },
  { ext: ".xlsm", mime: "application/vnd.ms-excel.sheet.macroEnabled.12", desc: "启用宏的Microsoft Excel工作簿" },
  { ext: ".xlsx", mime: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", desc: "Microsoft Excel工作簿" },
  { ext: ".xlt", mime: "application/vnd.ms-excel", desc: "Microsoft Excel模板" },
  { ext: ".xltm", mime: "application/vnd.ms-excel.template.macroEnabled.12", desc: "启用宏的Microsoft Excel模板" },
  { ext: ".xltx", mime: "application/vnd.openxmlformats-officedocument.spreadsheetml.template", desc: "Microsoft Excel模板" },
  { ext: ".xlw", mime: "application/vnd.ms-excel", desc: "Microsoft Excel工作区" },
  { ext: ".xml", mime: "text/xml", desc: "XML可扩展标记语言文件" },
  { ext: ".xmp", mime: "application/octet-stream", desc: "XMP元数据文件" },
  { ext: ".xmt", mime: "application/xml", desc: "XMT文件" },
  { ext: ".xof", mime: "x-world/x-vrml", desc: "XOF文件" },
  { ext: ".XOML", mime: "text/plain", desc: "XOML文件" },
  { ext: ".xpm", mime: "image/x-xpixmap", desc: "X像素图文件" },
  { ext: ".xps", mime: "application/vnd.ms-xpsdocument", desc: "XML纸张规范文件" },
  { ext: ".xrb", mime: "application/xml", desc: "XRB文件" },
  { ext: ".xrm-ms", mime: "text/xml", desc: "XRM文件" },
  { ext: ".xsc", mime: "application/xml", desc: "XSC文件" },
  { ext: ".xsd", mime: "text/xml", desc: "XML架构定义文件" },
  { ext: ".xsf", mime: "text/xml", desc: "XSF文件" },
  { ext: ".xsl", mime: "text/xml", desc: "可扩展样式表语言文件" },
  { ext: ".xslt", mime: "text/xml", desc: "XSL转换文件" },
  { ext: ".xsn", mime: "application/octet-stream", desc: "InfoPath表单模板" },
  { ext: ".xss", mime: "application/xml", desc: "XSS文件" },
  { ext: ".xspf", mime: "application/xspf+xml", desc: "XSPF播放列表文件" },
  { ext: ".xtp", mime: "application/octet-stream", desc: "XTP文件" },
  { ext: ".xwd", mime: "image/x-xwindowdump", desc: "X窗口转储文件" },
  { ext: ".z", mime: "application/x-compress", desc: "compress压缩文件" },
  { ext: ".zip", mime: "application/zip", desc: "ZIP压缩文件" },
]

/**
 * 按扩展名推断 MIME 类型 —— 转录自旧工程
 * `ApiClientPageViewModel.cs:286-374` 的**内联 switch 表达式**。
 *
 * 🔴 为什么不用上面的 `MIME_TYPES`（623 条）？
 * 那是另一条支线（MIME 查询页用），它的取值与旧版这个 switch **并不一致**
 * —— 例如 `.json` 在 `MIME_TYPES` 里是 `application/json` 而旧 switch 也是，
 * 看似相同，但 `.js` / `.yaml` / `.csv` 等多处取值口径不同（旧 switch 是
 * `application/javascript` / `application/yaml` / `text/csv`，字典里各按另一个
 * 来源填写）。旧版发请求时**只走这个 switch**，所以必须逐项转录；
 * 混用会把「旧实现的行为」换成「字典的行为」，属于无谓的行为漂移。
 *
 * @param ext 扩展名，**带前导点**（如 `.png`），大小写不敏感
 * @returns MIME 类型；旧版 `_` 分支兜底 `application/octet-stream`，故本函数**永不返回空**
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
