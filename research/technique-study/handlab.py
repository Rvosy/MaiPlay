"""Re-solve selected 14/14+ charts and measure the resulting contact logs on both revisions."""
import argparse
import hashlib
import json
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from subprocess import check_output, run

from run import HERE, ROOT, HARNESS, build
from summarize import read


def score(folder, chart, probe, arms):
    data = read(folder / 'results.json')
    movement = data['diagnostics']['movement']
    arm = json.loads(check_output(['dotnet', arms, folder / 'hands.json']))['current']
    tails = json.loads(check_output(['dotnet', probe, 'tails', chart, folder]))
    return dict(nonCP=[n['id'] for n in data['results'] if n['grade'] != 'Perfect'],
                gaps=len(data['gaps']), solved=data['isSolved'], dx=data['dxScore'],
                planar=movement['collisions']['count'], overspeed=movement['speedLimitViolations'],
                intersections=arm['intersectionTicks'], limbs=arm['limbTicks'],
                both=arm['bothTouchingTicks'], tails=tails)


def compare(case, row, old, new, source, probe, arms):
    a = score(old, source, probe, arms)
    b = score(new, source, probe, arms)
    common = a['tails'].keys() & b['tails'].keys()
    for result in (a, b):
        tails = result.pop('tails')
        result['finished'] = sum(tails[i] <= 1e-5 for i in common)
    return dict(key=case['key'], group=case['group'], title=read(new / 'results.json')['title'],
                chartHash=row['chartSha256'], matched=len(common), before=a, after=b,
                lost=sorted(set(b['nonCP']) - set(a['nonCP'])))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('library', type=Path)
    parser.add_argument('baseline', type=Path, help='7764e5a 的只读工作树')
    parser.add_argument('output', type=Path)
    parser.add_argument('--jobs', type=int, default=1)
    args = parser.parse_args()
    base = args.output.resolve()
    cases = read(HERE / 'handlab.json')
    rows = read(ROOT / 'reports/human-planner/level-14-final/ranking.json')['rows']
    lookup = {r['path'].split('/')[1][:6] + '-' + str(r['difficulty']): r for r in rows}
    versions = [(name, build(tree / 'tests' / HARNESS, base / name / 'build', HARNESS))
                for name, tree in [('before', args.baseline), ('after', ROOT)]]
    probe = build(HERE / 'probe', base / 'probe', 'Study')
    arms = build(HERE / 'arms', base / 'arms', 'ArmProbe')

    def evaluate(case):
        k = case['key']
        row = lookup[k]
        source = args.library / row['path']
        if hashlib.sha256(source.read_bytes()).hexdigest().upper() != row['chartSha256'].upper():
            raise ValueError(f'{k} 谱面指纹不符')
        for name, harness in versions:
            status = run(['dotnet', harness, '--plan-human', source, base / name / k, k[-1]])
            if status.returncode not in (0, 2):
                status.check_returncode()
        return compare(case, row, base / 'before' / k, base / 'after' / k, source, probe, arms)

    with ThreadPoolExecutor(args.jobs) as pool:
        results = list(pool.map(evaluate, cases))
    (base / 'comparison.json').write_text(json.dumps(results, ensure_ascii=False, indent=2) + '\n', encoding='utf8')


if __name__ == '__main__':
    main()
