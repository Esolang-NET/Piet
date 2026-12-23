#!/usr/bin/env python3
"""Build and verify .mcpb (MCP Bundle) packages for dotnet-piet-mcp.

Subcommands:
  install-cli       Download the pinned mcpb.cli tool package, verify its
                    SHA-256, and install it from that local copy only.
  build             Stage, validate, and pack one .mcpb per RID from the
                    RID tool packages, embedding static initialize /
                    tools/list responses captured from the host-RID
                    executable, then smoke-test the host-RID bundle.
  inject-registry   Append registryType "mcpb" packages (GitHub Release
                    asset URL + SHA-256) to a submission copy of
                    server.json for the MCP Registry.

The bundles hold the Native AOT executable plus the libSkiaSharp it
needs for image decoding/conversion, side by side under server/ --
the same flat layout as the standalone executable zips, so the
native loader finds the library next to the executable.
"""

import argparse
import base64
import hashlib
import http.client
import json
import os
import queue
import re
import struct
import subprocess
import sys
import tempfile
import threading
import urllib.request
import zipfile
import zlib
from pathlib import Path

# Pinned deliberately; bump by hand. mcpb.cli is the .NET MCP Bundle
# CLI (https://github.com/asklar/mcpb, MIT). The hash is the SHA-256
# of the NuGet package file; it was cross-checked against the
# packageHash (SHA-512) in the NuGet catalog entry for 0.3.5 when
# pinned. The package has no dependencies, so installing from the
# verified local copy alone (--source) needs no other downloads.
MCPB_CLI_VERSION = "0.3.5"
MCPB_CLI_SHA256 = "5a62d83e8f87582024871d413de020ced8603a1c15f185f831b6b448629e975f"
MCPB_CLI_PACKAGE = "mcpb.cli"
MCPB_CLI_VERSION_STRING = "0.3.5+b69dcabc062903e1e883aac77ab6295e245263c8"
EXPECTED_TOOLS = ["piet_run", "piet_step", "piet_state", "piet_parse"]
REPO_ROOT = Path(__file__).resolve().parents[2]

TOOL = "dotnet-piet-mcp"
RIDS = ["win-x64", "linux-x64", "osx-x64", "osx-arm64"]
PLATFORMS = {"win-x64": "win32", "linux-x64": "linux", "osx-x64": "darwin", "osx-arm64": "darwin"}
LIBRARIES = {
    "win-x64": "libSkiaSharp.dll",
    "linux-x64": "libSkiaSharp.so",
    "osx-x64": "libSkiaSharp.dylib",
    "osx-arm64": "libSkiaSharp.dylib",
}
FALLBACK = (
    "On platforms or architectures without a bundle, run the same server "
    "from NuGet instead: `dnx dotnet-piet-mcp`."
)


def fail(message):
    raise SystemExit(f"error: {message}")


def exe_name(rid):
    return f"{TOOL}.exe" if rid.startswith("win-") else TOOL


# ---------------------------------------------------------------- probe

