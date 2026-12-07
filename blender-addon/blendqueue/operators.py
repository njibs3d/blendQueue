"""Operators and scene settings for the blendQueue Blender extension."""

from __future__ import annotations

import os
import bpy
from bpy.props import BoolProperty, EnumProperty

from . import bridge
from .preferences import get_preferences, resolve_configured_executable


class BLENDQUEUE_PG_scene_settings(bpy.types.PropertyGroup):
    frame_mode: EnumProperty(
        name="Frames",
        description="Which frames blendQueue should render for this .blend file",
        items=[
            (
                "ANIMATION",
                "Full Animation",
                "Render the full animation using the frame range saved in the .blend file (-a)",
            ),
            (
                "RANGE",
                "Scene Frame Range",
                "Pass this scene's Start, End, and Step frames explicitly (-s / -e / -j)",
            ),
            (
                "CURRENT",
                "Current Frame",
                "Render only the current timeline frame (-f)",
            ),
        ],
        default="ANIMATION",
    )

    pin_scene: BoolProperty(
        name="Pin Active Scene",
        description="Pass -S <scene> so blendQueue explicitly renders the active scene",
        default=False,
    )


def _build_job_payload(
    context: bpy.types.Context,
    blend_path: str,
    pin_blender_version: bool,
) -> dict[str, object]:
    scene = context.scene
    props = getattr(scene, "blendqueue_props", None)
    frame_mode = props.frame_mode if props is not None else "ANIMATION"
    pin_scene = bool(props.pin_scene) if props is not None else False

    version_str = getattr(bpy.app, "version_string", "") or ".".join(str(v) for v in bpy.app.version)
    payload: dict[str, object] = {
        "filePath": blend_path,
        "sourceApp": f"Blender {version_str}",
    }

    if pin_blender_version:
        binary_path = getattr(bpy.app, "binary_path", "") or ""
        if binary_path and os.path.isfile(binary_path):
            payload["blenderExecutablePath"] = os.path.abspath(binary_path)

    if pin_scene and scene is not None and scene.name:
        payload["sceneName"] = scene.name

    if frame_mode == "RANGE" and scene is not None:
        payload["mode"] = "FrameRange"
        payload["startFrame"] = int(scene.frame_start)
        payload["endFrame"] = int(scene.frame_end)
        payload["frameStep"] = max(1, int(scene.frame_step))
    elif frame_mode == "CURRENT" and scene is not None:
        payload["mode"] = "SingleOrCustomFrames"
        payload["frameSpec"] = str(int(scene.frame_current))
    else:
        payload["mode"] = "Animation"

    return payload


class BLENDQUEUE_OT_add_current_file(bpy.types.Operator):
    bl_idname = "blendqueue.add_current_file"
    bl_label = "Add to blendQueue"
    bl_description = (
        "Add the active .blend file to blendQueue "
        "(opens blendQueue automatically if it is not running)"
    )

    def execute(self, context: bpy.types.Context) -> set[str]:
        raw_filepath = bpy.data.filepath
        if not raw_filepath:
            self.report(
                {"WARNING"},
                "This .blend file has not been saved yet. Save it first before adding to blendQueue.",
            )
            return {"CANCELLED"}

        prefs = get_preferences(context)
        auto_save = prefs.auto_save if prefs is not None else True
        pin_blender = prefs.pin_blender_version if prefs is not None else True
        focus_window = prefs.focus_window if prefs is not None else True
        configured_exe = resolve_configured_executable(prefs)

        if bpy.data.is_dirty and auto_save:
            try:
                bpy.ops.wm.save_mainfile()
            except RuntimeError as exc:
                self.report({"ERROR"}, f"Could not auto-save .blend file: {exc}")
                return {"CANCELLED"}

        blend_path = os.path.abspath(bpy.path.abspath(bpy.data.filepath))
        if not os.path.isfile(blend_path):
            self.report({"ERROR"}, f"Saved .blend file not found on disk: {blend_path}")
            return {"CANCELLED"}

        payload = _build_job_payload(context, blend_path, pin_blender_version=pin_blender)
        result = bridge.add_blend_file(
            job_payload=payload,
            configured_exe=configured_exe,
            focus_window=focus_window,
        )

        if result.ok:
            self.report({"INFO"}, result.message)
            return {"FINISHED"}

        self.report({"ERROR"}, result.message)
        return {"CANCELLED"}


class BLENDQUEUE_OT_open_app(bpy.types.Operator):
    bl_idname = "blendqueue.open_app"
    bl_label = "Open blendQueue"
    bl_description = "Bring blendQueue to the front if open, or launch blendQueue"

    def execute(self, context: bpy.types.Context) -> set[str]:
        prefs = get_preferences(context)
        configured_exe = resolve_configured_executable(prefs)

        result = bridge.open_blendqueue(configured_exe=configured_exe)
        if result.ok:
            self.report({"INFO"}, result.message)
            return {"FINISHED"}

        self.report({"ERROR"}, result.message)
        return {"CANCELLED"}


class BLENDQUEUE_OT_detect_executable(bpy.types.Operator):
    bl_idname = "blendqueue.detect_executable"
    bl_label = "Auto-Detect blendQueue"
    bl_description = "Locate blendQueue.exe automatically from its last run or common folders"

    def execute(self, context: bpy.types.Context) -> set[str]:
        prefs = get_preferences(context)
        found = bridge.find_executable(configured_path="")
        if found:
            if prefs is not None:
                prefs.executable_path = found
            self.report({"INFO"}, f"Found blendQueue: {found}")
            return {"FINISHED"}

        self.report(
            {"WARNING"},
            "Could not auto-detect blendQueue. Open blendQueue once or browse to blendQueue.exe manually.",
        )
        return {"CANCELLED"}


class BLENDQUEUE_OT_open_preferences(bpy.types.Operator):
    bl_idname = "blendqueue.open_preferences"
    bl_label = "blendQueue Preferences"
    bl_description = "Open blendQueue add-on preferences to configure blendQueue.exe path and defaults"

    def execute(self, context: bpy.types.Context) -> set[str]:
        try:
            bpy.ops.preferences.addon_show(module=__package__)
        except RuntimeError:
            bpy.ops.screen.userpref_show("INVOKE_DEFAULT")
        return {"FINISHED"}
