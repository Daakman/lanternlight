
"""GUI smoke test: build the window, drive choices headlessly, destroy it.
Skipped where tkinter is unavailable (e.g. bare CI Python installs)."""
import random
import unittest
from unittest import mock

try:
    import tkinter  # noqa: F401
    import gui.app as gui_module
    from gui.app import AdventureGUI
    # Importing tkinter is not enough: on a headless Linux runner (CI) a
    # Tk window cannot be created at all. Probe once and skip cleanly
    # instead of erroring every GUI test with TclError.
    try:
        _probe = tkinter.Tk()
        _probe.withdraw()
        _probe.destroy()
    except (tkinter.TclError, RuntimeError, OSError):
        _TKINTER = False
    else:
        _TKINTER = True
except ImportError:
    _TKINTER = False
from prototype.data_loader import load_all


class QueueRng:
    """Returns queued randint values in order."""
    def __init__(self, values):
        self.values = list(values)

    def randint(self, a, b):
        v = self.values.pop(0)
        assert a <= v <= b, f"{v} not in [{a}, {b}]"
        return v


@unittest.skipUnless(_TKINTER, "tkinter not available")
class TestGUI(unittest.TestCase):
    def test_gui_drives_engine(self):
        app = AdventureGUI(data=load_all(), rng=random.Random(7))
        app._no_prompts = True
        try:
            app.withdraw()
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
        app = AdventureGUI(data=load_all(), rng=QueueRng([5, 5, 5, 9, 10]))
        app._no_prompts = True
        try:
            app.withdraw()
            app._on_choice("accept_assignment")
            app._on_choice("to_docks")
            app.engine.character.fate_points = 1
            with mock.patch.object(gui_module.messagebox, "askyesno", return_value=True), \
                 mock.patch.object(app.engine, "reroll_failed", return_value=None):
                app._on_choice("demand_answers")  # must not raise
            self.assertIn("No reroll possible.", app.log.get("1.0", "end"))
        finally:
            app.destroy()


if __name__ == "__main__":
    unittest.main()
