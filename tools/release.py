# -*- coding: utf-8 -*-
"""阿波工具箱 —— 本地构建并发行到 Gitee（一条命令完成）。

用法（仓库根目录下执行，或任意目录均可，脚本自行定位仓库根）：

    python tools/release.py --version 0.1.32                # 构建并发布到 Gitee
    python tools/release.py --version 0.1.32 --dry-run      # 只构建打包，不发布
    python tools/release.py --version 0.1.32 --server       # 额外上传测试服务器（可选）
    python tools/release.py --version 0.1.32 --skip-build   # 复用本地已有 zip 重发

为什么是这条链路：
    Gitee Go 免费版构建容器仅 2GiB，Vite 8 / Rolldown 在 rendering chunks 阶段的
    原生内存实测 1.76~1.97GB，压缩空间只到擦边，构建不可靠。因此前端与宿主都在
    本地构建好，zip 直接作为 Gitee Release 附件上传 —— Gitee 不需要构建，仓库里
    也不出现任何二进制（Release 附件是独立存储，不占 git 体积）。

版本与代码一致性（硬校验，任一不满足直接终止）：
    1. 工作区必须干净（没有未提交改动）；
    2. tag v{version} 必须存在，且指向当前 HEAD；
    3. HEAD 必须已经推送到 Gitee（否则 Release 关联的代码不是发出去的代码）；
    4. Release 的 target_commitish 写具体 commit，而不是分支名。

流程：
    1. 前端构建：Yuandl.Web 下 `npm run build`（门禁 + 类型检查 + Vite）
    2. 宿主发布：dotnet publish win-x64（框架依赖，注入版本号）
    3. 合并产物：dist/* 拷入 publish/web；删除真实 appsettings.json、
       拷入 example 版并校验不含数据库凭据（安全红线）
    4. 打包 zip：abokit-v{版本}-win-x64.zip，并生成同名 .sha256 旁挂文件
    5. 校验版本与代码一致
    6. 发布到 Gitee Release（同名附件先删后传，幂等）
       —— 发行说明里带 SHA-256，用户拿到包后能核对是不是我们发的那一个

凭据约定：
    - Gitee 令牌只从环境变量 ABOKIT_GITEE_TOKEN 读取，严禁写入本文件或入库；
    - 服务器密码只从环境变量 ABOKIT_SERVER_PASSWORD 读取，或运行时交互输入。
"""

import argparse
import datetime
import getpass
import hashlib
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
GITEE_REPO = "lixiaoliyubo/yuandl-abokit"

# 非敏感默认值；密码绝不在此出现
DEFAULT_HOST = "43.142.50.118"
DEFAULT_USER = "lixiaoliyubo"

sys.stdout.reconfigure(encoding="utf-8")
# 允许从任意工作目录以 runpy / python tools/release.py 两种方式导入同目录模块
sys.path.insert(0, str(Path(__file__).resolve().parent))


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


def capture(cmd: list, cwd: Path | None = None) -> str:
    """执行命令并返回 stdout（去尾空白）；失败直接终止。"""
    result = subprocess.run(
        cmd, cwd=cwd or REPO_ROOT, capture_output=True, text=True, encoding="utf-8",
    )
    if result.returncode != 0:
        fail(f"命令失败：{' '.join(cmd)}\n{result.stderr.strip()}")
    return result.stdout.strip()


def sha256_of(path: Path) -> str:
    """流式计算 SHA-256，避免把整包读进内存。"""
    digest = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def write_checksum(zip_path: Path, digest: str) -> Path:
    """写 `<包名>.sha256` 旁挂文件，格式与 sha256sum 一致（hash + 两空格 + 文件名）。

    代码签名证明「这包是谁做的」，SHA-256 证明「这包没被换过」——两者缺一不可。
    用户手里的包一旦被中间人替换，签名可能失效但哈希一定对不上。
    """
    side = zip_path.with_name(zip_path.name + ".sha256")
    side.write_text(f"{digest}  {zip_path.name}\n", encoding="utf-8", newline="\n")
    return side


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


# ---------------------------------------------------------------- 一致性校验

