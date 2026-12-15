"""Decode local AWB assets once per music cue and link the verified OGG into each song."""

import argparse
from concurrent.futures import ThreadPoolExecutor, as_completed
import json
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory


def encode(source, output, decoder, ffmpeg):
    # 与目标放在同一文件系统。完整解码通过后再写入共享缓存。
    with TemporaryDirectory(dir=output.parent) as work:
        wav = Path(work) / "track.wav"
        ogg = Path(work) / "track.ogg"
        subprocess.run([decoder, "-i", "-o", wav, source], capture_output=True, check=True)
        command = [ffmpeg, "-hide_banner", "-loglevel", "error"]
        subprocess.run([*command, "-i", wav, "-c:a", "libvorbis", "-q:a", "5", ogg],
                       capture_output=True, check=True)
        subprocess.run([*command, "-xerror", "-i", ogg, "-f", "null", "-"], capture_output=True, check=True)
        ogg.replace(output)


def decode_cue(cue, assets, root, decoder, ffmpeg):
    name = "music" + str(cue).zfill(6)
    source = assets.get(name + ".awb")
    if source is None:
        return {"cue": cue, "error": "AWB missing"}
    output = root / "audio" / (name + ".ogg")
    result = {"cue": cue, "source": str(source)}
    try:
        metadata = subprocess.run([decoder, "-m", source], capture_output=True, check=True,
                                  text=True, errors="replace").stdout
        streams = re.search(r"stream count:\s*(\d+)", metadata)
        if streams and int(streams[1]) != 1:
            raise ValueError(f"Multiple audio streams require selection: {metadata}")
        if not output.exists():
            encode(source, output, decoder, ffmpeg)
        result.update(output=str(output.relative_to(root)), bytes=output.stat().st_size, metadata=metadata)
    except subprocess.CalledProcessError as error:
        stderr = error.stderr.decode("utf-8", errors="replace") if isinstance(error.stderr, bytes) else error.stderr
        result.update(error=str(error), stderr=stderr)
    except (OSError, ValueError) as error:
        result["error"] = str(error)
    return result


def link_songs(root, songs, results):
    by_cue = {result["cue"]: result for result in results}
    linked = 0
    unavailable, conflicts = [], []
    for song in songs:
        if not song["charts"]:
            continue
        result = by_cue.get(song["cue"])
        if result is None or "error" in result:
            unavailable.append(song["id"])
            continue
        target = root / song.get("directory", song["id"]) / "track.ogg"
        original = root / result["output"]
        try:
            if not target.exists():
                target.hardlink_to(original)
            elif not target.samefile(original):
                raise FileExistsError(f"Existing track is not linked to {original}")
        except OSError as error:
            unavailable.append(song["id"])
            conflicts.append({"id": song["id"], "target": str(target), "error": str(error)})
        else:
            linked += 1
    summary = {"audio": results, "linkedSongs": linked, "unavailableSongs": unavailable}
    if conflicts:
        summary["linkErrors"] = conflicts
    return summary


def decode_library(output, decoder):
    root = output.resolve()
    report = json.loads((root / "report.json").read_text(encoding="utf-8"))
    decoder = decoder.resolve()
    ffmpeg = shutil.which("ffmpeg")
    if not decoder.is_file():
        raise FileNotFoundError(decoder)
    if not ffmpeg:
        raise FileNotFoundError("ffmpeg is not on PATH")

    source = Path(report["source"])
    assets = {path.name.lower(): path for path in sorted(source.rglob("*.awb"))}
    (root / "audio").mkdir(exist_ok=True)
    songs = report["songs"]
    cues = sorted({song["cue"] for song in songs if song["charts"] and song["cue"] is not None})
    results = []
    with ThreadPoolExecutor(max_workers=8) as pool:
        futures = [pool.submit(decode_cue, cue, assets, root, decoder, ffmpeg) for cue in cues]
        for future in as_completed(futures):
            results.append(future.result())
            if len(results) % 100 == 0:
                print("Audio processed", len(results), "/", len(cues), flush=True)

    results.sort(key=lambda result: result["cue"])
    summary = link_songs(root, songs, results)
    (root / "audio-report.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({
        "cues": len(results), "errors": [result for result in results if "error" in result],
        **{key: value for key, value in summary.items() if key != "audio"},
    }, ensure_ascii=False), flush=True)
    return 1 if summary["unavailableSongs"] else 0


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--decoder", type=Path, required=True)
    args = parser.parse_args(argv)
    return decode_library(args.output, args.decoder)


if __name__ == "__main__":
    raise SystemExit(main())
