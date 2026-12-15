"""Convert a local MA2 library to Simai song folders without modifying the source."""

import argparse
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET

if __package__:
    from .decode_official_audio import decode_library
    from .ma2 import convert
else:
    from decode_official_audio import decode_library
    from ma2 import convert


def folder_name(text):
    return re.sub(r'[<>:"/\\|?*\x00-\x1f]', "_", text).strip().rstrip(".")


def song_directory(songid, title, version_id, version_name):
    return f"{int(version_id):02d}_{folder_name(version_name)}/{int(songid):06d}_{folder_name(title)}"


def read_library(xmls):
    # 后加载的资源层覆盖同一首歌。版本名称可以由同版本的另一首歌提供。
    assets, versions = {}, {}
    for xml in xmls:
        root = ET.parse(xml).getroot()
        assets[root.findtext("name/id")] = (xml, root)
        version = root.findtext("AddVersion/str", "").strip()
        if version:
            versions[root.findtext("AddVersion/id")] = version
    return assets, versions


def convert_song(songid, xml, root, versions, output):
    version_id = root.findtext("AddVersion/id")
    if version_id not in versions:
        raise ValueError(f"{xml}: missing name for version {version_id}")
    version_name = versions[version_id]
    title = root.findtext("name/str", "")
    directory = song_directory(songid, title, version_id, version_name)
    dest = output / directory
    dest.mkdir(parents=True, exist_ok=True)
    record = {
        "id": songid, "directory": directory, "versionId": version_id,
        "version": version_name, "title": title, "source": str(xml),
        "cue": root.findtext("cueName/id"), "charts": [], "errors": [],
    }
    fields = [f"&title={title}", "&artist=" + root.findtext("artistName/str", ""), "&first=0"]
    for difficulty, entry in enumerate(root.findall("notesData/Notes"), start=2):
        name = entry.findtext("file/path", "")
        chart = xml.parent / name
        if not name or not chart.is_file():
            if entry.findtext("isEnable") == "true":
                record["errors"].append({"source": str(chart), "error": "Enabled chart file is missing"})
            continue
        try:
            text, stats = convert(chart)
        except (OSError, ValueError, IndexError, OverflowError) as error:
            record["errors"].append({"source": str(chart), "error": str(error)})
            continue
        level = entry.findtext("level", "0") + "." + entry.findtext("levelDecimal", "0")
        designer = entry.findtext("notesDesigner/str", "")
        fields.extend([f"&lv_{difficulty}={level}", f"&des_{difficulty}={designer}", f"&inote_{difficulty}={text}"])
        record["charts"].append({"difficulty": difficulty, "source": str(chart), "stats": stats})
    if record["charts"]:
        (dest / "maidata.txt").write_text("\n".join(fields), encoding="utf-8")
    return record


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--update", action="store_true")
    parser.add_argument("--decoder", type=Path)
    args = parser.parse_args(argv)
    if not args.source.is_dir():
        parser.error(f"Source directory does not exist: {args.source}")
    xmls = sorted(args.source.rglob("Music.xml"))
    if not xmls:
        parser.error(f"No Music.xml files found in {args.source}")
    if args.output.exists() and not args.update:
        parser.exit(1, f"Output already exists: {args.output}\n")
    args.output.mkdir(parents=True, exist_ok=True)

    assets, versions = read_library(xmls)
    songs, excluded = [], []
    for songid, (xml, root) in assets.items():
        if root.findtext("utageKanjiName", "").strip():
            excluded.append({"id": songid, "source": str(xml), "reason": "utage"})
            continue
        songs.append(convert_song(songid, xml, root, versions, args.output))
        if len(songs) % 200 == 0:
            print("Converted songs", len(songs), flush=True)

    report = {"source": str(args.source), "songs": songs, "excluded": excluded}
    (args.output / "report.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    errors = sum(len(song["errors"]) for song in songs)
    print(json.dumps({
        "songs": len(songs), "charts": sum(len(song["charts"]) for song in songs),
        "errors": errors, "excluded": len(excluded),
    }))
    if errors:
        return 1
    if args.decoder:
        return decode_library(args.output, args.decoder)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
