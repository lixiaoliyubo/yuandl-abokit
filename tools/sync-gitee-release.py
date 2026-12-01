#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
把 GitHub Actions 构建好的产物同步到 Gitee Release。

背景：Gitee Go 免费版构建容器只有 2GiB，Vite 8/Rolldown 在 rendering chunks
阶段的原生内存会击穿上限被内核 SIGKILL，导致 Gitee 端自行构建发版长期失败。
根治：由 GitHub Actions（Windows runner，无此内存限制）构建，本脚本在 GitHub
Release 创建后，把同一个 zip 同步发布到 Gitee Release。Gitee 流水线不再自行
编译前端（见 .workflow/master-pipeline.yml）。

仅用 Python 标准库 + curl（GitHub runner / 本机均有），无需 pip 依赖。
所需环境变量：
  GITEE_TOKEN       Gitee 私人令牌（存 GitHub Secrets）
  VERSION           版本号（不含 v 前缀，如 0.1.24）
  ZIP_PATH          zip 产物路径
  CHANGELOG_PATH    发版说明文本路径（UTF-8）
  TARGET_COMMITISH  目标分支（可选，默认 master）

⚠️ 境外 GitHub runner → 国内 Gitee 是跨境链路，大附件上传偶发超时/RST。
   因此：上传走 curl（--retry + 短 max-time），且上传失败只 warning、不阻断
   GitHub 发版（GitHub Release 一定成功，Gitee Release 仍创建，附件可补传）。
"""
import json
import os
import subprocess
import sys
import urllib.error
import urllib.parse
import urllib.request

# Windows runner 的 Python stdout 默认 cp1252，print 中文会 UnicodeEncodeError。
for _stream in (sys.stdout, sys.stderr):
    if hasattr(_stream, "reconfigure"):
        _stream.reconfigure(encoding="utf-8")

API = "https://gitee.com/api/v5/repos/lixiaoliyubo/abokit"


def die(msg):
    print(f"[sync-gitee] ERROR: {msg}", file=sys.stderr)
    sys.exit(1)


def api_request(url, method="GET", data=None, retries=3):
    """小 JSON 请求（GET/POST/PATCH），带短超时重试。"""
    hdrs = {"Accept": "application/json", "User-Agent": "abokit-release-sync"}
    body = None
    if data is not None:
        body = json.dumps(data, ensure_ascii=False).encode("utf-8")
        hdrs["Content-Type"] = "application/json; charset=utf-8"
    last = None
    for attempt in range(1, retries + 1):
        req = urllib.request.Request(url, data=body, method=method, headers=hdrs)
        try:
            with urllib.request.urlopen(req, timeout=60) as resp:
                raw = resp.read()
                return json.loads(raw.decode("utf-8")) if raw else None
        except urllib.error.HTTPError as e:
            detail = e.read().decode("utf-8", "replace")
            die(f"HTTP {e.code} {method}: {detail}")
        except (urllib.error.URLError, TimeoutError, OSError) as e:
            last = e
            if attempt < retries:
                print(f"[sync-gitee] {method} 第 {attempt}/{retries} 次失败: {e}，重试")
    die(f"{method} 请求失败（重试 {retries} 次）: {last}")


def upload_asset_curl(release_id, file_path, token):
    """用 curl 上传附件（跨境链路比 urllib 稳）：成功返回 dict，失败返回 (None, err)。"""
    url = f"{API}/releases/{release_id}/attach_files"
    cmd = [
        "curl", "-sS", "-X", "POST",
        "--retry", "5", "--retry-all-errors", "--retry-delay", "3",
        "--connect-timeout", "20", "--max-time", "300",
        "-F", f"access_token={token}",
        "-F", f"file=@{file_path}",
        url,
    ]
    try:
        r = subprocess.run(cmd, capture_output=True, text=True, timeout=400)
    except Exception as e:
        return None, str(e)
    if r.returncode != 0:
        return None, (r.stderr or "").strip()[:300]
    try:
        return json.loads(r.stdout), None
    except Exception:
        return None, (r.stdout or "").strip()[:300]


def main():
    token = os.environ.get("GITEE_TOKEN")
    version = os.environ.get("VERSION")
    zip_path = os.environ.get("ZIP_PATH")
    changelog_path = os.environ.get("CHANGELOG_PATH")
    target = os.environ.get("TARGET_COMMITISH", "master")

    if not token:
        print("[sync-gitee] 未配置 GITEE_TOKEN，跳过 Gitee 同步（不影响 GitHub Release）")
        sys.exit(0)
    if not version:
        die("缺少 VERSION")
    if not zip_path or not os.path.isfile(zip_path):
        die(f"ZIP_PATH 不存在: {zip_path}")
    body = ""
    if changelog_path and os.path.isfile(changelog_path):
        with open(changelog_path, "r", encoding="utf-8") as f:
            body = f.read()
    tag = f"v{version}"
    name = f"阿波工具箱 {tag}"
    qtok = urllib.parse.quote(token)

    # 1) 找同 tag Release（一次 GET），复用其 assets 判断幂等，避免额外往返
    releases = api_request(f"{API}/releases?access_token={qtok}&per_page=100")
    existing = next((r for r in (releases or []) if r.get("tag_name") == tag), None)
    if existing:
        release_id = existing["id"]
        assets = existing.get("assets", [])
        print(f"[sync-gitee] 更新已有 Release {tag} (id={release_id})")
        api_request(
            f"{API}/releases/{release_id}?access_token={qtok}",
            method="PATCH",
            data={"tag_name": tag, "target_commitish": target,
                  "name": name, "body": body, "prerelease": False},
        )
    else:
        print(f"[sync-gitee] 创建 Release {tag}")
        created = api_request(
            f"{API}/releases?access_token={qtok}",
            method="POST",
            data={"tag_name": tag, "target_commitish": target,
                  "name": name, "body": body, "prerelease": False},
        )
        release_id = created["id"]
        assets = created.get("assets", [])

    # 2) 上传 zip 附件（幂等：已有 win-x64 zip 则跳过）。失败只 warning，不阻断发版。
    filename = os.path.basename(zip_path)
    has_zip = any("win-x64" in (a.get("name") or "") for a in assets)
    if has_zip:
        print(f"[sync-gitee] 构建 zip 附件已存在，跳过上传")
    else:
        print(f"[sync-gitee] 上传附件 {filename} ...")
        result, err = upload_asset_curl(release_id, zip_path, token)
        if err:
            print(
                f"[sync-gitee] WARNING: 附件上传失败（Gitee Release 已创建，"
                f"可稍后补传，不影响 GitHub 发版）: {err}",
                file=sys.stderr,
            )
        else:
            print(f"[sync-gitee] 已上传附件 {filename} (id={result.get('id', '?')})")

    print(f"[sync-gitee] 完成：{tag} -> {API}/releases/tag/{tag}")


if __name__ == "__main__":
    main()