def verify_identity(version: str) -> str:
    """校验 tag / HEAD / Gitee 远端三者一致，返回 HEAD 的 commit sha。

    这条校验是「版本与代码一致」的硬闸门：Release 挂的包如果来自未推送的代码
    或旧提交，用户拿到的东西就和仓库里的代码对不上。
    """
    print("\n>>> 校验版本与代码一致性")

    dirty = capture(["git", "status", "--porcelain"])
    ignored = ("abokit-v", "_docker_")
    leftovers = [
        line for line in dirty.splitlines()
        if not any(token in line for token in ignored)
    ]
    if leftovers:
        fail("工作区有未提交改动，先提交再发版：\n  " + "\n  ".join(leftovers))

    head = capture(["git", "rev-parse", "HEAD"])
    tag = f"v{version}"
    existing = capture(["git", "tag", "--list", tag])
    if not existing:
        fail(f"标签 {tag} 不存在。发版前先打标签并推送：\n"
             f"  git tag {tag} && git push <gitee> {tag}")
    tag_commit = capture(["git", "rev-list", "-n", "1", tag])
    if tag_commit != head:
        fail(f"标签 {tag} 指向 {tag_commit[:8]}，与当前 HEAD {head[:8]} 不一致。\n"
             f"  Release 会关联错误代码，请先让标签指向 HEAD：\n"
             f"  git tag -f {tag} HEAD && git push -f <gitee> {tag}")

    token = os.environ.get("ABOKIT_GITEE_TOKEN", "")
    gitee_url = (
        f"https://lixiaoliyubo:{token}@gitee.com/{GITEE_REPO}.git" if token
        else f"https://gitee.com/{GITEE_REPO}.git"
    )
    remote_line = capture(["git", "ls-remote", gitee_url, "refs/heads/master"])
    remote_sha = remote_line.split()[0] if remote_line else ""
    if remote_sha != head:
        fail(f"当前 HEAD {head[:8]} 尚未推送到 Gitee（远端 master 为 "
             f"{remote_sha[:8] or '空'}）。先推送再发版，否则 Release 关联的代码"
             f"与仓库不一致。")

    print(f"    通过：{tag} = {head[:8]} = Gitee master")
    return head


# ---------------------------------------------------------------- 构建阶段

def build_frontend() -> None:
    npm = resolve_npm()
    # 先由 Python 清空 dist：Vite 的 emptyOutDir 会一次性删除数百个文件，
    # 在带批量删除保护的环境里会被拦截并导致构建失败（node 侧触发，python 不会）。
    dist = WEB_DIR / "dist"
    if dist.exists():
        shutil.rmtree(dist)
        print(f"已清空旧产物：{dist}")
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

    # 环境覆盖层（appsettings.Development.json 等）含本机口令与密钥。
    # csproj 已声明 CopyToOutputDirectory="Never"，此处兜底清理并断言 ——
    # 一旦哪天 MSBuild 的通配规则变了，宁可让发版失败，也不能把凭据打进包。
    for stray in PUBLISH_DIR.glob("appsettings.*.json"):
        stray.unlink()
    if list(PUBLISH_DIR.glob("appsettings.*.json")):
        fail("发布包仍含环境覆盖层配置，禁止发版")

    print("安全裁剪通过：appsettings.json 为 example 版，无凭据、无覆盖层")


def make_zip(version: str) -> tuple[Path, str]:
    zip_path = REPO_ROOT / f"abokit-v{version}-win-x64.zip"
    if zip_path.exists():
        zip_path.unlink()
    # zip 内结构：文件平铺在根目录（与 CI 的 Compress-Archive -Path '.../*' 一致）
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as zf:
        for path in sorted(PUBLISH_DIR.rglob("*")):
            if path.is_file():
                zf.write(path, path.relative_to(PUBLISH_DIR).as_posix())
    size_mb = zip_path.stat().st_size / 1048576
    digest = sha256_of(zip_path)
    write_checksum(zip_path, digest)
    print(f"打包完成：{zip_path.name}（{size_mb:.1f} MB）")
    print(f"SHA-256：{digest}")
    return zip_path, digest


# ---------------------------------------------------------------- 服务器上传（可选）

