
"""Content-clarity tests: revisit text, notebook unknowns, visited labels."""
import random, unittest
from prototype.adventure import AdventureEngine, load_adventure
from prototype.character import generate_character
from prototype.data_loader import load_all


def make_engine():
    data = load_all(); adv = load_adventure(data, "first_case")
    spec = adv["party"][0]
    char = generate_character(data, random.Random(5), spec["name"], spec["homeworld"], spec["career"])
    return AdventureEngine(data, random.Random(5), character=char, adventure_data=adv)


class TestContentClarity(unittest.TestCase):
    def test_first_visit_uses_fresh_text_then_revisit_text(self):
        engine = make_engine()
        title, first, _ = engine.render_scene("docks")
        title2, second, _ = engine.render_scene("docks")
        self.assertNotIn("You have been here before", first)
        self.assertIn("You have been here before", second)

    def test_safehouse_shows_progress(self):
        engine = make_engine()
        _, text, _ = engine.render_scene("safehouse")
        self.assertIn("no sites visited yet", text)
        engine.state["flags"].append("visited_docks")
        engine.state["clues"].append("bell_token")
        _, text2, _ = engine.render_scene("safehouse")
        self.assertIn("1/3 sites visited, 1 clue", text2)

    def test_notebook_lists_unknowns_when_empty(self):
        engine = make_engine()
        text = engine.notebook_text()
        self.assertIn("Still unknown:", text)
        self.assertIn("Who is paying for the silence?", text)
        self.assertIn("(Nothing yet.", text)

    def test_notebook_clears_unknowns_as_clues_arrive(self):
        engine = make_engine()
        engine.state["clues"] = ["culprit_name", "fall_mark", "smuggling_route"]
        text = engine.notebook_text()
        self.assertIn("Nothing outstanding", text)

    def test_visited_sites_are_marked(self):
        engine = make_engine()
        engine.state["flags"].append("visited_archive")
        archive = next(c for c in engine.adv["scenes"]["safehouse"]["choices"] if c["id"] == "to_archive")
        label, detail = engine.choice_display(archive)
        self.assertIn("(visited)", label)
        self.assertIn("Revisit", detail)

    def test_every_choice_has_a_detail(self):
        adv = load_adventure(load_all(), "first_case")
        for scene_id, scene in adv["scenes"].items():
            for choice in scene["choices"]:
                self.assertTrue(choice.get("detail"), f"{scene_id}/{choice['id']} missing detail")

    def test_every_scene_has_a_hint(self):
        adv = load_adventure(load_all(), "first_case")
        for scene_id, scene in adv["scenes"].items():
            self.assertTrue(scene.get("hint"), f"{scene_id} missing hint")


if __name__ == "__main__":
    unittest.main()
