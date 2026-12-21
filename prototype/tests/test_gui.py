
"""GUI smoke test: build the window, drive choices headlessly, destroy it."""
import random, unittest
from gui.app import AdventureGUI
from prototype.data_loader import load_all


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


if __name__ == "__main__":
    unittest.main()
