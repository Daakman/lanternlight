"""Locate Tcl/Tk libraries so Tkinter can start reliably on Windows.

The intermittent ``Can't find a usable init.tcl`` failure happens when
``TCL_LIBRARY`` / ``TK_LIBRARY`` are unset or point at a stale install, or
when a throwaway ``Tk()`` probe is created and destroyed before the real
window. This helper points the environment at the current interpreter's
bundled libraries when the existing values are missing or invalid.
"""
from __future__ import annotations

import os
import sys
from pathlib import Path


def _library_ok(path: str | None, marker: str) -> bool:
    return bool(path) and (Path(path) / marker).is_file()


def _candidate_roots() -> list[Path]:
    roots: list[Path] = []
    for prefix in (sys.base_prefix, sys.prefix, sys.exec_prefix, getattr(sys, "real_prefix", None)):
        if not prefix:
            continue
        base = Path(prefix)
        for root in (base / "tcl", base / "lib", base / "Library" / "lib", base.parent / "tcl"):
            if root not in roots:
                roots.append(root)
    return roots


def _find_library(marker: str, prefixes: tuple[str, ...]) -> str | None:
    for root in _candidate_roots():
        if not root.is_dir():
            continue
        matches = sorted(
            (p for p in root.iterdir() if p.is_dir() and p.name.lower().startswith(prefixes) and (p / marker).is_file()),
            key=lambda p: p.name,
            reverse=True,
        )
        if matches:
            return str(matches[0])
    return None


def ensure_tcl_tk_libraries() -> None:
    """Set TCL_LIBRARY / TK_LIBRARY when they are missing or unusable."""
    if not _library_ok(os.environ.get("TCL_LIBRARY"), "init.tcl"):
        found = _find_library("init.tcl", ("tcl8", "tcl9"))
        if found:
            os.environ["TCL_LIBRARY"] = found
    if not _library_ok(os.environ.get("TK_LIBRARY"), "tk.tcl"):
        found = _find_library("tk.tcl", ("tk8", "tk9"))
        if found:
            os.environ["TK_LIBRARY"] = found
