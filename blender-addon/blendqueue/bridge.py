"""Pure-Python IPC bridge and auto-launcher for blendQueue.

Uses only the Python standard library so the add-on works across Python 3.11
(Blender 4.5 / 5.0), Python 3.13 (Blender 5.1 / 5.2+), and future versions
without compiled wheels or external dependencies.
"""

from __future__ import annotations

from dataclasses import dataclass
import json
import os
import shutil
import socket
import subprocess
import sys
from typing import Any


@dataclass(frozen=True)
class BridgeResult:
    ok: bool
    launched: bool
    message: str
    added_count: int = 0
    queue_count: int = 0
    executable_path: str = ""


def _get_ci(data: dict[str, Any], *keys: str, default: Any = None) -> Any:
    """Case-insensitive dictionary lookup supporting both camelCase and PascalCase keys."""
    for key in keys:
        if key in data:
            return data[key]
    lowered = {k.lower(): v for k, v in data.items()}
    for key in keys:
        if key.lower() in lowered:
            return lowered[key.lower()]
    return default


def get_settings_dir() -> str:
    """Return the blendQueue settings directory matching .NET SpecialFolder.ApplicationData."""
    if sys.platform == "win32":
        base = os.environ.get("APPDATA") or os.path.expanduser("~")
    elif sys.platform == "darwin":
        base = os.path.join(os.path.expanduser("~"), "Library", "Application Support")
    else:
        base = os.environ.get("XDG_CONFIG_HOME") or os.path.join(os.path.expanduser("~"), ".config")
    return os.path.join(base, "blendQueue")


def get_bridge_file_path() -> str:
    return os.path.join(get_settings_dir(), "bridge.json")


def read_bridge_info(bridge_file: str | None = None) -> dict[str, Any] | None:
    path = bridge_file or get_bridge_file_path()
    if not path or not os.path.isfile(path):
        return None
    try:
        with open(path, "r", encoding="utf-8") as fh:
            raw = json.load(fh)
        if not isinstance(raw, dict):
            return None
        return {
            "protocolVersion": int(_get_ci(raw, "protocolVersion", "ProtocolVersion", default=1) or 1),
            "executablePath": str(_get_ci(raw, "executablePath", "ExecutablePath", default="") or "").strip(),
            "port": int(_get_ci(raw, "port", "Port", default=0) or 0),
            "token": str(_get_ci(raw, "token", "Token", default="") or "").strip(),
            "pid": int(_get_ci(raw, "pid", "Pid", default=0) or 0),
        }
    except (OSError, ValueError, TypeError):
        return None


def _normalize_candidate_path(path: str | None) -> str:
    if not path:
        return ""
    cleaned = os.path.expandvars(os.path.expanduser(path.strip().strip('"')))
    if not cleaned:
        return ""
    return os.path.abspath(cleaned)


def _common_executable_candidates() -> list[str]:
    candidates: list[str] = []
    home = os.path.expanduser("~")

    if sys.platform == "win32":
        local_app_data = os.environ.get("LOCALAPPDATA", "")
        program_files = os.environ.get("PROGRAMFILES", "")
        program_files_x86 = os.environ.get("PROGRAMFILES(X86)", "")

        for root in (
            os.path.join(local_app_data, "blendQueue") if local_app_data else "",
            os.path.join(local_app_data, "Programs", "blendQueue") if local_app_data else "",
            os.path.join(program_files, "blendQueue") if program_files else "",
            os.path.join(program_files_x86, "blendQueue") if program_files_x86 else "",
            os.path.join(home, "Desktop"),
            os.path.join(home, "Desktop", "blendQueue"),
            os.path.join(home, "Downloads"),
            os.path.join(home, "Downloads", "blendQueue"),
            os.path.join(home, "blendQueue"),
            r"C:\blendQueue",
        ):
            if root:
                candidates.append(os.path.join(root, "blendQueue.exe"))
    else:
        for root in (
            os.path.join(home, ".local", "bin"),
            os.path.join(home, "Applications", "blendQueue"),
            "/usr/local/bin",
            "/opt/blendQueue",
        ):
            candidates.append(os.path.join(root, "blendQueue"))

    return candidates


