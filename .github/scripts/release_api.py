# -*- coding: utf-8 -*-
"""把构建好的 zip 作为 Release 附件发布到 GitHub / Gitee。

由 GitHub Actions 调用：推 v* tag 后构建一次，同一 zip 同时上传两端，
SHA-256 完全一致。git 仓库只存源码和 tag，二进制包作为 Release 附件，
不进 git 历史、不撑仓库体积、不需要 LFS 或任何会员。

令牌只从环境变量读取，绝不写入本文件或其他入库文件：
    ABOKIT_GITHUB_TOKEN   GitHub PAT（需 Contents: write；手动排障时才需要）
    ABOKIT_GITEE_TOKEN    Gitee 私人令牌（需 projects 权限；配置为 GitHub Actions Secret）

对外只暴露 release_github() / release_gitee()，两者幂等：同 tag 已存在
Release 时复用，同名附件先删后传（覆盖为本次构建的 zip）。
"""

import json
import os
import subprocess
import sys
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")

GH_REPO = "lixiaoliyubo/yuandl-abokit"
GT_REPO = "lixiaoliyubo/yuandl-abokit"


def _die(msg: str) -> None:
    print(f"\n[发版失败] {msg}")
    sys.exit(1)


def _curl_upload(url: str, args: list[str], label: str) -> None:
    """大文件走 curl：支持断点重试、超时可控。

    26MB 包在国内网络上传偶发 (55) Send failure / Connection reset，
    这类错误不属于 curl 默认重试范围，因此用 --retry-all-errors 覆盖，
    并强制 HTTP/1.1（部分网络对 h2 大请求体不友好）。
    """
    # --ssl-no-revoke：Windows 自带 curl 用 schannel，默认校验证书吊销状态，
    # 在多数国内网络下 CRYPT_E_NO_REVOCATION_CHECK 直接失败；关闭吊销检查
    # 不影响 TLS 证书本身的真实性校验。
    cmd = ["curl", "-fLsS", "--ssl-no-revoke", "--http1.1",
           "--retry", "5", "--retry-delay", "5", "--retry-all-errors",
           "--connect-timeout", "20", "--max-time", "900", "-o", os.devnull]
    cmd += args + [url]
    result = subprocess.run(cmd)
    if result.returncode != 0:
        _die(f"{label}失败（curl 退出码 {result.returncode}）")


# ---------------------------------------------------------------- GitHub

def _gh_req(method: str, url: str, token: str, payload: dict | None = None):
    """GitHub JSON API；404 返回 None。"""
    data = json.dumps(payload).encode("utf-8") if payload is not None else None
    headers = {
        "Authorization": f"Bearer {token}",
        "Accept": "application/vnd.github+json",
        "User-Agent": "AboKit-Release",
    }
    if data is not None:
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=30) as resp:
            raw = resp.read()
            return json.loads(raw) if raw else None
    except urllib.error.HTTPError as exc:
        if exc.code == 404:
            return None
        _die(f"GitHub API {method} 返回 {exc.code}: "
             f"{exc.read().decode('utf-8', errors='replace')[:500]}")


def release_github(version: str, zip_path: Path, notes: str) -> str:
    """在 GitHub 创建/更新 v{version} Release 并上传 zip 附件，返回下载直链。"""
    token = os.environ.get("ABOKIT_GITHUB_TOKEN")
    if not token:
        _die("缺少环境变量 ABOKIT_GITHUB_TOKEN（GitHub PAT，需 Contents: write）")
    if not zip_path.exists():
        _die(f"找不到 zip：{zip_path}")

    tag = f"v{version}"
    name = zip_path.name
    print(f"\n>>> GitHub Release {tag}")

    rel = _gh_req("GET", f"https://api.github.com/repos/{GH_REPO}/releases/tags/{tag}", token)
    if rel is None:
        rel = _gh_req(
            "POST", f"https://api.github.com/repos/{GH_REPO}/releases", token,
            {
                "tag_name": tag,
                "name": f"阿波工具箱 {tag}",
                "body": notes,
                "target_commitish": "master",
                "draft": False,
                "prerelease": False,
            },
        )
        print("    已创建 Release")
    else:
        print("    复用已有 Release")

    # 同名附件先删后传，保证附件内容 = 本次本地构建
    for asset in rel.get("assets", []):
        if asset.get("name") == name:
            _gh_req("DELETE",
                    f"https://api.github.com/repos/{GH_REPO}/releases/assets/{asset['id']}",
                    token)
            print(f"    已删除旧附件 {name}")

    upload_url = rel["upload_url"].split("{", 1)[0] + "?" + urllib.parse.urlencode({"name": name})
    _curl_upload(
        upload_url,
        ["-H", f"Authorization: Bearer {token}",
         "-H", "Content-Type: application/zip",
         "-T", str(zip_path)],
        "上传附件到 GitHub",
    )
    url = f"https://github.com/{GH_REPO}/releases/download/{tag}/{name}"
    print(f"    GitHub 发行完成：{url}")
    return url