def probe(executable, extra_call=None, timeout=60):
    """Run initialize + tools/list (plus an optional tools/call) over stdio.

    Returns {request_id: result}. Fails on JSON-RPC errors, a closed
    stdout, a response that does not arrive within the timeout, a
    server that does not exit after stdin closes, or a non-zero exit.
    Server-initiated notifications are skipped.
    """
    requests = [
        {
            "jsonrpc": "2.0",
            "id": 1,
            "method": "initialize",
            "params": {
                "protocolVersion": "2025-06-18",
                "capabilities": {},
                "clientInfo": {"name": "mcpb-bundle-probe", "version": "1.0.0"},
            },
        },
        {"jsonrpc": "2.0", "method": "notifications/initialized"},
        {"jsonrpc": "2.0", "id": 2, "method": "tools/list", "params": {}},
    ]
    if extra_call is not None:
        requests.append(
            {
                "jsonrpc": "2.0",
                "id": 3,
                "method": "tools/call",
                "params": {"name": extra_call[0], "arguments": extra_call[1]},
            }
        )

    proc = subprocess.Popen(
        [str(executable)],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        text=True,
        encoding="utf-8",
        bufsize=1,
    )
    lines = queue.Queue()
    stderr_lines = []

    def read_stdout():
        try:
            for line in proc.stdout:
                lines.put(line)
        finally:
            lines.put(None)

    def read_stderr():
        for line in proc.stderr:
            stderr_lines.append(line.rstrip())

    threading.Thread(target=read_stdout, daemon=True).start()
    stderr_thread = threading.Thread(target=read_stderr, daemon=True)
    stderr_thread.start()

    def diagnostics():
        stderr_thread.join(timeout=2)
        return f"stderr: {stderr_lines}"

    responses = {}
    failure = None
    try:
        for request in requests:
            try:
                proc.stdin.write(json.dumps(request, separators=(",", ":")) + "\n")
                proc.stdin.flush()
            except (BrokenPipeError, OSError) as error:
                failure = (
                    f"{executable}: stdin closed while sending "
                    f"{request['method']}: {error}; {diagnostics()}"
                )
                break
            if "id" not in request:
                continue
            while True:
                try:
                    line = lines.get(timeout=timeout)
                except queue.Empty:
                    failure = (
                        f"{executable}: no response to {request['method']} within "
                        f"{timeout}s; {diagnostics()}"
                    )
                    break
                if line is None:
                    failure = (
                        f"{executable}: closed stdout waiting for "
                        f"{request['method']}; {diagnostics()}"
                    )
                    break
                message = json.loads(line)
                if message.get("id") != request["id"]:
                    continue  # server-initiated notification; keep waiting
                if "error" in message:
                    failure = (
                        f"{executable}: {request['method']} returned error: "
                        f"{message['error']}"
                    )
                else:
                    responses[request["id"]] = message["result"]
                break
            if failure:
                break
    finally:
        try:
            proc.stdin.close()
        except Exception:
            pass
        try:
            proc.wait(timeout=10)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait(timeout=10)
            if failure is None:
                failure = (
                    f"{executable}: did not exit within 10s of stdin closing; "
                    f"{diagnostics()}"
                )
    if failure is None and proc.returncode != 0:
        failure = f"{executable}: exited with code {proc.returncode}; {diagnostics()}"
    if failure is not None:
        fail(failure)
    return responses


def check_probe(executable, initialize, tools_list, expect_version=None):
    server_info = initialize.get("serverInfo") or {}
    if server_info.get("name") != TOOL:
        fail(f"{executable}: serverInfo.name is {server_info.get('name')!r}, expected {TOOL!r}")
    if expect_version is not None and server_info.get("version") != expect_version:
        fail(
            f"{executable}: serverInfo.version is {server_info.get('version')!r}, "
            f"expected {expect_version!r}"
        )
    tool_names = [tool.get("name") for tool in tools_list.get("tools", [])]
    if tool_names != EXPECTED_TOOLS:
        fail(f"{executable}: tools/list returned {tool_names}, expected {EXPECTED_TOOLS}")
    return server_info


# ------------------------------------------------------------------ png

def _png_chunks(data):
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        fail("icon is not a PNG file")
    pos = 8
    while pos < len(data):
        (length,) = struct.unpack(">I", data[pos : pos + 4])
        kind = data[pos + 4 : pos + 8]
        yield kind, data[pos + 8 : pos + 8 + length]
        pos += 12 + length


def png_size(data):
    for kind, chunk in _png_chunks(data):
        if kind == b"IHDR":
            width, height = struct.unpack(">II", chunk[:8])
            return width, height
    fail("icon PNG has no IHDR chunk")


def _chunk(kind, payload):
    return (
        struct.pack(">I", len(payload))
        + kind
        + payload
        + struct.pack(">I", zlib.crc32(kind + payload) & 0xFFFFFFFF)
    )


