#!/usr/bin/env python3
"""Validate and package the blendQueue Blender 4.5+/5.0+ Extension into an installable .zip."""

from __future__ import annotations

import argparse
from pathlib import Path
import re
import sys
import tomllib
import zipfile

VALID_PERMISSION_KEYS = {"files", "network", "clipboard", "camera", "microphone"}
VALID_ID_RE = re.compile(r"^[a-z][a-z0-9]*(?:_[a-z0-9]+)*$")


def validate_manifest(manifest_path: Path) -> dict[str, object]:
    if not manifest_path.is_file():
        raise ValueError(f"Missing manifest: {manifest_path}")

    with manifest_path.open("rb") as fh:
        data = tomllib.load(fh)

    required = (
        "schema_version",
        "id",
        "version",
        "name",
        "tagline",
        "maintainer",
        "type",
        "blender_version_min",
        "license",
    )
    for key in required:
        if key not in data:
            raise ValueError(f"Manifest missing required field: {key}")

    if data["schema_version"] != "1.0.0":
        raise ValueError(f"schema_version must be '1.0.0', got {data['schema_version']!r}")

    ext_id = str(data["id"])
    if not VALID_ID_RE.match(ext_id):
        raise ValueError(f"Invalid extension id {ext_id!r} (must be lowercase snake_case without leading/trailing/double underscores)")

    tagline = str(data["tagline"])
    if len(tagline) > 64:
        raise ValueError(f"tagline exceeds 64 characters ({len(tagline)}): {tagline!r}")
    if tagline.endswith("."):
        raise ValueError(f"tagline must not end with a period: {tagline!r}")

    if data["type"] != "add-on":
        raise ValueError(f"type must be 'add-on', got {data['type']!r}")

    licenses = data["license"]
    if not isinstance(licenses, list) or not licenses or not all(isinstance(x, str) for x in licenses):
        raise ValueError("license must be a non-empty list of SPDX strings")

    permissions = data.get("permissions", {})
    if permissions:
        if not isinstance(permissions, dict):
            raise ValueError("permissions must be a table")
        for perm_key, perm_reason in permissions.items():
            if perm_key not in VALID_PERMISSION_KEYS:
                raise ValueError(f"Invalid permission key: {perm_key!r}")
            if not isinstance(perm_reason, str) or not perm_reason.strip():
                raise ValueError(f"Permission {perm_key!r} must have a non-empty reason")
            if perm_reason.strip().endswith("."):
                raise ValueError(f"Permission {perm_key!r} reason must not end with a period: {perm_reason!r}")

    return data


def build_extension_zip(source_dir: Path, output_path: Path | None = None) -> Path:
    manifest = validate_manifest(source_dir / "blender_manifest.toml")
    ext_id = str(manifest["id"])
    version = str(manifest["version"])

    if output_path is None:
        repo_root = source_dir.parent.parent
        output_path = repo_root / "dist" / f"{ext_id}-blender-addon-v{version}.zip"

    output_path.parent.mkdir(parents=True, exist_ok=True)

    included: list[Path] = []
    for path in sorted(source_dir.rglob("*")):
        if not path.is_file():
            continue
        rel = path.relative_to(source_dir)
        if "__pycache__" in rel.parts or path.suffix in {".pyc", ".pyo"}:
            continue
        included.append(path)

    with zipfile.ZipFile(output_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for file_path in included:
            arcname = file_path.relative_to(source_dir).as_posix()
            zf.write(file_path, arcname=arcname)

    return output_path


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Package blendQueue Blender Extension (.zip)")
    parser.add_argument(
        "--source",
        type=Path,
        default=Path(__file__).resolve().parent / "blendqueue",
        help="Extension source directory containing blender_manifest.toml",
    )
    parser.add_argument(
        "--output",
        type=Path,
        default=None,
        help="Destination .zip file path",
    )
    args = parser.parse_args(argv)

    zip_path = build_extension_zip(args.source, args.output)
    print(f"Built Blender extension package: {zip_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
