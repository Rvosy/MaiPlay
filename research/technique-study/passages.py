"""对照高速双扫接双滑。复用 GameplayHarness 的整谱入口，保留预览所需的谱面与回放。"""

import argparse
from concurrent.futures import ThreadPoolExecutor
from itertools import product
import json
from pathlib import Path
import subprocess


def chart(bpm, mirror, hold, first):
    if mirror:
        body = "{8}2/1,7,{16}5/1,6/2,7/3,8/4,{4}5p1[8:1]/1p5[8:1],5<8[8:1]/1>4[8:1],5/1,8b/6h[16:3]"
        tail = "{16},,,3h[16:3],,,1"
    else:
        body = "{8}7/8,2,{16}4/8,3/7,2/6,1/5,{4}4q8[8:1]/8q4[8:1],4>1[8:1]/8<5[8:1],4/8,1b/3h[16:3]"
        tail = "{16},,,6h[16:3],,,8"
    name = f"{bpm} BPM" + (" mirror" if mirror else "") + (" hold" if hold else "")
    return (f"&title={name}\n&artist=MaiPlay\n&first={first}\n&lv_5=14\n"
            f"&inote_5=({bpm}){body}{tail if hold else ''},E\n")


def check(result):
    hands = {s["noteId"]: s["hand"] for s in result["strokes"]}
    # 编号按上方固定测试谱的解析次序。缺少独立动作不能算作同手。
    def same(a, b):
        return a in hands and hands[a] == hands.get(b)
    return {
        "solved": result["isSolved"],
        "head": same(11, 12) and same(13, 14),
        "launch": same(12, 15) and same(14, 17) and same(16, 19) and same(18, 20),
        "exit": same(12, 18) and same(14, 16),
        "explicit": len(hands) == result["notes"],
    }


def measure_arms(probe, output, keys):
    paths = [output / key / "hands.json" for key in keys]
    proc = subprocess.run(["dotnet", probe, *paths], stdout=subprocess.PIPE, check=True)
    (output / "arms.jsonl").write_bytes(proc.stdout)
    samples = [json.loads(line) for line in proc.stdout.decode("utf-8-sig").splitlines()]
    print("BPM  cases  intersections  limbs  bothTouching  peakPalmSpeed")
    for bpm in sorted({key.split("-")[0] for key in keys}):
        group = [sample["current"] for key, sample in zip(keys, samples, strict=True) if key.startswith(f"{bpm}-")]
        metrics = ["intersectionTicks", "limbTicks", "bothTouchingTicks"]
        print(bpm, len(group), *(sum(r[k] for r in group) for k in metrics), max(r["peakPalmSpeed"] for r in group))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("harness", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--jobs", type=int, default=4)
    parser.add_argument("--arm-probe", type=Path, help="用同版 ArmProbe 重放所有短谱")
    args = parser.parse_args()

    def run(case):
        bpm, mirror, hold, first = case
        key = f"{bpm}-{mirror}-{hold}-{first}"
        folder = args.output / key
        folder.mkdir(parents=True, exist_ok=True)
        source = folder / "maidata.txt"
        source.write_text(chart(*case), encoding="utf-8")
        proc = subprocess.run(["dotnet", args.harness, "--plan-human", source, folder, "5"],
                              stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        (folder / "plan.log").write_bytes(proc.stdout)
        if proc.returncode not in (0, 2):
            raise RuntimeError(f"{key} 求解失败，详见 {folder / 'plan.log'}")
        result = json.loads((folder / "results.json").read_text(encoding="utf-8-sig"))
        return key, check(result)

    speeds = [185, 200, 210, 220, 230, 240, 250, 255, 260, 265, 270, 275, 280, 285]
    cases = product(speeds, [0, 1], [0, 1], ["1.003", "4.324324324324"])
    with ThreadPoolExecutor(args.jobs) as pool:
        rows = dict(pool.map(run, cases))
    (args.output / "summary.json").write_text(json.dumps(rows, indent=2), encoding="utf-8")
    print("BPM  solved  head  launch  exit  explicit  all")
    for bpm in speeds:
        group = [row for key, row in rows.items() if key.startswith(f"{bpm}-")]
        print(bpm, *(sum(r[k] for r in group) for k in group[0]), sum(all(r.values()) for r in group))
    if args.arm_probe:
        measure_arms(args.arm_probe, args.output, rows)


if __name__ == "__main__":
    main()
