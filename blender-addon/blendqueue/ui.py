"""UI panels and Render menu entries for the blendQueue Blender extension."""

from __future__ import annotations

import os
import bpy

from .preferences import get_preferences


def _draw_blendqueue_body(layout: bpy.types.UILayout, context: bpy.types.Context) -> None:
    scene = context.scene
    props = getattr(scene, "blendqueue_props", None)
    prefs = get_preferences(context)

    filepath = bpy.data.filepath
    is_saved = bool(filepath)

    # 1. File status header
    if is_saved:
        file_name = os.path.basename(filepath)
        status_row = layout.row(align=True)
        if bpy.data.is_dirty:
            status_row.label(text=f"{file_name} (modified)", icon="FILE_BLEND")
        else:
            status_row.label(text=file_name, icon="FILE_BLEND")
    else:
        warn = layout.box()
        warn.label(text="Save .blend file before queuing", icon="INFO")
        warn.operator("wm.save_as_mainfile", text="Save .blend File...", icon="FILE_TICK")

    # 2. Primary action button
    action_col = layout.column(align=True)
    action_col.scale_y = 1.35
    action_col.enabled = is_saved
    action_col.operator(
        "blendqueue.add_current_file",
        text="Add to blendQueue",
        icon="ADD",
    )

    # 3. Frame & scene options
    if props is not None:
        opts = layout.box()
        opts.use_property_split = True
        opts.use_property_decorate = False
        opts.prop(props, "frame_mode", text="Frames")

        if scene is not None:
            summary_row = opts.row()
            summary_row.alignment = "RIGHT"
            if props.frame_mode == "RANGE":
                step_suffix = f" (step {scene.frame_step})" if scene.frame_step > 1 else ""
                summary_row.label(text=f"{scene.frame_start} – {scene.frame_end}{step_suffix}")
            elif props.frame_mode == "CURRENT":
                summary_row.label(text=f"Frame {scene.frame_current}")
            else:
                summary_row.label(text=f"Saved range ({scene.frame_start} – {scene.frame_end})")

        opts.prop(props, "pin_scene")

    # 4. Quick preference toggles
    if prefs is not None:
        version_short = f"{bpy.app.version[0]}.{bpy.app.version[1]}"
        toggles = layout.column(align=True)
        toggles.prop(prefs, "auto_save", text="Auto-Save Before Adding")
        toggles.prop(prefs, "pin_blender_version", text=f"Pin Blender {version_short}")
        toggles.prop(prefs, "focus_window", text="Focus blendQueue Window")

    # 5. Utility row
    footer = layout.row(align=True)
    footer.operator("blendqueue.open_app", text="Open blendQueue", icon="WINDOW")
    footer.operator("blendqueue.open_preferences", text="", icon="PREFERENCES")


class BLENDQUEUE_PT_output_panel(bpy.types.Panel):
    bl_idname = "BLENDQUEUE_PT_output_panel"
    bl_label = "blendQueue"
    bl_space_type = "PROPERTIES"
    bl_region_type = "WINDOW"
    bl_context = "output"

    def draw(self, context: bpy.types.Context) -> None:
        _draw_blendqueue_body(self.layout, context)


class BLENDQUEUE_PT_view3d_panel(bpy.types.Panel):
    bl_idname = "BLENDQUEUE_PT_view3d_panel"
    bl_label = "blendQueue"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "blendQueue"

    @classmethod
    def poll(cls, context: bpy.types.Context) -> bool:
        prefs = get_preferences(context)
        return prefs is None or bool(prefs.show_viewport_panel)

    def draw(self, context: bpy.types.Context) -> None:
        _draw_blendqueue_body(self.layout, context)


def draw_render_menu(self: bpy.types.Menu, context: bpy.types.Context) -> None:
    layout = self.layout
    layout.separator()
    layout.operator("blendqueue.add_current_file", text="Add to blendQueue", icon="ADD")
    layout.operator("blendqueue.open_app", text="Open blendQueue", icon="WINDOW")
