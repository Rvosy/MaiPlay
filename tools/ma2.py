"""Convert a local MA2 chart to Simai text and the statistics in report.json."""

from bisect import bisect_right
from collections import Counter, defaultdict
from dataclasses import dataclass
from heapq import heappop, heappush
from math import isfinite
from pathlib import Path

LEGACY = {"BRK": "BRTAP", "XTP": "EXTAP", "XHO": "EXHLD", "BST": "BRSTR", "XST": "EXSTR"}
HEADS = {"TAP": "Tap", "STR": "Tap", "HLD": "Hold", "TTP": "Touch", "THO": "TouchHold"}
SYMBOLS = {
    "SI_": "-", "SUL": "p", "SUR": "q", "SSL": "s", "SSR": "z",
    "SV_": "v", "SXL": "pp", "SXR": "qq", "SF_": "w",
}
SLIDES = SYMBOLS.keys() | {"SCL", "SCR", "SLL", "SLR"}
META = {
    "VERSION", "FES_MODE", "BPM_DEF", "MET_DEF", "RESOLUTION", "CLK_DEF",
    "COMPATIBLE_CODE", "BPM", "MET", "CLK", "SEF",
}


def number(value):
    return format(value, ".12f").rstrip("0").rstrip(".")


class TempoMap:
    def __init__(self, rows):
        resolution = next((row[1] for row in rows if row[0] == "RESOLUTION"), None)
        if resolution is None or int(resolution) <= 0:
            raise ValueError("Missing or invalid RESOLUTION")
        self.resolution = int(resolution)
        self.changes = sorted((self.tick(row), float(row[3])) for row in rows if row[0] == "BPM")
        if not self.changes or self.changes[0][0] != 0:
            raise ValueError("Missing initial BPM")
        if any(not isfinite(bpm) or bpm <= 0 for _, bpm in self.changes):
            raise ValueError("BPM must be finite and positive")

        self.ticks = [tick for tick, _ in self.changes]
        self.times = [0.0]
        for (tick, bpm), (following, _) in zip(self.changes, self.changes[1:]):
            self.times.append(self.times[-1] + (following - tick) * 240 / self.resolution / bpm)

    def tick(self, row):
        return int(row[1]) * self.resolution + int(row[2])

    def seconds(self, tick):
        index = bisect_right(self.ticks, tick) - 1
        start, bpm = self.changes[index]
        return self.times[index] + (tick - start) * 240 / self.resolution / bpm


@dataclass(slots=True)
class Head:
    kind: str
    position: int
    token: str
    length: int
    is_break: bool
    is_ex: bool
    star: bool


@dataclass(slots=True)
class Slide:
    tick: int
    position: int
    wait: int
    end_tick: int
    target: int
    is_break: bool
    segments: list[str]


@dataclass(slots=True)
class Result:
    kind: str
    time: float
    end: float
    is_break: bool
    is_ex: bool = False
    segments: int = 0
    slide_start: float = 0


def shape(kind, position):
    if kind == "SCL":
        return ">" if 3 <= position <= 6 else "<"
    if kind == "SCR":
        return "<" if 3 <= position <= 6 else ">"
    if kind == "SLL":
        return "V" + str((position - 3) % 8 + 1)
    if kind == "SLR":
        return "V" + str((position + 1) % 8 + 1)
    return SYMBOLS[kind]


def parse_note(row, tick):
    command = LEGACY.get(row[0], row[0])
    if command in HEADS or command in SLIDES:
        command = "NM" + command
    prefix, kind = command[:2], command[2:]
    if prefix not in ("NM", "BR", "EX", "BX", "CN") or (kind not in HEADS and kind not in SLIDES):
        raise ValueError(f"Unknown command {command}")
    position = int(row[3]) + 1
    is_break, is_ex = prefix[0] == "B", prefix[1] == "X"
    if kind in SLIDES:
        if is_ex:
            raise ValueError(f"Unsupported EX slide {command}")
        wait, length, target = int(row[4]), int(row[5]), int(row[6]) + 1
        return Slide(tick, position, wait, tick + wait + length, target, is_break,
                     [shape(kind, position) + str(target)])

    if prefix == "CN":
        raise ValueError(f"Connection requires a slide, got {command}")
    length = int(row[4]) if kind in ("HLD", "THO") else 0
    if kind in ("TTP", "THO"):
        region_index = 4 if kind == "TTP" else 5
        region = row[region_index]
        token = region + ("" if region == "C" else str(position))
        if row[region_index + 1] == "1":
            token += "f"
    else:
        token = str(position) + ("b" if is_break else "") + ("x" if is_ex else "")
        if kind == "STR":
            token += "$"
    return Head(HEADS[kind], position, token, length, is_break, is_ex, kind == "STR")


