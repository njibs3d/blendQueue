"""Unit and integration tests for the blendQueue Blender 4.5+/5.0+ add-on."""

from __future__ import annotations

import ast
import importlib.util
import json
import os
from pathlib import Path
import socket
import sys
import tempfile
import threading
import unittest
from unittest import mock
import zipfile

ADDON_ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ADDON_ROOT))

_bridge_spec = importlib.util.spec_from_file_location(
    "blendqueue_bridge", ADDON_ROOT / "blendqueue" / "bridge.py"
)
assert _bridge_spec is not None and _bridge_spec.loader is not None
bridge = importlib.util.module_from_spec(_bridge_spec)
sys.modules["blendqueue_bridge"] = bridge
_bridge_spec.loader.exec_module(bridge)

import package_addon  # noqa: E402


class _MockBridgeServer:
    """Minimal loopback TCP server speaking the exact blendQueue line-JSON protocol."""

    def __init__(self, token: str, queue_count: int = 2) -> None:
        self.token = token
        self.queue_count = queue_count
        self.received: list[dict[str, object]] = []
        self._sock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        self._sock.bind(("127.0.0.1", 0))
        self._sock.listen(5)
        self.port = self._sock.getsockname()[1]
        self._stop = threading.Event()
        self._thread = threading.Thread(target=self._serve, daemon=True)
        self._thread.start()

    def _serve(self) -> None:
        self._sock.settimeout(0.2)
        while not self._stop.is_set():
            try:
                conn, _ = self._sock.accept()
            except socket.timeout:
                continue
            except OSError:
                break

            with conn:
                data = b""
                while not data.endswith(b"\n"):
                    chunk = conn.recv(4096)
                    if not chunk:
                        break
                    data += chunk
                req = json.loads(data.decode("utf-8").strip())
                self.received.append(req)
                if req.get("token") != self.token:
                    reply = {"ok": False, "message": "Unauthorized"}
                else:
                    action = req.get("action")
                    if action == "add":
                        added = len(req.get("jobs", []))
                        self.queue_count += added
                        reply = {
                            "ok": True,
                            "addedCount": added,
                            "queueCount": self.queue_count,
                            "message": "Added",
                            "appVersion": "1.0.0",
                        }
                    else:
                        reply = {
                            "ok": True,
                            "addedCount": 0,
                            "queueCount": self.queue_count,
                            "message": "ok",
                            "appVersion": "1.0.0",
                        }
                conn.sendall((json.dumps(reply) + "\n").encode("utf-8"))

    def close(self) -> None:
        self._stop.set()
        try:
            self._sock.close()
        except OSError:
            pass
        self._thread.join(timeout=1.0)


