# 合成发布后补一步：把 runtimes/win/lib 的 Windows 特化实现提升到发布根目录。
# 背景：本机 restore 必挂，发布走「不带 -r 的 portable publish + 手工合成」流程。
# portable publish 不做 RID 提升，根目录放的是 NuGet 包里的 neutral 版本——其中
# 一部分包（ServiceController / SqlClient / EventLog 等）的 neutral 版在 Windows 上
# 会抛 PlatformNotSupportedException 或走 Unix 分支，必须用 runtimes/win 的实现覆盖。
# 用法：powershell -File tools\promote-win-runtime.ps1 [发布目录，默认 publish\win-x64]
param([string]$Dir = (Join-Path $PSScriptRoot '..\publish\win-x64'))

$ErrorActionPreference = 'Stop'
$src = Join-Path $Dir 'runtimes\win\lib\net8.0'
if (-not (Test-Path $src)) { Write-Error "未找到 $src（发布目录结构不对？）" }

$count = 0
Get-ChildItem $src -Filter *.dll | ForEach-Object {
    $target = Join-Path $Dir $_.Name
    if ((Test-Path $target) -and (Get-FileHash $_.FullName).Hash -ne (Get-FileHash $target).Hash) {
        Copy-Item $_.FullName $target -Force
        Write-Host "提升: $($_.Name)"
        $count++
    }
}
Write-Host "完成：提升 $count 个程序集（版本一致但内容不同 → win 特化实现）。"
# 验证：ServiceController 必须能枚举（进发布目录跑 .\Yuandl.DevTools.exe --selftest 后看 logs\selftest.log 的 [svc/list] 行）
