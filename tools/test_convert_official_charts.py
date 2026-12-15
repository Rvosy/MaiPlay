import tempfile
import unittest
from pathlib import Path

from convert_official_charts import convert
from decode_official_audio import link_songs


def convert_chart(body):
    with tempfile.TemporaryDirectory() as folder:
        source = Path(folder) / "test.ma2"
        source.write_text("RESOLUTION 384\nBPM 0 0 120\n" + body, encoding="utf-8")
        return convert(source)


class ChartConversion(unittest.TestCase):
    def test_tempo_markers_between_and_on_notes_keep_absolute_timing(self):
        text, stats = convert_chart("""BPM 0 192 240
BPM 1 0 150
BPM 2 0 60
NMTAP 0 0 0
NMTAP 1 0 1
""")
        self.assertEqual("(120)1{#1},\n(240){#0.5},\n(150)2\nE\n", text)
        self.assertEqual(1.5, stats["lastEnd"])

    def test_coincident_tails_join_in_source_order_across_tempo_changes(self):
        text, stats = convert_chart("""BPM 0 192 240
NMSTR 0 0 0
BRSI_ 0 0 0 96 96 2
NMSI_ 0 0 0 0 192 2
CNSI_ 0 192 2 0 384 6
CNSUR 0 192 2 0 192 7
""")
        self.assertEqual("(120)1$-3-7b[0.5##1.5]*-3q8[0##1.5]{#1},\n(240)\nE\n", text)
        self.assertEqual(2, stats["lastEnd"])
        self.assertEqual(4, stats["segments"])
        self.assertEqual(1, stats["breaks"])

    def test_invalid_connection_reports_where_conversion_stopped(self):
        with self.assertRaisesRegex(ValueError, "no parent at 192"):
            convert_chart("CNSI_ 0 192 2 0 384 6\n")


class SongAudio(unittest.TestCase):
    def test_repeated_import_keeps_local_tracks_and_counts_only_linked_songs(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            shared = root / "shared.ogg"
            shared.write_bytes(b"shared")
            songs = [{"id": name, "cue": "1", "charts": [{}]} for name in ("custom", "standard")]
            for song in songs:
                (root / song["id"]).mkdir()
            local = root / "custom" / "track.ogg"
            local.write_bytes(b"manual")
            results = [{"cue": "1", "output": shared.name}]

            first = link_songs(root, songs, results)
            self.assertEqual(first, link_songs(root, songs, results))
            self.assertEqual(b"manual", local.read_bytes())
            self.assertTrue((root / "standard" / "track.ogg").samefile(shared))
            self.assertEqual(1, first["linkedSongs"])
            self.assertEqual(["custom"], first["unavailableSongs"])
            self.assertEqual(str(local), first["linkErrors"][0]["target"])