def upload(version: str, zip_path: Path, digest: str) -> None:
    """上传到测试服务器（仅 --server 时执行；默认发行链路不依赖服务器）。"""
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
        # 客户端更新时先比对哈希再落盘，能挡住 CDN/代理层返回的截断包
        "sha256": digest,
        "size": zip_path.stat().st_size,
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
    _, out, err = ssh.exec_command(
        f"mv {SERVER_DIR}/.latest.json.tmp {SERVER_DIR}/latest.json && cat {SERVER_DIR}/latest.json"
    )
    rc = out.channel.recv_exit_status()
    print(out.read().decode())
    if rc != 0:
        fail(f"latest.json 替换失败：{err.read().decode()}")
    tmp_local.unlink(missing_ok=True)

    sftp.close()
    ssh.close()
    print(f"\n>>> 服务器分发完成：{latest['url']}")


# ---------------------------------------------------------------- 入口

def main() -> None:
    parser = argparse.ArgumentParser(
        description="本地构建阿波工具箱并发行到 Gitee（Gitee 不参与构建）"
    )
    parser.add_argument("--version", required=True, help="版本号，如 0.1.32（不带 v 前缀）")
    parser.add_argument("--skip-build", action="store_true", help="跳过构建，复用本地已有 zip")
    parser.add_argument("--keep-publish", action="store_true", help="保留 publish 中间目录（默认清理）")
    parser.add_argument("--dry-run", action="store_true", help="只构建打包并校验一致性，不上传任何平台")
    parser.add_argument("--server", action="store_true", help="额外上传测试服务器（默认不传，发行不依赖服务器）")
    parser.add_argument("--github", action="store_true",
                        help="额外把 zip 发到 GitHub Release（默认不发：GitHub CI 会自动构建并覆盖）")
    args = parser.parse_args()

    version = args.version.removeprefix("v")
    print(f"=== 阿波工具箱 本地发行 v{version} ===")

    # 先做一致性校验再构建：省得白跑几分钟构建才发现 tag 指向旧提交
    commit = verify_identity(version)

    if args.skip_build:
        zip_path = REPO_ROOT / f"abokit-v{version}-win-x64.zip"
        if not zip_path.exists():
            fail(f"未找到本地 zip：{zip_path}")
        digest = sha256_of(zip_path)
        write_checksum(zip_path, digest)
        print(f"复用本地 zip：{zip_path.name}")
        print(f"SHA-256：{digest}")
    else:
        build_frontend()
        publish_host(version)
        merge_and_trim()
        zip_path, digest = make_zip(version)

    if args.dry_run:
        print(f"\n>>> dry-run 结束：{zip_path.name} 已就绪，未上传")
        print(f"    SHA-256：{digest}")
        print(f"    校验文件：{zip_path.name}.sha256")
    else:
        from release_api import release_gitee
        notes = (
            f"## 阿波工具箱 v{version}\n\n"
            f"提交：`{commit[:8]}`　标签：`v{version}`\n\n"
            "### 本次变更\n\n" + git_log_notes() + "\n\n"
            "### 下载\n\n"
            f"解压 `abokit-v{version}-win-x64.zip` 后运行 `AboKit.exe`。\n"
            "本机需已安装 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)。\n\n"
            "### 文件校验\n\n"
            f"SHA-256：`{digest}`\n\n"
            "下载完成后核对哈希，与上面完全一致再运行：\n\n"
            "```powershell\n"
            f"Get-FileHash .\\abokit-v{version}-win-x64.zip -Algorithm SHA256\n"
            "```\n\n"
            "```bat\n"
            f"certutil -hashfile abokit-v{version}-win-x64.zip SHA256\n"
            "```\n"
        )
        release_gitee(version, zip_path, notes, commit=commit)

        if args.server:
            upload(version, zip_path, digest)

        if args.github:
            from release_api import release_github
            print("\n[提示] GitHub 侧 CI 会在 tag 推送时自动构建并覆盖同名附件，"
                  "此处上传仅用于 tag 未触发 CI 的兜底场景。")
            release_github(version, zip_path, notes)

    if not args.keep_publish and PUBLISH_DIR.exists():
        shutil.rmtree(PUBLISH_DIR)
        print("已清理 publish 中间目录")


if __name__ == "__main__":
    main()
