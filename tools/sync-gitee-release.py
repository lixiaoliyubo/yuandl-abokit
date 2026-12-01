#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
把 GitHub Actions 构建好的产物同步到 Gitee Release。

背景：Gitee Go 免费版构建容器只有 2GiB，Vite 8/Rolldown 在 rendering chunks
阶段的原生内存会击穿上限被内核 SIGKILL，导致 Gitee 端自行构建发版长期失败。
根治：由 GitHub Actions（Windows runner，无此内存限制）构建，本脚本在 GitHub
Release 创建后，把同一个 zip 同步发布到 Gitee Release。Gitee 流水线不再自行
编译前端（见 .workflow/master-pipeline.yml）。

仅用 Python 标准库，无需 pip 依赖。所需环境变量：
  GITEE_TOKEN    Gitee 私人令牌（存 GitHub Secrets）
  VERSION        版本号（不含 v 前缀，如 0.1.24）
  ZIP_PATH       zip 产物路径
  CHANGELOG_PATH 发版说明文本路径（UTF-8）
  TARGET_COMMITISH 目标分支（可选，默认 master）
"""
import json
import mimetypes
import os
import socket
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

# Windows runner 的 Python stdout 默认 cp1252，print 中文会 UnicodeEncodeError。
# 强制 UTF-8（GitHub Actions 日志按 UTF-8 展示，本地 Linux/Mac 也无副作用）。
for _stream in (sys.stdout, sys.stderr):
    if hasattr(_stream, "reconfigure"):
        _stream.reconfigure(encoding="utf-8")

API = "https://gitee.com/api/v5/repos/lixiaoliyubo/abokit"


def die(msg):
    print(f"[sync-gitee] ERROR: {msg}", file=sys.stderr)
    sys.exit(1)


def api_request(url, method="GET", data=None, headers=None):
    """发 JSON 请求，返回解析后的对象。"""
    hdrs = {"Accept": "application/json", "User-Agent": "abokit-release-sync"}
    if headers:
        hdrs.update(headers)
    body = None
    if data is not None:
        body = json.dumps(data, ensure_ascii=False).encode("utf-8")
        hdrs["Content-Type"] = "application/json; charset=utf-8"
    req = urllib.request.Request(url, data=body, method=method, headers=hdrs)
    try:
        with urllib.request.urlopen(req, timeout=120) as resp:
            raw = resp.read()
            return json.loads(raw.decode("utf-8")) if raw else None
    except urllib.error.HTTPError as e:
        detail = e.read().decode("utf-8", "replace")
        die(f"HTTP {e.code} {method} {url}: {detail}")
    except urllib.error.URLError as e:
        die(f"网络错误 {method} {url}: {e.reason}")


def upload_asset(release_id, file_path, token, retries=3):
    """用 multipart/form-data 上传附件（Gitee 端点 /attach_files）。

    GitHub runner 到 Gitee 是跨境链路，27MB 附件偶发 socket 写超时，
    因此加长 socket 默认超时并重试（指数退避）。
    """
    boundary = "----AboKitBoundary" + uuid.uuid4().hex
    filename = os.path.basename(file_path)
    ctype = mimetypes.guess_type(filename)[0] or "application/octet-stream"
    with open(file_path, "rb") as f:
        file_bytes = f.read()

    parts = []
    parts.append(
        (
            f"--{boundary}\r\n"
            f'Content-Disposition: form-data; name="access_token"\r\n\r\n'
            f"{token}\r\n"
        ).encode("utf-8")
    )
    parts.append(
        (
            f"--{boundary}\r\n"
            f'Content-Disposition: form-data; name="file"; filename="{filename}"\r\n'
            f"Content-Type: {ctype}\r\n\r\n"
        ).encode("utf-8")
    )
    parts.append(file_bytes)
    parts.append(f"\r\n--{boundary}--\r\n".encode("utf-8"))
    body = b"".join(parts)

    url = f"{API}/releases/{release_id}/attach_files"
    socket.setdefaulttimeout(600)

    last_err = None
    for attempt in range(1, retries + 1):
        # 重试前先确认是否上次其实已上传成功（响应丢失会导致重复）：
        # 只要 release 已有同名附件就视为成功，保证幂等。
        if attempt > 1:
            current = api_request(
                f"{API}/releases/{release_id}?access_token={urllib.parse.quote(token)}"
            )
            if any((a.get("name") or "") == filename for a in current.get("assets", [])):
                print(f"[sync-gitee] 附件 {filename} 已存在（上次响应丢失），视为成功")
                return {"name": filename, "already": True}
        req = urllib.request.Request(
            url,
            data=body,
            method="POST",
            headers={
                "Content-Type": f"multipart/form-data; boundary={boundary}",
                "User-Agent": "abokit-release-sync",
                "Accept": "application/json",
            },
        )
        try:
            with urllib.request.urlopen(req, timeout=600) as resp:
                raw = resp.read()
                result = json.loads(raw.decode("utf-8")) if raw else {}
                print(
                    f"[sync-gitee] 已上传附件 {filename} "
                    f"({result.get('id', '?')})"
                )
                return result
        except urllib.error.HTTPError as e:
            detail = e.read().decode("utf-8", "replace")
            die(f"上传附件失败 HTTP {e.code}: {detail}")
        except (urllib.error.URLError, socket.timeout, TimeoutError) as e:
            last_err = e
            print(
                f"[sync-gitee] 上传第 {attempt}/{retries} 次失败: {e}，重试中..."
            )
            if attempt < retries:
                time.sleep(5 * attempt)
    die(f"上传附件失败（已重试 {retries} 次）: {last_err}")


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

    # 1) 找是否已有同 tag 的 Release（重跑幂等）
    releases = api_request(f"{API}/releases?access_token={urllib.parse.quote(token)}&per_page=100")
    existing = next((r for r in (releases or []) if r.get("tag_name") == tag), None)

    if existing:
        release_id = existing["id"]
        print(f"[sync-gitee] 更新已有 Release {tag} (id={release_id})")
        api_request(
            f"{API}/releases/{release_id}?access_token={urllib.parse.quote(token)}",
            method="PATCH",
            data={
                "tag_name": tag,
                "target_commitish": target,
                "name": name,
                "body": body,
                "prerelease": False,
            },
        )
    else:
        print(f"[sync-gitee] 创建 Release {tag}")
        created = api_request(
            f"{API}/releases?access_token={urllib.parse.quote(token)}",
            method="POST",
            data={
                "tag_name": tag,
                "target_commitish": target,
                "name": name,
                "body": body,
                "prerelease": False,
            },
        )
        release_id = created["id"]

    # 2) 上传 zip 附件（若已存在同名则跳过，保证幂等）
    final = api_request(
        f"{API}/releases/{release_id}?access_token={urllib.parse.quote(token)}"
    )
    already = any((a.get("name") or "").endswith(".zip") and "win-x64" in (a.get("name") or "") for a in final.get("assets", []))
    if already:
        print("[sync-gitee] 构建 zip 附件已存在，跳过上传")
    else:
        upload_asset(release_id, zip_path, token)

    print(f"[sync-gitee] 完成：{tag} -> {API}/releases/tag/{tag}")


if __name__ == "__main__":
    main()
