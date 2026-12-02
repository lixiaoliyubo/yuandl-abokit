# -*- coding: utf-8 -*-
"""阿波工具箱 —— 本地构建并发行到测试服务器（一条命令完成）。

用法（仓库根目录下执行，或任意目录均可，脚本自行定位仓库根）：
    python tools/publish-to-server.py --version 0.1.29

流程：
    1. 前端构建：Yuandl.Web 下 `npm run build`（门禁 + 类型检查 + Vite）
    2. 宿主发布：dotnet publish win-x64（框架依赖，注入版本号）
    3. 合并产物：dist/* 拷入 publish/web；删除真实 appsettings.json、
       拷入 example 版并校验不含数据库凭据（安全红线）
    4. 打包 zip：abokit-v{版本}-win-x64.zip
    5. 上传：SFTP 到测试服务器 /var/www/abokit/（nginx 只读分发）
    6. latest.json：原子替换（先传 .tmp 再 mv）
    7. 加 --release：把同一个 zip 作为 Release 附件发到 GitHub + Gitee。
       二进制只进 Release 附件（两套独立存储），不进 git 仓库 —— 零膨胀、
       不需要 LFS 或会员。令牌从 ABOKIT_GITHUB_TOKEN / ABOKIT_GITEE_TOKEN
       环境变量读取。

凭据约定：
    - 服务器地址/账号在脚本内为非敏感默认值，可用参数覆盖；
    - SSH 密码只从环境变量 ABOKIT_SERVER_PASSWORD 读取，或运行时交互输入；
      严禁写入本文件或任何入库文件。
"""

import argparse
import datetime
import getpass
import os
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path

# ---------------------------------------------------------------- 常量

REPO_ROOT = Path(__file__).resolve().parent.parent
WEB_DIR = REPO_ROOT / "Yuandl.Web"
HOST_PROJECT = "src/Yuandl.AboKit/Yuandl.AboKit.csproj"
PUBLISH_DIR = REPO_ROOT / "publish" / "abokit-win-x64"
SERVER_DIR = "/var/www/abokit"

# 非敏感默认值；密码绝不在此出现
DEFAULT_HOST = "43.142.50.118"
DEFAULT_USER = "lixiaoliyubo"

sys.stdout.reconfigure(encoding="utf-8")


def fail(msg: str) -> None:
    """统一报错出口：打印提示并以非零码退出。"""
    print(f"\n[发行失败] {msg}")
    sys.exit(1)


def run(cmd: list, cwd: Path | None = None, label: str = "") -> None:
    """执行外部命令，实时透传输出，失败即终止。"""
    print(f"\n>>> {label or ' '.join(str(c) for c in cmd)}")
    result = subprocess.run(cmd, cwd=cwd)
    if result.returncode != 0:
        fail(f"{label}退出码 {result.returncode}")


def resolve_npm() -> str:
    """定位可用的 npm：WorkBuddy 便携版 npm 可能损坏，优先用系统安装。"""
    candidates = []
    env_npm = os.environ.get("ABOKIT_NPM")
    if env_npm:
        candidates.append(env_npm)
    candidates += [
        r"C:\Program Files\nodejs\npm.cmd",
        shutil.which("npm") or "",
    ]
    for cand in candidates:
        if cand and Path(cand).exists():
            return cand
    fail("找不到可用的 npm，请设置环境变量 ABOKIT_NPM 指向 npm.cmd 全路径")


def git_log_notes() -> str:
    """取最近 20 条提交主题作为发行说明（与 CI 的 CHANGELOG 一致）。"""
    try:
        out = subprocess.run(
            ["git", "log", "-20", "--no-merges", "--pretty=format:- %s（%h）"],
            cwd=REPO_ROOT, capture_output=True, text=True, encoding="utf-8",
        ).stdout
        return out.strip() or "（无提交记录）"
    except Exception:
        return "（无提交记录）"


