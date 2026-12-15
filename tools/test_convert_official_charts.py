import tempfile
import unittest
from pathlib import Path

from convert_official_charts import convert


class TempoChanges(unittest.TestCase):
    def test_tempo_markers_between_and_on_notes_keep_absolute_timing(self):
        with tempfile.TemporaryDirectory() as folder:
            source = Path(folder) / "tempo.ma2"
            source.write_text("""RESOLUTION 384
BPM 0 0 120
BPM 0 192 240
BPM 1 0 150
BPM 2 0 60
NMTAP 0 0 0
NMTAP 1 0 1
""", encoding="utf-8")
            text, stats = convert(source)
            self.assertEqual("(120)1{#1},\n(240){#0.5},\n(150)2\nE\n", text)
            self.assertEqual(stats["lastEnd"], 1.5)


class ConnectedSlides(unittest.TestCase):
    def test_join_across_tempo_change_keeps_wait_end_and_break(self):
        with tempfile.TemporaryDirectory() as folder:
            source = Path(folder) / "chain.ma2"
            source.write_text("""RESOLUTION 384
BPM 0 0 120
BPM 0 192 240
NMSTR 0 0 0
BRSI_ 0 0 0 96 96 2
CNSI_ 0 192 2 0 384 6
""", encoding="utf-8")
            text, stats = convert(source)
            self.assertIn("1$-3-7b[0.5##1.5]", text)
            self.assertIn("(240)", text)
            self.assertEqual(stats["lastEnd"], 2)
            self.assertEqual(stats["segments"], 2)
            self.assertEqual(stats["breaks"], 1)