def connect_slides(slides, connections):
    # 同一时刻在同一键收尾的分支，按星头时刻和源文件顺序接续。
    tails = defaultdict(list)
    for order, slide in enumerate(slides):
        heappush(tails[slide.end_tick, slide.target], (slide.tick, order, slide))
    for link in sorted(connections, key=lambda item: item.tick):
        parents = tails[link.tick, link.position]
        if not parents:
            raise ValueError(f"Connection has no parent at {link.tick}")
        if link.wait:
            raise ValueError("Connection has nonzero wait")
        entry = heappop(parents)
        parent = entry[2]
        parent.segments.extend(link.segments)
        parent.end_tick, parent.target = link.end_tick, link.target
        heappush(tails[parent.end_tick, parent.target], entry)


def parse_notes(rows, tempo):
    groups = defaultdict(list)
    slides, connections = [], []
    controls = Counter()
    for line, row in enumerate(rows, 1):
        command = row[0]
        if command in META or command.startswith(("T_REC_", "T_NUM_", "T_JUDGE_", "TTM_")):
            if command in ("SEF", "CLK"):
                controls[command] += 1
            continue
        try:
            tick = tempo.tick(row)
            note = parse_note(row, tick)
        except (IndexError, ValueError) as error:
            raise ValueError(f"MA2 record {line} ({command}): {error}") from error
        if command.startswith("CN"):
            connections.append(note)
        else:
            groups[tick].append(note)
            if isinstance(note, Slide):
                slides.append(note)
    if connections:
        connect_slides(slides, connections)
    return groups, controls


def render_group(group, tick, tempo, results):
    time = tempo.seconds(tick)
    tokens = []
    slides = [note for note in group if isinstance(note, Slide)]

    def render_slide(slide):
        # CN 是一条连续轨迹，整条星星只写一次等待和总移动时长。
        start = tempo.seconds(tick + slide.wait)
        end = tempo.seconds(slide.end_tick)
        results.append(Result("Slide", time, end, slide.is_break, segments=len(slide.segments), slide_start=start))
        path = "".join(slide.segments) + ("b" if slide.is_break else "")
        return f"{path}[{number(start - time)}##{number(end - start)}]"

    for head in group:
        if isinstance(head, Slide):
            continue
        token = head.token
        end = tempo.seconds(tick + head.length) if head.length else time
        if head.kind in ("Hold", "TouchHold"):
            token += f"h[#{number(end - time)}]"
        if head.star:
            token += "*".join(render_slide(s) for s in slides if s.position == head.position)
            slides = [s for s in slides if s.position != head.position]
        tokens.append(token)
        results.append(Result(head.kind, time, end, head.is_break, head.is_ex))
    for slide in slides:
        tokens.append(f"{slide.position}?{render_slide(slide)}")
    return "/".join(tokens)


def statistics(results, controls):
    return {
        "count": len(results),
        "kinds": dict(Counter(note.kind for note in results)),
        "breaks": sum(note.is_break for note in results),
        "ex": sum(note.is_ex for note in results),
        "segments": sum(note.segments for note in results),
        "sumTime": sum(note.time for note in results),
        "sumEnd": sum(note.end for note in results),
        "sumSlideStart": sum(note.slide_start for note in results if note.kind == "Slide"),
        "lastEnd": max((note.end for note in results), default=0),
        "controls": dict(controls),
    }


def convert(path: Path):
    rows = [line.split() for line in path.read_text(encoding="utf-8-sig").splitlines() if line.strip()]
    tempo = TempoMap(rows)
    groups, controls = parse_notes(rows, tempo)
    results = []
    events = {tick: render_group(group, tick, tempo, results) for tick, group in sorted(groups.items())}
    stats = statistics(results, controls)
    # 保留长条或星星中途的变速。曲尾之后的 BPM 不延长谱面。
    for tick, bpm in dict(tempo.changes).items():
        if tempo.seconds(tick) <= stats["lastEnd"]:
            events[tick] = f"({number(bpm)})" + events.get(tick, "")

    output = []
    previous = 0.0
    for tick, token in sorted(events.items()):
        time = tempo.seconds(tick)
        if time > previous:
            output.append(f"{{#{number(time - previous)}}},\n")
        output.append(token)
        previous = time
    return "".join(output) + "\nE\n", stats