# ----------------------------------------------------------------- Gitee

def _gt_req(method: str, url: str, token: str, fields: dict | None = None):
    """Gitee API；表单参数带 access_token。404 返回 None。"""
    params = dict(fields or {})
    params["access_token"] = token
    data = urllib.parse.urlencode(params).encode("utf-8")
    if method == "GET":
        url += ("&" if "?" in url else "?") + data.decode("utf-8")
        data = None
    req = urllib.request.Request(url, data=data, method=method)
    try:
        with urllib.request.urlopen(req, timeout=30) as resp:
            raw = resp.read()
            return json.loads(raw) if raw else None
    except urllib.error.HTTPError as exc:
        if exc.code == 404:
            return None
        _die(f"Gitee API {method} 返回 {exc.code}: "
             f"{exc.read().decode('utf-8', errors='replace')[:500]}")


def release_gitee(version: str, zip_path: Path, notes: str, commit: str | None = None) -> str:
    """在 Gitee 创建/更新 v{version} Release 并上传 zip 附件，返回下载直链。

    commit 传具体 commit sha（不是分支名），保证 Release 关联的代码就是打包时的代码；
    不传时退回 master（仅供临时排障）。
    """
    token = os.environ.get("ABOKIT_GITEE_TOKEN")
    if not token:
        _die("缺少环境变量 ABOKIT_GITEE_TOKEN（Gitee 私人令牌，需 projects 权限）")
    if not zip_path.exists():
        _die(f"找不到 zip：{zip_path}")

    tag = f"v{version}"
    name = zip_path.name
    print(f"\n>>> Gitee Release {tag}")

    releases = _gt_req(
        "GET", f"https://gitee.com/api/v5/repos/{GT_REPO}/releases", token,
        {"per_page": "100"},
    ) or []
    rel = next((r for r in releases if r.get("tag_name") == tag), None)
    if rel is None:
        rel = _gt_req(
            "POST", f"https://gitee.com/api/v5/repos/{GT_REPO}/releases", token,
            {
                "tag_name": tag,
                "name": f"阿波工具箱 {tag}",
                "body": notes,
                "target_commitish": commit or "master",
                "prerelease": "false",
            },
        )
        print("    已创建 Release")
    else:
        # 复用已有 Release 时必须同步 target_commitish：否则 tag 移到新提交后，
        # Release 仍关联旧 commit —— 平台上的包与仓库代码就对不上。
        _gt_req("PATCH",
                f"https://gitee.com/api/v5/repos/{GT_REPO}/releases/{rel['id']}", token,
                {
                    "tag_name": tag,
                    "name": f"阿波工具箱 {tag}",
                    "body": notes,
                    "target_commitish": commit or "master",
                    "prerelease": "false",
                })
        print("    复用已有 Release（已同步 target_commitish 与说明）")

    rel_id = rel["id"]
    # 同名附件先删后传（Gitee 附件上限 100MB / 单仓库 1GB）。
    # ⚠️ Release 对象里的 assets 不带附件 id，必须查 attach_files 列表才拿得到 id；
    #    且上传中断时服务端可能已落盘，先删干净再传，避免出现多个同名附件。
    existing = _gt_req(
        "GET", f"https://gitee.com/api/v5/repos/{GT_REPO}/releases/{rel_id}/attach_files",
        token, {"per_page": "100"},
    ) or []
    for asset in existing:
        if asset.get("name") == name:
            _gt_req("DELETE",
                    f"https://gitee.com/api/v5/repos/{GT_REPO}/releases/{rel_id}/attach_files/{asset['id']}",
                    token)
            print(f"    已删除旧附件 {name}（id={asset['id']}）")

    _curl_upload(
        f"https://gitee.com/api/v5/repos/{GT_REPO}/releases/{rel_id}/attach_files",
        ["-F", f"access_token={token}", "-F", f"file=@{zip_path}"],
        "上传附件到 Gitee",
    )
    url = f"https://gitee.com/{GT_REPO}/releases/download/{tag}/{name}"
    print(f"    Gitee 发行完成：{url}")
    return url