# ---------------------------------------------------------------- 构建阶段

def build_frontend() -> None:
    npm = resolve_npm()
    # npm 脚本内部会递归调用 npm（vditor:assets → gate:all → …），子进程按 PATH
    # 解析 npm；把 npm 所在目录前置到 PATH，保证嵌套调用与本进程用同一个 npm。
    env = os.environ.copy()
    node_dir = str(Path(npm).resolve().parent)
    env["PATH"] = node_dir + os.pathsep + env.get("PATH", "")
    print(f">>> 使用 npm：{npm}")
    result = subprocess.run([npm, "run", "build"], cwd=WEB_DIR, env=env)
    if result.returncode != 0:
        fail(f"前端构建 npm run build 退出码 {result.returncode}")
    if not (WEB_DIR / "dist" / "index.html").exists():
        fail("前端构建后未找到 Yuandl.Web/dist/index.html")


def publish_host(version: str) -> None:
    # 清理上次发布残留，避免旧文件混入
    if PUBLISH_DIR.exists():
        shutil.rmtree(PUBLISH_DIR)
    run(
        [
            "dotnet", "publish", HOST_PROJECT,
            "-c", "Release", "-r", "win-x64",
            "--self-contained", "false",
            "-p:PublishSingleFile=false",
            "-p:WebBuildEnabled=false",
            f"-p:Version={version}",
            f"-p:InformationalVersion={version}",
            "-o", str(PUBLISH_DIR),
        ],
        cwd=REPO_ROOT,
        label=f"宿主发布 dotnet publish（v{version}）",
    )
    if not (PUBLISH_DIR / "AboKit.exe").exists():
        fail("发布目录缺少 AboKit.exe")


def merge_and_trim() -> None:
    """合并前端产物并执行安全裁剪（与 release.yml 相同的红线）。"""
    shutil.copytree(WEB_DIR / "dist", PUBLISH_DIR / "web", dirs_exist_ok=True)
    if not (PUBLISH_DIR / "web" / "index.html").exists():
        fail("合并后缺少 web/index.html")

    # 安全红线：真实配置含连接串与 AI 密钥，不得进入发行包
    (PUBLISH_DIR / "appsettings.json").unlink(missing_ok=True)
    shutil.copyfile(
        REPO_ROOT / "src/Yuandl.AboKit/appsettings.example.json",
        PUBLISH_DIR / "appsettings.json",
    )
    content = (PUBLISH_DIR / "appsettings.json").read_text(encoding="utf-8")
    if "Uid=" in content:
        fail("发布包 appsettings.json 仍含数据库凭据，禁止发版")
    print("安全裁剪通过：appsettings.json 为 example 版，无凭据")


def make_zip(version: str) -> Path:
    zip_path = REPO_ROOT / f"abokit-v{version}-win-x64.zip"
    if zip_path.exists():
        zip_path.unlink()
    # zip 内结构：文件平铺在根目录（与 CI 的 Compress-Archive -Path '.../*' 一致）
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as zf:
        for path in sorted(PUBLISH_DIR.rglob("*")):
            if path.is_file():
                zf.write(path, path.relative_to(PUBLISH_DIR).as_posix())
    size_mb = zip_path.stat().st_size / 1048576
    print(f"打包完成：{zip_path.name}（{size_mb:.1f} MB）")
    return zip_path


# ---------------------------------------------------------------- 上传阶段

