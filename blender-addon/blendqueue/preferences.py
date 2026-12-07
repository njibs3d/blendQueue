"""Add-on preferences for the blendQueue Blender extension (Blender 4.5+ / 5.0+)."""

from __future__ import annotations

import os
import bpy
from bpy.props import BoolProperty, StringProperty

from . import bridge


def resolve_configured_executable(prefs: "BLENDQUEUE_AddonPreferences | None") -> str:
    """Resolve the configured blendQueue executable path, expanding Blender // paths if present."""
    if prefs is None:
        return ""
    raw = (prefs.executable_path or "").strip()
    if not raw:
        return ""
    if raw.startswith("//"):
        raw = bpy.path.abspath(raw)
    return os.path.abspath(os.path.expandvars(os.path.expanduser(raw)))


def get_preferences(context: bpy.types.Context | None = None) -> "BLENDQUEUE_AddonPreferences | None":
    ctx = context or bpy.context
    if ctx is None:
        return None
    addons = getattr(ctx.preferences, "addons", None)
    if addons is None:
        return None
    addon = addons.get(__package__)
    if addon is None:
        return None
    return addon.preferences


class BLENDQUEUE_AddonPreferences(bpy.types.AddonPreferences):
    bl_idname = __package__

    executable_path: StringProperty(
        name="blendQueue Executable",
        description=(
            "Path to blendQueue.exe. Leave empty to auto-detect from the last time "
            "blendQueue was opened"
        ),
        subtype="FILE_PATH",
        default="",
    )

    auto_save: BoolProperty(
        name="Auto-Save Before Adding",
        description="Save unsaved changes to the current .blend file before adding it to blendQueue",
        default=True,
    )

    pin_blender_version: BoolProperty(
        name="Pin Current Blender Version",
        description=(
            "Assign this running Blender executable to the queued job in blendQueue "
            "(useful when mixing Blender 4.5 LTS and Blender 5.0+ files)"
        ),
        default=True,
    )

    focus_window: BoolProperty(
        name="Bring blendQueue to Front",
        description="Focus the blendQueue window after adding a .blend file",
        default=True,
    )

    show_viewport_panel: BoolProperty(
        name="Show 3D Viewport Sidebar Panel",
        description="Show the blendQueue panel in the 3D Viewport sidebar (N-panel)",
        default=True,
    )

    def draw(self, context: bpy.types.Context) -> None:
        layout = self.layout

        box = layout.box()
        box.label(text="blendQueue Application", icon="WINDOW")

        row = box.row(align=True)
        row.prop(self, "executable_path", text="Executable")
        row.operator("blendqueue.detect_executable", text="Auto-Detect", icon="FILE_REFRESH")

        configured = resolve_configured_executable(self)
        resolved = bridge.find_executable(configured_path=configured)
        if resolved:
            status_row = box.row()
            status_row.label(text=f"Detected: {resolved}", icon="CHECKMARK")
        else:
            status_row = box.row()
            status_row.label(
                text="Not detected yet — open blendQueue once or browse to blendQueue.exe above.",
                icon="INFO",
            )

        opts = layout.box()
        opts.label(text="Default Behavior", icon="PREFERENCES")
        opts.prop(self, "auto_save")
        opts.prop(self, "pin_blender_version")
        opts.prop(self, "focus_window")
        opts.prop(self, "show_viewport_panel")
