"""GUI smoke test: build the window, drive choices headlessly, destroy it.
Skipped where tkinter is unavailable (e.g. bare CI Python installs)."""
import random
import unittest
from unittest import mock

from gui.tk_support import ensure_tcl_tk_libraries

try:
    import tkinter  # noqa: F401
    import gui.app as gui_module
    from gui.app import AdventureGUI
    _TKINTER_IMPORTED = True
except ImportError:
    _TKINTER_IMPORTED = False
    gui_module = None
    AdventureGUI = None

from prototype.data_loader import load_all


class QueueRng:
    """Returns queued randint values in order."""
    def __init__(self, values):
        self.values = list(values)

    def randint(self, a, b):
        v = self.values.pop(0)
        assert a <= v <= b, f"{v} not in [{a}, {b}]"
        return v


@unittest.skipUnless(_TKINTER_IMPORTED, "tkinter not available")
class TestGUI(unittest.TestCase):
    def _open_app(self, rng):
        """Create the real GUI window. Do not probe-and-destroy a throwaway
        Tk root first: that sequence is a known trigger for the intermittent
        Windows ``Can't find a usable init.tcl`` failure.
        """
        ensure_tcl_tk_libraries()
        try:
            app = AdventureGUI(data=load_all(), rng=rng)
        except (tkinter.TclError, RuntimeError, OSError):
            ensure_tcl_tk_libraries()
            try:
                app = AdventureGUI(data=load_all(), rng=rng)
            except (tkinter.TclError, RuntimeError, OSError) as exc:
                raise unittest.SkipTest(f"tkinter not available: {exc}") from exc
        app._no_prompts = True
        app.withdraw()
        return app

    def test_gui_drives_engine(self):
        app = self._open_app(random.Random(7))
        try:
            app._on_choice("accept_assignment")
            self.assertEqual(app.engine.state["scene"], "safehouse")
            app._on_choice("to_docks")
            app._on_choice("assert_authority")
            app._on_choice("search_crates")
            self.assertIn("bell_token", app.engine.state["clues"])
            app._on_choice("back")
            self.assertEqual(app.engine.state["scene"], "safehouse")
        finally:
            app.destroy()

    def test_fate_reroll_with_no_reroll_possible_does_not_crash(self):
        # Queue: 3 d5 for party creation, then a 100 (guaranteed fail) on
        # demand_answers. The player "spends" a fate point, but
        # reroll_failed returns None -- the old code crashed on
        # rerolled['roll'].
        app = self._open_app(QueueRng([5, 5, 5, 9, 10]))
        try:
            app._on_choice("accept_assignment")
            app._on_choice("to_docks")
            app.engine.character.fate_current = 1
            with mock.patch.object(gui_module.messagebox, "askyesno", return_value=True), \
                 mock.patch.object(app.engine, "reroll_failed", return_value=None):
                app._on_choice("demand_answers")  # must not raise
            self.assertIn("No reroll possible.", app.log.get("1.0", "end"))
        finally:
            app.destroy()


if __name__ == "__main__":
    unittest.main()