def find_executable(
    configured_path: str | None = None,
    bridge_file: str | None = None,
) -> str:
    """Locate the blendQueue executable using preferences, cached bridge.json, PATH, and common folders."""
    # 1. Explicit user preference
    explicit = _normalize_candidate_path(configured_path)
    if explicit:
        if os.path.isfile(explicit):
            return explicit
        if os.path.isdir(explicit):
            exe_name = "blendQueue.exe" if sys.platform == "win32" else "blendQueue"
            nested = os.path.join(explicit, exe_name)
            if os.path.isfile(nested):
                return nested

    # 2. Cached path written automatically whenever blendQueue has been opened at least once
    info = read_bridge_info(bridge_file=bridge_file)
    if info:
        cached = _normalize_candidate_path(info.get("executablePath"))
        if cached and os.path.isfile(cached):
            return cached

    # 3. System PATH
    for name in ("blendQueue.exe", "blendQueue"):
        found = shutil.which(name)
        if found and os.path.isfile(found):
            return os.path.abspath(found)

    # 4. Common install/download locations
    for candidate in _common_executable_candidates():
        if os.path.isfile(candidate):
            return os.path.abspath(candidate)

    return ""


def send_request_to_running_instance(
    request: dict[str, Any],
    bridge_file: str | None = None,
    timeout: float = 1.5,
) -> dict[str, Any] | None:
    """Send a single-line JSON request to a running blendQueue instance over 127.0.0.1."""
    info = read_bridge_info(bridge_file=bridge_file)
    if not info:
        return None

    port = info.get("port", 0)
    token = info.get("token", "")
    if not port or port <= 0 or not token:
        return None

    outbound = dict(request)
    outbound["token"] = token
    payload = (json.dumps(outbound, ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf-8")

    try:
        with socket.create_connection(("127.0.0.1", port), timeout=timeout) as sock:
            sock.settimeout(timeout)
            sock.sendall(payload)

            chunks: list[bytes] = []
            while True:
                data = sock.recv(4096)
                if not data:
                    break
                newline_idx = data.find(b"\n")
                if newline_idx >= 0:
                    chunks.append(data[:newline_idx])
                    break
                chunks.append(data)
                if sum(len(c) for c in chunks) > 262_144:
                    break

            raw_reply = b"".join(chunks).decode("utf-8", errors="replace").strip()
            if not raw_reply:
                return None
            parsed = json.loads(raw_reply)
            return parsed if isinstance(parsed, dict) else None
    except (OSError, ValueError, TypeError):
        return None


def ping_running_instance(
    bridge_file: str | None = None,
    timeout: float = 0.5,
) -> dict[str, Any] | None:
    reply = send_request_to_running_instance({"action": "ping"}, bridge_file=bridge_file, timeout=timeout)
    if reply and _get_ci(reply, "ok", "Ok", default=False):
        return reply
    return None


def build_launch_command(
    executable_path: str,
    job_payload: dict[str, Any] | None = None,
    focus_window: bool = True,
) -> list[str]:
    """Build CLI args to launch blendQueue with an initial .blend file and optional settings."""
    cmd = [executable_path]

    if not focus_window:
        cmd.append("--no-focus")

    if not job_payload:
        return cmd

    file_path = str(job_payload.get("filePath") or "").strip()
    if file_path:
        cmd.append(file_path)

    blender_exe = str(job_payload.get("blenderExecutablePath") or "").strip()
    if blender_exe:
        cmd.extend(["--blender", blender_exe])

    scene_name = str(job_payload.get("sceneName") or "").strip()
    if scene_name:
        cmd.extend(["--scene", scene_name])

    mode = str(job_payload.get("mode") or "").strip()
    if mode:
        cmd.extend(["--mode", mode])

    start_frame = job_payload.get("startFrame")
    if start_frame is not None:
        cmd.extend(["--start", str(int(start_frame))])

    end_frame = job_payload.get("endFrame")
    if end_frame is not None:
        cmd.extend(["--end", str(int(end_frame))])

    frame_step = job_payload.get("frameStep")
    if frame_step is not None and int(frame_step) > 1:
        cmd.extend(["--step", str(int(frame_step))])

    frame_spec = str(job_payload.get("frameSpec") or "").strip()
    if frame_spec:
        cmd.extend(["--frames", frame_spec])

    source_app = str(job_payload.get("sourceApp") or "").strip()
    if source_app:
        cmd.extend(["--source", source_app])

    return cmd


def launch_blendqueue(
    executable_path: str,
    job_payload: dict[str, Any] | None = None,
    focus_window: bool = True,
) -> subprocess.Popen[Any]:
    """Spawn blendQueue detached from Blender so closing Blender never terminates the queue."""
    cmd = build_launch_command(executable_path, job_payload=job_payload, focus_window=focus_window)
    cwd = os.path.dirname(executable_path) or None

    kwargs: dict[str, Any] = {
        "cwd": cwd,
        "stdin": subprocess.DEVNULL,
        "stdout": subprocess.DEVNULL,
        "stderr": subprocess.DEVNULL,
        "close_fds": True,
    }

    if sys.platform == "win32":
        detached = getattr(subprocess, "DETACHED_PROCESS", 0x00000008)
        new_group = getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0x00000200)
        kwargs["creationflags"] = detached | new_group
    else:
        kwargs["start_new_session"] = True

    return subprocess.Popen(cmd, **kwargs)


def add_blend_file(
    job_payload: dict[str, Any],
    configured_exe: str | None = None,
    focus_window: bool = True,
    bridge_file: str | None = None,
    timeout: float = 1.5,
) -> BridgeResult:
    """Send a .blend job to a running blendQueue instance, or auto-launch blendQueue if closed."""
    file_path = str(job_payload.get("filePath") or "").strip()
    if not file_path:
        return BridgeResult(
            ok=False,
            launched=False,
            message="No .blend file path provided.",
        )

    file_name = os.path.basename(file_path)

    # 1. Try sending directly to an already-open blendQueue instance
    reply = send_request_to_running_instance(
        {
            "action": "add",
            "focusWindow": bool(focus_window),
            "jobs": [job_payload],
            "rawPaths": [],
        },
        bridge_file=bridge_file,
        timeout=timeout,
    )
    if reply and _get_ci(reply, "ok", "Ok", default=False):
        added = int(_get_ci(reply, "addedCount", "AddedCount", default=1) or 0)
        queue_count = int(_get_ci(reply, "queueCount", "QueueCount", default=added) or 0)
        if added > 0:
            return BridgeResult(
                ok=True,
                launched=False,
                message=f"Added '{file_name}' to blendQueue ({queue_count} in queue).",
                added_count=added,
                queue_count=queue_count,
            )
        reply_msg = str(_get_ci(reply, "message", "Message", default="blendQueue rejected the file."))
        return BridgeResult(ok=False, launched=False, message=reply_msg)

    # 2. blendQueue is not running -> locate executable and launch it automatically
    exe = find_executable(configured_path=configured_exe, bridge_file=bridge_file)
    if not exe:
        return BridgeResult(
            ok=False,
            launched=False,
            message=(
                "Could not find blendQueue executable. "
                "Open blendQueue once for auto-detection, or set blendQueue.exe in Add-on Preferences."
            ),
        )

    try:
        launch_blendqueue(exe, job_payload=job_payload, focus_window=focus_window)
    except OSError as exc:
        return BridgeResult(
            ok=False,
            launched=False,
            message=f"Failed to launch blendQueue ({exe}): {exc}",
            executable_path=exe,
        )

    return BridgeResult(
        ok=True,
        launched=True,
        message=f"Launched blendQueue and added '{file_name}'.",
        added_count=1,
        queue_count=1,
        executable_path=exe,
    )


def open_blendqueue(
    configured_exe: str | None = None,
    bridge_file: str | None = None,
    timeout: float = 1.0,
) -> BridgeResult:
    """Focus blendQueue if already running, otherwise launch it."""
    reply = send_request_to_running_instance(
        {"action": "focus", "focusWindow": True},
        bridge_file=bridge_file,
        timeout=timeout,
    )
    if reply and _get_ci(reply, "ok", "Ok", default=False):
        queue_count = int(_get_ci(reply, "queueCount", "QueueCount", default=0) or 0)
        return BridgeResult(
            ok=True,
            launched=False,
            message="Focused running blendQueue window.",
            queue_count=queue_count,
        )

    exe = find_executable(configured_path=configured_exe, bridge_file=bridge_file)
    if not exe:
        return BridgeResult(
            ok=False,
            launched=False,
            message=(
                "Could not find blendQueue executable. "
                "Open blendQueue once for auto-detection, or set blendQueue.exe in Add-on Preferences."
            ),
        )

    try:
        launch_blendqueue(exe, job_payload=None, focus_window=True)
    except OSError as exc:
        return BridgeResult(
            ok=False,
            launched=False,
            message=f"Failed to launch blendQueue ({exe}): {exc}",
            executable_path=exe,
        )

    return BridgeResult(
        ok=True,
        launched=True,
        message="Launched blendQueue.",
        executable_path=exe,
    )