class BlendQueueAddonTests(unittest.TestCase):
    def test_manifest_is_valid_for_blender_45_and_50_plus(self) -> None:
        manifest_path = ADDON_ROOT / "blendqueue" / "blender_manifest.toml"
        data = package_addon.validate_manifest(manifest_path)

        self.assertEqual(data["id"], "blendqueue")
        self.assertEqual(data["blender_version_min"], "4.5.0")
        self.assertNotIn("blender_version_max", data)
        self.assertIn("Render", data.get("tags", []))

    def test_all_addon_python_files_parse_cleanly_without_legacy_apis(self) -> None:
        addon_dir = ADDON_ROOT / "blendqueue"
        py_files = sorted(addon_dir.glob("*.py"))
        self.assertGreaterEqual(len(py_files), 5)

        for py_file in py_files:
            source = py_file.read_text(encoding="utf-8")
            tree = ast.parse(source, filename=str(py_file))
            self.assertNotIn("bl_info", source, f"{py_file.name} should use blender_manifest.toml instead of bl_info")
            self.assertNotIn("import bgl", source)
            # Ensure AddonPreferences uses __package__ rather than a hardcoded string
            if py_file.name == "preferences.py":
                self.assertIn("bl_idname = __package__", source)
            self.assertIsNotNone(tree)

    def test_package_addon_puts_manifest_and_init_at_zip_root(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            out_zip = Path(tmp) / "blendqueue.zip"
            built = package_addon.build_extension_zip(ADDON_ROOT / "blendqueue", out_zip)
            self.assertTrue(built.is_file())

            with zipfile.ZipFile(built, "r") as zf:
                names = set(zf.namelist())

            self.assertIn("blender_manifest.toml", names)
            self.assertIn("__init__.py", names)
            self.assertIn("bridge.py", names)
            self.assertIn("operators.py", names)
            self.assertIn("preferences.py", names)
            self.assertIn("ui.py", names)
            self.assertFalse(any("__pycache__" in n for n in names))

    def test_read_bridge_info_handles_pascal_case_from_dotnet(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            bridge_file = Path(tmp) / "bridge.json"
            bridge_file.write_text(
                json.dumps(
                    {
                        "ProtocolVersion": 1,
                        "ExecutablePath": r"C:\Apps\blendQueue\blendQueue.exe",
                        "Port": 51234,
                        "Token": "abc123",
                        "Pid": 9999,
                    }
                ),
                encoding="utf-8",
            )
            info = bridge.read_bridge_info(str(bridge_file))
            self.assertIsNotNone(info)
            assert info is not None
            self.assertEqual(info["executablePath"], r"C:\Apps\blendQueue\blendQueue.exe")
            self.assertEqual(info["port"], 51234)
            self.assertEqual(info["token"], "abc123")
            self.assertEqual(info["pid"], 9999)

    def test_add_blend_file_sends_directly_when_blendqueue_is_running(self) -> None:
        server = _MockBridgeServer(token="secret_token_123", queue_count=2)
        try:
            with tempfile.TemporaryDirectory() as tmp:
                bridge_file = Path(tmp) / "bridge.json"
                bridge_file.write_text(
                    json.dumps(
                        {
                            "ProtocolVersion": 1,
                            "ExecutablePath": "/tmp/blendQueue",
                            "Port": server.port,
                            "Token": "secret_token_123",
                            "Pid": os.getpid(),
                        }
                    ),
                    encoding="utf-8",
                )

                payload = {
                    "filePath": "/projects/shot01.blend",
                    "blenderExecutablePath": "/opt/blender-5.0/blender",
                    "mode": "FrameRange",
                    "startFrame": 10,
                    "endFrame": 80,
                    "frameStep": 1,
                    "sourceApp": "Blender 5.0.0",
                }
                result = bridge.add_blend_file(
                    job_payload=payload,
                    focus_window=True,
                    bridge_file=str(bridge_file),
                )

                self.assertTrue(result.ok)
                self.assertFalse(result.launched)
                self.assertEqual(result.added_count, 1)
                self.assertEqual(result.queue_count, 3)
                self.assertEqual(len(server.received), 1)
                self.assertEqual(server.received[0]["action"], "add")
                self.assertEqual(server.received[0]["jobs"][0]["filePath"], "/projects/shot01.blend")
        finally:
            server.close()

    def test_add_blend_file_auto_launches_blendqueue_when_closed(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            fake_exe = Path(tmp) / "blendQueue.exe"
            fake_exe.write_text("stub", encoding="utf-8")

            # Closed app leaves ExecutablePath cached with Port=0
            bridge_file = Path(tmp) / "bridge.json"
            bridge_file.write_text(
                json.dumps(
                    {
                        "ProtocolVersion": 1,
                        "ExecutablePath": str(fake_exe),
                        "Port": 0,
                        "Token": "",
                        "Pid": 0,
                    }
                ),
                encoding="utf-8",
            )

            payload = {
                "filePath": "/projects/hero.blend",
                "blenderExecutablePath": "/opt/blender-4.5/blender",
                "sceneName": "RenderScene",
                "mode": "FrameRange",
                "startFrame": 1,
                "endFrame": 120,
                "frameStep": 2,
                "sourceApp": "Blender 4.5.0",
            }

            with mock.patch.object(bridge.subprocess, "Popen") as popen_mock:
                result = bridge.add_blend_file(
                    job_payload=payload,
                    focus_window=True,
                    bridge_file=str(bridge_file),
                )

                self.assertTrue(result.ok)
                self.assertTrue(result.launched)
                self.assertTrue(os.path.samefile(result.executable_path, fake_exe))
                popen_mock.assert_called_once()
                launched_cmd = popen_mock.call_args[0][0]
                self.assertTrue(os.path.samefile(launched_cmd[0], fake_exe))
                self.assertIn("/projects/hero.blend", launched_cmd)
                self.assertIn("--blender", launched_cmd)
                self.assertIn("--scene", launched_cmd)
                self.assertIn("RenderScene", launched_cmd)
                self.assertIn("--mode", launched_cmd)
                self.assertIn("FrameRange", launched_cmd)
                self.assertIn("--start", launched_cmd)
                self.assertIn("1", launched_cmd)
                self.assertIn("--end", launched_cmd)
                self.assertIn("120", launched_cmd)
                self.assertIn("--step", launched_cmd)
                self.assertIn("2", launched_cmd)

    def test_add_blend_file_auto_launches_when_bridge_port_is_stale(self) -> None:
        # Allocate and immediately close a port so connecting to it fails cleanly
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
            s.bind(("127.0.0.1", 0))
            dead_port = s.getsockname()[1]

        with tempfile.TemporaryDirectory() as tmp:
            fake_exe = Path(tmp) / "blendQueue.exe"
            fake_exe.write_text("stub", encoding="utf-8")

            bridge_file = Path(tmp) / "bridge.json"
            bridge_file.write_text(
                json.dumps(
                    {
                        "ProtocolVersion": 1,
                        "ExecutablePath": str(fake_exe),
                        "Port": dead_port,
                        "Token": "stale_token",
                        "Pid": 999999,
                    }
                ),
                encoding="utf-8",
            )

            with mock.patch.object(bridge.subprocess, "Popen") as popen_mock:
                result = bridge.add_blend_file(
                    job_payload={"filePath": "/projects/crashed_prev.blend", "mode": "Animation"},
                    bridge_file=str(bridge_file),
                )
                self.assertTrue(result.ok)
                self.assertTrue(result.launched)
                popen_mock.assert_called_once()

    def test_open_blendqueue_focuses_when_running_and_launches_when_closed(self) -> None:
        server = _MockBridgeServer(token="tok_focus")
        try:
            with tempfile.TemporaryDirectory() as tmp:
                bridge_file = Path(tmp) / "bridge.json"
                bridge_file.write_text(
                    json.dumps({"Port": server.port, "Token": "tok_focus", "ExecutablePath": ""}),
                    encoding="utf-8",
                )
                res = bridge.open_blendqueue(bridge_file=str(bridge_file))
                self.assertTrue(res.ok)
                self.assertFalse(res.launched)
                self.assertEqual(server.received[-1]["action"], "focus")
        finally:
            server.close()

        with tempfile.TemporaryDirectory() as tmp:
            fake_exe = Path(tmp) / "blendQueue.exe"
            fake_exe.write_text("stub", encoding="utf-8")
            with mock.patch.object(bridge.subprocess, "Popen") as popen_mock:
                res = bridge.open_blendqueue(
                    configured_exe=str(fake_exe),
                    bridge_file=str(Path(tmp) / "missing.json"),
                )
                self.assertTrue(res.ok)
                self.assertTrue(res.launched)
                popen_mock.assert_called_once()

    def test_add_blend_file_returns_clear_error_when_executable_missing(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            with mock.patch.object(bridge.shutil, "which", return_value=None), mock.patch.object(
                bridge, "_common_executable_candidates", return_value=[]
            ):
                result = bridge.add_blend_file(
                    job_payload={"filePath": "/projects/scene.blend"},
                    configured_exe="",
                    bridge_file=str(Path(tmp) / "nonexistent.json"),
                )
                self.assertFalse(result.ok)
                self.assertIn("Add-on Preferences", result.message)

    def test_register_and_unregister_order_safe_for_blender_5(self) -> None:
        """Verify extension loads under bl_ext.* package namespace and deletes Scene property before unregistering classes."""
        import types

        events: list[str] = []

        class _FakeScene:
            pass

        class _FakeRenderMenu:
            callbacks: list[object] = []

            @classmethod
            def append(cls, fn: object) -> None:
                cls.callbacks.append(fn)
                events.append("menu_append")

            @classmethod
            def remove(cls, fn: object) -> None:
                cls.callbacks.remove(fn)
                events.append("menu_remove")

        fake_bpy = types.ModuleType("bpy")
        fake_types = types.ModuleType("bpy.types")
        fake_props = types.ModuleType("bpy.props")
        fake_utils = types.ModuleType("bpy.utils")

        fake_types.PropertyGroup = type("PropertyGroup", (), {})
        fake_types.AddonPreferences = type("AddonPreferences", (), {})
        fake_types.Operator = type("Operator", (), {})
        fake_types.Panel = type("Panel", (), {})
        fake_types.Context = type("Context", (), {})
        fake_types.Menu = type("Menu", (), {})
        fake_types.UILayout = type("UILayout", (), {})
        fake_types.Scene = _FakeScene
        fake_types.TOPBAR_MT_render = _FakeRenderMenu

        fake_props.StringProperty = lambda **kw: ("StringProperty", kw)
        fake_props.BoolProperty = lambda **kw: ("BoolProperty", kw)
        fake_props.EnumProperty = lambda **kw: ("EnumProperty", kw)
        fake_props.PointerProperty = lambda **kw: ("PointerProperty", kw)

        def _fake_factory(classes):
            def _reg():
                for c in classes:
                    events.append(f"reg:{c.__name__}")

            def _unreg():
                # Critical Blender 5.2+ invariant: Scene.blendqueue_props MUST already be deleted!
                assert not hasattr(_FakeScene, "blendqueue_props"), "Scene.blendqueue_props must be deleted before unregistering classes"
                for c in reversed(classes):
                    events.append(f"unreg:{c.__name__}")

            return _reg, _unreg

        fake_utils.register_classes_factory = _fake_factory

        fake_bpy.types = fake_types
        fake_bpy.props = fake_props
        fake_bpy.utils = fake_utils

        with mock.patch.dict(
            sys.modules,
            {
                "bpy": fake_bpy,
                "bpy.types": fake_types,
                "bpy.props": fake_props,
                "bpy.utils": fake_utils,
            },
        ):
            # Import as Blender 4.5/5.0 Extension namespace: bl_ext.user_default.blendqueue
            pkg_name = "bl_ext.user_default.blendqueue"
            for ns in ("bl_ext", "bl_ext.user_default"):
                m = types.ModuleType(ns)
                m.__path__ = []
                sys.modules[ns] = m

            spec = importlib.util.spec_from_file_location(
                pkg_name,
                ADDON_ROOT / "blendqueue" / "__init__.py",
                submodule_search_locations=[str(ADDON_ROOT / "blendqueue")],
            )
            assert spec is not None and spec.loader is not None
            mod = importlib.util.module_from_spec(spec)
            sys.modules[pkg_name] = mod
            try:
                spec.loader.exec_module(mod)
                # AddonPreferences bl_idname must match extension package name!
                self.assertEqual(mod.BLENDQUEUE_AddonPreferences.bl_idname, pkg_name)
                mod.register()
                self.assertTrue(hasattr(_FakeScene, "blendqueue_props"))
                mod.unregister()
                self.assertFalse(hasattr(_FakeScene, "blendqueue_props"))
                self.assertEqual(len(_FakeRenderMenu.callbacks), 0)
            finally:
                for key in list(sys.modules.keys()):
                    if key == "bl_ext" or key.startswith("bl_ext."):
                        del sys.modules[key]


if __name__ == "__main__":
    unittest.main()