def resize_png_512(data):
    """Return the icon as a 512x512 PNG (the size mcpb validate asks for).

    Minimal stdlib-only decoder/encoder for 8-bit non-interlaced PNGs
    (gray, gray+alpha, RGB, RGBA); anything else fails, since the
    manifest declares 512x512 and verify_bundle asserts it.
    """
    width, height = png_size(data)
    if (width, height) == (512, 512):
        return data
    ihdr = None
    idat = b""
    for kind, chunk in _png_chunks(data):
        if kind == b"IHDR":
            ihdr = chunk
        elif kind == b"IDAT":
            idat += chunk
    bit_depth, color_type, _, _, interlace = ihdr[8], ihdr[9], ihdr[10], ihdr[11], ihdr[12]
    channels = {0: 1, 2: 3, 4: 2, 6: 4}.get(color_type)
    if bit_depth != 8 or channels is None or interlace != 0:
        fail(
            f"icon PNG (bit depth {bit_depth}, color type {color_type}, "
            f"interlace {interlace}) cannot be resized to 512x512"
        )

    raw = zlib.decompress(idat)
    stride = width * channels
    rows = []
    prev = bytearray(stride)
    pos = 0
    for _ in range(height):
        filter_type = raw[pos]
        pos += 1
        row = bytearray(raw[pos : pos + stride])
        pos += stride
        for i in range(stride):
            left = row[i - channels] if i >= channels else 0
            up = prev[i]
            up_left = prev[i - channels] if i >= channels else 0
            if filter_type == 1:
                row[i] = (row[i] + left) & 0xFF
            elif filter_type == 2:
                row[i] = (row[i] + up) & 0xFF
            elif filter_type == 3:
                row[i] = (row[i] + (left + up) // 2) & 0xFF
            elif filter_type == 4:
                p = left + up - up_left
                pa, pb, pc = abs(p - left), abs(p - up), abs(p - up_left)
                predictor = left if pa <= pb and pa <= pc else up if pb <= pc else up_left
                row[i] = (row[i] + predictor) & 0xFF
            elif filter_type != 0:
                fail(f"icon PNG uses unknown filter type {filter_type}")
        rows.append(bytes(row))
        prev = row

    def pixel(x, y):
        offset = x * channels
        values = rows[y][offset : offset + channels]
        if channels == 4:
            return values
        if channels == 3:
            return values + b"\xff"
        if channels == 2:
            return bytes((values[0], values[0], values[0], values[1]))
        return bytes((values[0], values[0], values[0], 0xFF))

    # Bilinear resize to 512x512.
    out_rows = []
    for oy in range(512):
        sy = (oy + 0.5) * height / 512 - 0.5
        y0 = max(0, min(height - 1, int(sy // 1)))
        y1 = min(height - 1, y0 + 1)
        fy = min(1.0, max(0.0, sy - y0))
        out = bytearray()
        for ox in range(512):
            sx = (ox + 0.5) * width / 512 - 0.5
            x0 = max(0, min(width - 1, int(sx // 1)))
            x1 = min(width - 1, x0 + 1)
            fx = min(1.0, max(0.0, sx - x0))
            corners = (pixel(x0, y0), pixel(x1, y0), pixel(x0, y1), pixel(x1, y1))
            for c in range(4):
                top = corners[0][c] * (1 - fx) + corners[1][c] * fx
                bottom = corners[2][c] * (1 - fx) + corners[3][c] * fx
                out.append(round(top * (1 - fy) + bottom * fy))
        out_rows.append(b"\x00" + bytes(out))

    return (
        b"\x89PNG\r\n\x1a\n"
        + _chunk(b"IHDR", struct.pack(">IIBBBBB", 512, 512, 8, 6, 0, 0, 0))
        + _chunk(b"IDAT", zlib.compress(b"".join(out_rows), 9))
        + _chunk(b"IEND", b"")
    )


# ------------------------------------------------------------ install-cli

def cmd_install_cli(args):
    tool_path = Path(args.tool_path)
    tool_path.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        package = Path(tmp) / f"{MCPB_CLI_PACKAGE}.{MCPB_CLI_VERSION}.nupkg"
        url = (
            "https://api.nuget.org/v3-flatcontainer/"
            f"{MCPB_CLI_PACKAGE}/{MCPB_CLI_VERSION}/"
            f"{MCPB_CLI_PACKAGE}.{MCPB_CLI_VERSION}.nupkg"
        )
        print(f"Downloading {url}", flush=True)
        data = None
        for attempt in range(1, 4):
            try:
                with urllib.request.urlopen(url, timeout=60) as response:
                    data = response.read()
                break
            except (OSError, http.client.HTTPException) as error:
                if attempt == 3:
                    fail(f"downloading {url} failed after 3 attempts: {error}")
                print(f"attempt {attempt} failed ({error}); retrying", flush=True)
        digest = hashlib.sha256(data).hexdigest()
        if digest != MCPB_CLI_SHA256:
            fail(
                f"{MCPB_CLI_PACKAGE} {MCPB_CLI_VERSION} SHA-256 mismatch: "
                f"expected {MCPB_CLI_SHA256}, got {digest}"
            )
        package.write_bytes(data)
        # --source replaces all configured sources, so the tool is
        # installed from the hash-verified local copy only.
        # --allow-roll-forward: the tool targets net8.0 while the
        # workflows install newer SDKs only.
        subprocess.run(
            [
                args.dotnet,
                "tool",
                "install",
                MCPB_CLI_PACKAGE,
                "--version",
                MCPB_CLI_VERSION,
                "--tool-path",
                str(tool_path),
                "--source",
                tmp,
                "--allow-roll-forward",
            ],
            check=True,
        )
    exe = tool_path / ("mcpb.exe" if os.name == "nt" else "mcpb")
    if not exe.is_file():
        fail(f"mcpb CLI not found after install: {exe}")
    env = dict(os.environ, DOTNET_ROLL_FORWARD="LatestMajor")
    version = subprocess.run(
        [str(exe), "--version"], check=True, capture_output=True, text=True,
        encoding="utf-8", env=env,
    ).stdout.strip()
    if version != MCPB_CLI_VERSION_STRING:
        fail(f"mcpb CLI --version is {version!r}, expected {MCPB_CLI_VERSION_STRING!r}")
    print(f"Installed mcpb CLI {MCPB_CLI_VERSION} at {exe}")


# ------------------------------------------------------------------ build

def extract_tool(nupkg, rid, destination):
    """Extract the executable and libSkiaSharp from a RID tool package."""
    exe = exe_name(rid)
    lib = LIBRARIES[rid]
    with zipfile.ZipFile(nupkg) as archive:
        names = set(archive.namelist())
        for name in (exe, lib):
            member = f"tools/any/{rid}/{name}"
            if member not in names:
                fail(f"{nupkg}: missing {member}")
            target = destination / name
            target.write_bytes(archive.read(member))
            target.chmod(0o755)


def manifest_for(rid, version, server_json, initialize, tools_list):
    exe = exe_name(rid)
    description = f"{server_json['description']} {FALLBACK}"
    long_description = initialize.get("instructions") or server_json["description"]
    long_description = f"{long_description}\n\n{FALLBACK}"
    return {
        "$schema": "https://raw.githubusercontent.com/modelcontextprotocol/mcpb/main/dist/mcpb-manifest-v0.3.schema.json",
        "manifest_version": "0.3",
        "name": initialize["serverInfo"]["name"],
        "display_name": initialize["serverInfo"].get("title") or TOOL,
        "version": version,
        "description": description,
        "long_description": long_description,
        "author": {"name": "Esolang-NET", "url": "https://github.com/Esolang-NET"},
        "repository": {"type": "git", "url": "https://github.com/Esolang-NET/Piet.git"},
        "homepage": "https://github.com/Esolang-NET/Piet",
        "documentation": "https://github.com/Esolang-NET/Piet/blob/main/Interpreter.Mcp/README.md",
        "support": "https://github.com/Esolang-NET/Piet/issues",
        "icon": "icon.png",
        "icons": [{"src": "icon.png", "size": "512x512"}],
        "server": {
            "type": "binary",
            "entry_point": f"server/{exe}",
            "mcp_config": {"command": "${__dirname}/server/" + exe, "args": [], "env": {}},
        },
        "tools": [
            {"name": tool["name"], "description": tool["description"]}
            for tool in tools_list["tools"]
        ],
        "tools_generated": False,
        "keywords": ["piet", "piet++", "esolang", "mcp", "dotnet"],
        "license": "MIT",
        "compatibility": {"platforms": [PLATFORMS[rid]]},
        "_meta": {
            "com.microsoft.windows": {
                "static_responses": {"initialize": initialize, "tools/list": tools_list}
            }
        },
    }



def fix_bundle_modes(bundle):
    """Restore executable bits that mcpb pack drops.

    The .NET mcpb CLI writes every zip entry as 0644 (its ZipArchive
    entries carry no Unix mode), so an unpacked linux/osx server
    would not be executable. Rewrite the bundle with 0755 on the
    server/ entries, preserving names, order, timestamps, and
    compression. The bundle is unsigned at this point; if signing is
    added later it must happen after this rewrite.
    """
    with zipfile.ZipFile(bundle) as archive:
        entries = [(info, archive.read(info.filename)) for info in archive.infolist()]
    tmp = bundle.with_suffix(".mcpb.tmp")
    with zipfile.ZipFile(tmp, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for info, data in entries:
            fixed = zipfile.ZipInfo(info.filename, date_time=info.date_time)
            fixed.compress_type = info.compress_type
            fixed.create_system = 3
            if info.is_dir():
                mode = 0o040755
            elif info.filename.startswith("server/"):
                mode = 0o100755
            else:
                mode = 0o100644
            fixed.external_attr = mode << 16
            archive.writestr(fixed, data)
    tmp.replace(bundle)


def verify_bundle(bundle, rid, manifest, mcpb_cli):
    exe = exe_name(rid)
    lib = LIBRARIES[rid]
    required = {"manifest.json", "icon.png", "LICENSE", f"server/{exe}", f"server/{lib}"}
    with zipfile.ZipFile(bundle) as archive:
        infolist = archive.infolist()
        infos = {info.filename: info for info in infolist}
        if set(infos) != required or len(infolist) != len(required):
            fail(
                f"{bundle}: bundle entries {sorted(infos)} do not match "
                f"expected {sorted(required)}"
            )
        for name in required:
            if infos[name].file_size == 0:
                fail(f"{bundle}: empty bundle entry: {name}")
            if infos[name].create_system != 3:
                fail(f"{bundle}: entry {name} is not a Unix zip entry")
        bundled_manifest = json.loads(archive.read("manifest.json"))
        if bundled_manifest != manifest:
            fail(f"{bundle}: bundled manifest.json differs from the staged manifest")
        icon_size = png_size(archive.read("icon.png"))
        if icon_size != (512, 512):
            fail(f"{bundle}: bundled icon is {icon_size[0]}x{icon_size[1]}, expected 512x512")
        if not rid.startswith("win-"):
            for name in (f"server/{exe}", f"server/{lib}"):
                mode = infos[name].external_attr >> 16
                if not mode & 0o111:
                    fail(f"{bundle}: {name} lost its executable bit in the bundle")
    # The zip was rewritten after packing; make sure the mcpb CLI
    # still reads the rewritten bundle.
    subprocess.run([mcpb_cli, "info", str(bundle)], check=True,
                   capture_output=True, text=True, encoding="utf-8")


def smoke_bundle(bundle, rid, manifest):
    """Unpack the host-RID bundle and compare it against the static responses.

    The piet_parse call renders a PNG through SkiaSharp, so it also
    proves the bundled libSkiaSharp loads from beside the executable.
    """
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        with zipfile.ZipFile(bundle) as archive:
            for info in archive.infolist():
                if info.is_dir():
                    continue
                target = root / info.filename
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(archive.read(info.filename))
                mode = info.external_attr >> 16
                if mode:
                    target.chmod(mode & 0o777)
        executable = root / manifest["server"]["entry_point"]
        responses = probe(
            executable,
            extra_call=("piet_parse", {"source": "l_ C", "codelSize": 2}),
        )
    static = manifest["_meta"]["com.microsoft.windows"]["static_responses"]
    if responses[1] != static["initialize"]:
        fail(f"{bundle}: actual initialize differs from the static response")
    if responses[2] != static["tools/list"]:
        fail(f"{bundle}: actual tools/list differs from the static response")
    if responses[3].get("isError"):
        fail(f"{bundle}: piet_parse smoke call returned isError")
    structured = responses[3].get("structuredContent") or {}
    image = structured.get("imageBase64") or ""
    try:
        png = base64.b64decode(image, validate=True)
    except ValueError:
        png = b""
    if structured.get("status") != "completed" or not png.startswith(b"\x89PNG\r\n\x1a\n"):
        fail(f"{bundle}: piet_parse smoke call did not render a PNG: {structured.get('status')}")
    print(f"Smoke OK: {bundle.name} (initialize/tools/list match static, piet_parse rendered)")


def cmd_build(args):
    nupkg_dir = Path(args.nupkg_dir)
    output_dir = Path(args.output_dir)
    output_dir.mkdir(parents=True, exist_ok=True)
    rids = args.rids.split(",") if args.rids else list(RIDS)
    for rid in rids:
        if rid not in RIDS:
            fail(f"unsupported RID: {rid}")
    if args.host_rid not in rids:
        fail(f"host RID {args.host_rid} must be one of the built RIDs: {rids}")

    if args.tag:
        if not re.fullmatch(r"v[0-9][^/\s]*", args.tag):
            fail(f"release tag must look like v<version>, got: {args.tag}")
        tag = args.tag
        version = tag[1:]
    else:
        candidates = sorted(nupkg_dir.glob(f"{TOOL}.{args.host_rid}.*.nupkg"))
        if len(candidates) != 1:
            fail(
                f"expected exactly one {TOOL}.{args.host_rid}.<version>.nupkg "
                f"in {nupkg_dir}, found: {[c.name for c in candidates]}"
            )
        version = candidates[0].name[len(f"{TOOL}.{args.host_rid}.") : -len(".nupkg")]
        tag = f"v{version}"

    server_json = json.loads(Path(args.server_json).read_text(encoding="utf-8"))
    if server_json.get("version") != version:
        fail(
            f"{args.server_json} version is {server_json.get('version')!r}, "
            f"expected {version!r} (from tag {tag}); bump server.json with the release"
        )
    icon = resize_png_512(Path(args.icon).read_bytes())
    license_text = Path(args.license).read_bytes()

    def nupkg_for(rid):
        path = nupkg_dir / f"{TOOL}.{rid}.{version}.nupkg"
        if not path.is_file():
            fail(f"expected RID tool package not found: {path} (tag {tag} does not match the package version?)")
        return path

    # Capture the static responses from the host-RID executable; the
    # tool definitions are platform-independent, so every RID's
    # manifest embeds the same responses.
    with tempfile.TemporaryDirectory() as tmp:
        host_dir = Path(tmp)
        extract_tool(nupkg_for(args.host_rid), args.host_rid, host_dir)
        responses = probe(host_dir / exe_name(args.host_rid))
    initialize, tools_list = responses[1], responses[2]
    check_probe(exe_name(args.host_rid), initialize, tools_list, expect_version=version)

    bundles = []
    with tempfile.TemporaryDirectory() as tmp:
        for rid in rids:
            stage = Path(tmp) / rid
            (stage / "server").mkdir(parents=True)
            extract_tool(nupkg_for(rid), rid, stage / "server")
            manifest = manifest_for(rid, version, server_json, initialize, tools_list)
            (stage / "manifest.json").write_text(
                json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
            )
            (stage / "icon.png").write_bytes(icon)
            (stage / "LICENSE").write_bytes(license_text)

            bundle = output_dir / f"{TOOL}-{tag}-{rid}.mcpb"
            bundle.unlink(missing_ok=True)
            subprocess.run([args.mcpb_cli, "validate", str(stage / "manifest.json")], check=True)
            # --no-discover: packing must not execute the bundled
            # server (other RIDs cannot run on this host); the tools
            # list and static responses above already came from the
            # host-RID executable, and the host bundle is smoke-tested
            # below.
            subprocess.run(
                [args.mcpb_cli, "pack", "--no-discover", str(stage), str(bundle)],
                check=True,
            )
            if not bundle.is_file() or bundle.stat().st_size == 0:
                fail(f"mcpb pack did not produce {bundle}")
            fix_bundle_modes(bundle)
            verify_bundle(bundle, rid, manifest, args.mcpb_cli)
            bundles.append((rid, bundle, manifest))
            print(f"Packed {bundle} ({bundle.stat().st_size} bytes)")

    if len(bundles) != len(rids):
        fail(f"expected {len(rids)} .mcpb bundles, produced {len(bundles)}")
    for rid, bundle, manifest in bundles:
        if rid == args.host_rid:
            smoke_bundle(bundle, rid, manifest)


# --------------------------------------------------------- inject-registry

def cmd_inject_registry(args):
    server_json = json.loads(Path(args.server_json).read_text(encoding="utf-8"))
    version = server_json.get("version")
    if not version:
        fail(f"{args.server_json} has no version")
    assets = json.loads(Path(args.assets_json).read_text(encoding="utf-8"))
    # Accept either a bare asset list or a GitHub release object.
    if isinstance(assets, dict):
        assets = assets.get("assets", [])
    by_name = {asset["name"]: asset for asset in assets}
    assets_dir = Path(args.assets_dir)

    packages = []
    for rid in RIDS:
        name = f"{TOOL}-v{version}-{rid}.mcpb"
        asset = by_name.get(name)
        if asset is None:
            fail(
                f"GitHub Release v{version} has no asset {name}; "
                "the .mcpb bundles must be uploaded before publishing to the MCP Registry"
            )
        url = asset.get("browser_download_url", "")
        expected_url = (
            f"https://github.com/Esolang-NET/Piet/releases/download/v{version}/{name}"
        )
        if url != expected_url:
            fail(f"unexpected download URL for {name}: {url!r}, expected {expected_url!r}")
        local = assets_dir / name
        if not local.is_file() or local.stat().st_size == 0:
            fail(f"downloaded asset not found or empty: {local}")
        with zipfile.ZipFile(local) as archive:
            bundled = json.loads(archive.read("manifest.json"))
        if bundled.get("name") != TOOL or bundled.get("version") != version:
            fail(
                f"{name}: bundled manifest name/version is "
                f"{bundled.get('name')!r}/{bundled.get('version')!r}, "
                f"expected {TOOL!r}/{version!r}"
            )
        digest = hashlib.sha256(local.read_bytes()).hexdigest()
        packages.append(
            {
                "registryType": "mcpb",
                "identifier": url,
                "fileSha256": digest,
                "version": version,
                "transport": {"type": "stdio"},
            }
        )
        print(f"{name}: {url} sha256={digest}")

    existing = server_json.get("packages", [])
    if any(package.get("registryType") == "mcpb" for package in existing):
        fail(f"{args.server_json} already contains mcpb packages; refusing to duplicate them")
    server_json["packages"] = existing + packages
    final = server_json["packages"]
    if (
        len(final) != 5
        or sum(1 for pkg in final if pkg.get("registryType") == "nuget") != 1
        or sum(1 for pkg in final if pkg.get("registryType") == "mcpb") != 4
        or any(
            not re.fullmatch(r"[0-9a-f]{64}", pkg.get("fileSha256", ""))
            or pkg.get("version") != version
            or (pkg.get("transport") or {}).get("type") != "stdio"
            for pkg in final
            if pkg.get("registryType") == "mcpb"
        )
    ):
        fail("generated submission server.json does not carry 1 nuget + 4 mcpb packages")
    output = Path(args.output)
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(server_json, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"Wrote {output} with {len(existing)} existing + {len(packages)} mcpb packages")


def cmd_probe(args):
    """Probe one executable (with libSkiaSharp beside it), e.g. the
    win-x64 release build on its own runner."""
    responses = probe(
        args.executable,
        extra_call=("piet_parse", {"source": "l_ C", "codelSize": 2}),
    )
    check_probe(args.executable, responses[1], responses[2],
                expect_version=args.expect_version)
    if responses[3].get("isError"):
        fail(f"{args.executable}: piet_parse probe returned isError")
    structured = responses[3].get("structuredContent") or {}
    try:
        png = base64.b64decode(structured.get("imageBase64") or "", validate=True)
    except ValueError:
        png = b""
    if structured.get("status") != "completed" or not png.startswith(b"\x89PNG\r\n\x1a\n"):
        fail(f"{args.executable}: piet_parse probe did not render a PNG")
    print(f"Probe OK: {args.executable} (initialize/tools/list/piet_parse)")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    subparsers = parser.add_subparsers(dest="command", required=True)

    install = subparsers.add_parser("install-cli", help="install the pinned mcpb CLI")
    install.add_argument("--tool-path", required=True)
    install.add_argument("--dotnet", default="dotnet")
    install.set_defaults(func=cmd_install_cli)

    build = subparsers.add_parser("build", help="build .mcpb bundles from RID tool packages")
    build.add_argument("--nupkg-dir", required=True)
    build.add_argument("--output-dir", required=True)
    build.add_argument("--mcpb-cli", required=True)
    build.add_argument("--tag", help="release tag (v<version>); derived from the host package if omitted")
    build.add_argument("--host-rid", default="linux-x64")
    build.add_argument("--rids", help="comma-separated RIDs (default: all four)")
    build.add_argument("--icon", default=str(REPO_ROOT / "icon.png"))
    build.add_argument("--license", default=str(REPO_ROOT / "LICENSE"))
    build.add_argument(
        "--server-json",
        default=str(REPO_ROOT / "Interpreter.Mcp" / ".mcp" / "server.json"),
    )
    build.set_defaults(func=cmd_build)

    inject = subparsers.add_parser(
        "inject-registry", help="append mcpb packages to a submission server.json"
    )
    inject.add_argument("--server-json", required=True)
    inject.add_argument("--assets-dir", required=True)
    inject.add_argument("--assets-json", required=True, help="GitHub release JSON (gh api .../releases/tags/<tag>)")
    inject.add_argument("--output", required=True)
    inject.set_defaults(func=cmd_inject_registry)

    probe_parser = subparsers.add_parser(
        "probe", help="probe one MCP executable (initialize/tools/list/piet_parse)"
    )
    probe_parser.add_argument("--executable", required=True)
    probe_parser.add_argument("--expect-version")
    probe_parser.set_defaults(func=cmd_probe)

    args = parser.parse_args()
    args.func(args)


if __name__ == "__main__":
    main()
