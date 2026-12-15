"""纯性能改动的等价性检查。对照 GameplayHarness 的完整回放和逐音快照。"""

from filecmp import cmp
import json
from pathlib import Path
import sys


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def verify(before, after):
    a, b = (read(root / "run.json") for root in (before, after))
    if not a["cases"] or a["errors"] or b["errors"]:
        raise ValueError("回归集为空或有运行异常")
    for field in ("format", "ruleVersion", "cases", "maxSpeedMillimetersPerSecond",
                  "handBodyRadiusMillimeters", "judgementRadiusMillimeters"):
        if a[field] != b[field]:
            raise ValueError(f"回归条件不同，检查 {field}")
    differences = []
    for case in a["cases"]:
        key = f"{case['song']}-{case['difficulty']}"
        old, new = before / key, after / key
        if not cmp(old / "hands.json", new / "hands.json", shallow=False):
            differences.append(f"{key} 手部轨迹不同")
        left, right = (read(root / "snapshot.json") for root in (old, new))
        for snapshot in (left, right):
            del snapshot["summary"]["seconds"]
        if left != right:
            differences.append(f"{key} 谱面、判定或运动快照不同")
    if differences:
        raise ValueError("\n".join(differences))
    print(f"{after.name} 共 {len(a['cases'])} 张，回放文件与逐音快照一致。")


if __name__ == "__main__":
    if len(sys.argv) != 3:
        raise SystemExit("用法：verify_regression.py 基线目录 回归结果目录")
    verify(Path(sys.argv[1]), Path(sys.argv[2]))
