"""Tcl/Tk library discovery used to harden Windows GUI startup."""
import os
import tempfile
import unittest
from pathlib import Path
from unittest import mock

from gui.tk_support import ensure_tcl_tk_libraries


class TestTkSupport(unittest.TestCase):
    def test_replaces_stale_tcl_library_when_init_is_missing(self):
        with tempfile.TemporaryDirectory() as tmp:
            tcl = Path(tmp) / "tcl" / "tcl8.6"
            tk = Path(tmp) / "tcl" / "tk8.6"
            tcl.mkdir(parents=True)
            tk.mkdir(parents=True)
            (tcl / "init.tcl").write_text("# stub\n", encoding="utf-8")
            (tk / "tk.tcl").write_text("# stub\n", encoding="utf-8")
            stale = str(Path(tmp) / "missing-tcl")
            with mock.patch.dict(os.environ, {"TCL_LIBRARY": stale, "TK_LIBRARY": stale}, clear=False), \
                 mock.patch("gui.tk_support._candidate_roots", return_value=[Path(tmp) / "tcl"]):
                ensure_tcl_tk_libraries()
                self.assertEqual(os.environ["TCL_LIBRARY"], str(tcl))
                self.assertEqual(os.environ["TK_LIBRARY"], str(tk))

    def test_keeps_valid_library_paths(self):
        with tempfile.TemporaryDirectory() as tmp:
            tcl = Path(tmp) / "tcl8.6"
            tk = Path(tmp) / "tk8.6"
            tcl.mkdir()
            tk.mkdir()
            (tcl / "init.tcl").write_text("# stub\n", encoding="utf-8")
            (tk / "tk.tcl").write_text("# stub\n", encoding="utf-8")
            with mock.patch.dict(os.environ, {"TCL_LIBRARY": str(tcl), "TK_LIBRARY": str(tk)}, clear=False):
                ensure_tcl_tk_libraries()
                self.assertEqual(os.environ["TCL_LIBRARY"], str(tcl))
                self.assertEqual(os.environ["TK_LIBRARY"], str(tk))


if __name__ == "__main__":
    unittest.main()
