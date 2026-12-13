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


def preparation_row(pair, folder):
    """压缩逐音回放，剔除基线已经采用的双段接力。"""
    def summary(version):
        score = pair[version]
        m = score['preparation']
        return dict(solved=score['solved'], nonCP=score['nonCP'], moves=m['moves'], waited=m['waited'],
                    intersections=score['intersections'], limbs=score['limbs'], both=score['both'])

    def midway(obs):
        return [obs['remaining'], round(obs['progress'], 4)]

    before, after = (pair[v]['preparation'] for v in ('before', 'after'))
    old = {x['Id']: x for x in before['observations']}
    arcs = [dict(id=x['Id'], before=midway(old[x['Id']]), after=midway(x))
            for x in after['observations'] if x['isolatedArc']]
    data = read(folder / 'results.json')
    usage = data['diagnostics']['techniqueUsage']
    hits = {r['id']: r for r in data['results']}
    relays = {s['id'] for s in before['splits']}
    splits = [dict(s) for s in after['splits'] if s['id'] not in relays]
    if not len(splits) == usage.get('slide-prepare', 0) == usage.get('slide-resume', 0):
        raise ValueError(f"{pair['key']} 新增双段动作与预划、补尾数不符")
    for s in splits:
        s['cpOffsetMs'] = round(hits[s['id']]['differenceSeconds'] * 1000, 3)
        for time in ('start', 'free', 'resume', 'end'):
            s[time] = round(s[time], 4)
    return dict(key=pair['key'], title=pair['title'], sha256=pair['chartHash'],
                before=summary('before'), after=summary('after'), splits=splits,
                late=usage.get('slide-late', 0), gapStrikes=usage.get('slide-gap-strike', 0), arcs=arcs)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('library', type=Path)
    parser.add_argument('baseline', type=Path, help='对照版本的只读工作树')
    parser.add_argument('output', type=Path)
    parser.add_argument('--preparation', action='store_true', help='增加慢星手元样本并测量回正、预划与补尾')
    parser.add_argument('--jobs', type=int, default=1)
    args = parser.parse_args()
    base = args.output.resolve()
    cases = read(HERE / 'handlab.json')
    if args.preparation:
        cases.extend(dict(key=k, group='slow') for k in ('011318-5', '011596-5', '011663-5', '011821-5'))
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
        result = compare(case, row, base / 'before' / k, base / 'after' / k, source, probe, arms)
        if args.preparation:
            for name, _ in versions:
                output = check_output(['dotnet', probe, 'preparation', source, base / name / k])
                result[name]['preparation'] = json.loads(output)
        return result

    with ThreadPoolExecutor(args.jobs) as pool:
        results = list(pool.map(evaluate, cases))
    (base / 'comparison.json').write_text(json.dumps(results, ensure_ascii=False, indent=2) + '\n', encoding='utf8')

    if args.preparation:
        rows = (preparation_row(r, base / 'after' / r['key']) for r in results)
        lines = ('  ' + json.dumps(row, ensure_ascii=False) for row in rows)
        (base / 'preparation.json').write_text('[\n' + ',\n'.join(lines) + '\n]\n', encoding='utf8')


if __name__ == '__main__':
    main()
