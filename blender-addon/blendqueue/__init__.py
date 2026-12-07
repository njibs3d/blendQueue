"""blendQueue Blender Extension (Blender 4.5 LTS / 5.0+)."""

from __future__ import annotations

import bpy
from bpy.props import PointerProperty

from .operators import (
    BLENDQUEUE_OT_add_current_file,
    BLENDQUEUE_OT_detect_executable,
    BLENDQUEUE_OT_open_app,
    BLENDQUEUE_OT_open_preferences,
    BLENDQUEUE_PG_scene_settings,
)
from .preferences import BLENDQUEUE_AddonPreferences
from .ui import (
    BLENDQUEUE_PT_output_panel,
    BLENDQUEUE_PT_view3d_panel,
    draw_render_menu,
)

CLASSES = (
    BLENDQUEUE_PG_scene_settings,
    BLENDQUEUE_AddonPreferences,
    BLENDQUEUE_OT_add_current_file,
    BLENDQUEUE_OT_open_app,
    BLENDQUEUE_OT_detect_executable,
    BLENDQUEUE_OT_open_preferences,
    BLENDQUEUE_PT_output_panel,
    BLENDQUEUE_PT_view3d_panel,
)

_register_classes, _unregister_classes = bpy.utils.register_classes_factory(CLASSES)


def register() -> None:
    _register_classes()
    bpy.types.Scene.blendqueue_props = PointerProperty(type=BLENDQUEUE_PG_scene_settings)
    bpy.types.TOPBAR_MT_render.append(draw_render_menu)


def unregister() -> None:
    try:
        bpy.types.TOPBAR_MT_render.remove(draw_render_menu)
    except ValueError:
        pass

    if hasattr(bpy.types.Scene, "blendqueue_props"):
        del bpy.types.Scene.blendqueue_props

    _unregister_classes()
