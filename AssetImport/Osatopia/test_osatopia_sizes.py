"""Run with python -B sources/test_osatopia_sizes.py. Uses only synthetic cases."""
from pathlib import Path
from tempfile import TemporaryDirectory
import json
import unittest

from osatopia_sizes import adapt, ratios


class BodySizes(unittest.TestCase):
    def setUp(self):
        self.breeds = {2: {"maleLook": "{1|20||130}", "femaleLook": "{1|21||125}"}}
        self.unity = {"2": {"female": {"bones": 1, "skins": [21], "scales": [48]},
                            "male": {"bones": 1, "skins": [20], "scales": [50]}}}
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.path = Path(temp.name) / "looks.json"
        self.path.write_text(json.dumps(self.unity), "utf8")

    def test_scales_only_humanoids_and_preserves_nested_look(self):
        nested = "|0@0={9|21||125}}"
        data = {"npcs": [{"id": 1, "look": "{1|21,514|1=77|125" + nested},
                         {"id": 2, "look": "{19|21||125}"}],
                "monsters": [{"id": 3, "look": "{1|20||105}"}]}
        adapt(data, self.breeds, self.path)
        self.assertEqual(data["npcs"][0]["look"], "{1|21,514|1=77|48" + nested)
        self.assertEqual(data["npcs"][1]["look"], "{19|21||125}")
        self.assertEqual(data["monsters"][0]["look"], "{1|20||40}")
        self.assertEqual(len(data["bodyScales"]), 2)
        with self.assertRaisesRegex(ValueError, "already converted"):
            adapt(data, self.breeds, self.path)

    def test_unmatched_body(self):
        data = {"npcs": [{"id": 1, "look": "{1|88||125}"}], "monsters": []}
        with self.assertRaisesRegex(ValueError, "Unmatched"):
            adapt(data, self.breeds, self.path)

    def test_ambiguous_reference(self):
        self.breeds[3] = {"femaleLook": "{1|21||129}"}
        self.unity["3"] = self.unity["2"]
        with self.assertRaisesRegex(ValueError, "Ambiguous"):
            ratios(self.breeds, self.unity)

    def test_bad_reference(self):
        self.unity["2"]["female"]["scales"] = [0]
        with self.assertRaisesRegex(ValueError, "Bad reference"):
            ratios(self.breeds, self.unity)

    def test_bad_scale(self):
        data = {"npcs": [], "monsters": [{"id": 1, "look": "{1|20||0}"}]}
        with self.assertRaisesRegex(ValueError, "Nonpositive"):
            adapt(data, self.breeds, self.path)


if __name__ == "__main__":
    unittest.main()