def upload(version: str, zip_path: Path) -> None:
    try:
        import paramiko
    except ImportError:
        fail("缺少 paramiko：请先执行 pip install paramiko")

    host = os.environ.get("ABOKIT_SERVER_HOST", DEFAULT_HOST)
    user = os.environ.get("ABOKIT_SERVER_USER", DEFAULT_USER)
    password = os.environ.get("ABOKIT_SERVER_PASSWORD") or getpass.getpass(
        f"输入 {user}@{host} 的 SSH 密码："
    )

    latest = {
        "version": version,
        "fileName": zip_path.name,
        "url": f"http://{host}/abokit/{zip_path.name}",
        "publishedAt": datetime.datetime.now().astimezone().isoformat(timespec="seconds"),
        "notes": git_log_notes(),
    }

    print(f"\n>>> 连接 {user}@{host}")
    ssh = paramiko.SSHClient()
    ssh.set_missing_host_key_policy(paramiko.AutoAddPolicy())
    ssh.connect(host, 22, user, password, timeout=20)
    sftp = ssh.open_sftp()

    def progress(sent: int, total: int) -> None:
        pct = sent * 100 // total
        sys.stdout.write(f"\r上传 {zip_path.name}: {pct:3d}% ({sent / 1048576:.1f}/{total / 1048576:.1f} MB)")
        sys.stdout.flush()

    print(f">>> 上传 {zip_path.name} → {SERVER_DIR}/")
    sftp.put(str(zip_path), f"{SERVER_DIR}/{zip_path.name}", callback=progress)
    print()

    # latest.json 原子替换：先传 .tmp（nginx 会拒绝隐藏文件，不会露出半成品），再 mv
    tmp_local = REPO_ROOT / "latest.json.tmp"
    tmp_local.write_text(
        __import__("json").dumps(latest, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    sftp.put(str(tmp_local), f"{SERVER_DIR}/.latest.json.tmp")
    _, out, err = ssh.exec_command(f"mv {SERVER_DIR}/.latest.json.tmp {SERVER_DIR}/latest.json && cat {SERVER_DIR}/latest.json")
    rc = out.channel.recv_exit_status()
    print(out.read().decode())
    if rc != 0:
        fail(f"latest.json 替换失败：{err.read().decode()}")
    tmp_local.unlink(missing_ok=True)

    sftp.close()
    ssh.close()
    print(f"\n>>> 发行完成：{latest['url']}")


# ---------------------------------------------------------------- 入口

def main() -> None:
    parser = argparse.ArgumentParser(description="本地构建阿波工具箱并发行到测试服务器")
    parser.add_argument("--version", required=True, help="版本号，如 0.1.29（不带 v 前缀）")
    parser.add_argument("--skip-build", action="store_true", help="跳过构建，仅上传本地已有 zip")
    parser.add_argument("--keep-publish", action="store_true", help="保留 publish 中间目录（默认清理）")
    parser.add_argument("--release", action="store_true",
                        help="把 zip 作为 Release 附件发到 GitHub + Gitee（需设令牌环境变量）")
    parser.add_argument("--no-server", action="store_true",
                        help="配合 --release 使用：跳过测试服务器上传，只发 Release")
    args = parser.parse_args()

    version = args.version.removeprefix("v")
    print(f"=== 阿波工具箱 本地发行 v{version} ===")

    if args.skip_build:
        zip_path = REPO_ROOT / f"abokit-v{version}-win-x64.zip"
        if not zip_path.exists():
            fail(f"未找到本地 zip：{zip_path}")
    else:
        build_frontend()
        publish_host(version)
        merge_and_trim()
        zip_path = make_zip(version)

    if not args.no_server:
        upload(version, zip_path)

    if args.release:
        from release_api import release_github, release_gitee
        notes = (
            f"## 阿波工具箱 v{version}\n\n"
            "### 本次变更\n\n" + git_log_notes() + "\n\n"
            "### 下载\n\n"
            f"解压 `abokit-v{version}-win-x64.zip` 后运行 `AboKit.exe`。\n"
            "本机需已安装 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)。"
        )
        release_github(version, zip_path, notes)
        release_gitee(version, zip_path, notes)

    if not args.keep_publish and PUBLISH_DIR.exists():
        shutil.rmtree(PUBLISH_DIR)
        print("已清理 publish 中间目录")


if __name__ == "__main__":
    main()
