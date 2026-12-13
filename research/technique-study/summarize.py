"""Summarize the paired observations without copying chart text or full replay data."""
import hashlib
import json
import statistics
import sys
from pathlib import Path


def read(file):
    return json.loads(file.read_text(encoding='utf8'))


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()


def micro(data):
    groups = {}
    for c in data['cases']:
        group = (c['kind'], c['ms'])
        groups.setdefault(group, []).append(c)
    return [dict(kind=kind, ms=ms, n=len(cs), solved=sum(c['IsSolved'] for c in cs),
                 alternating=sum(c['alternating'] for c in cs), continuous=sum(c['continuous'] for c in cs),
                 meanMm=round(statistics.mean(c['mm'] for c in cs), 2),
                 reversals=sum(c['DirectionReversalCount'] for c in cs),
                 crossings=sum(c['ProjectedCrossingCount'] for c in cs)) for (kind, ms), cs in groups.items()]


def chart_result(folder, windows):
    report = read(folder / 'results.json')
    grades = {r['id']: r['grade'] for r in report['results']}
    if len(grades) != report['notes']:
        raise ValueError(f'{folder} 未结算全部音符')
    strokes = {s['noteId']: s for s in report['strokes'] if s['channel'] == 'Button'}
    tracks = {t['hand']: t['frames'] for t in read(folder / 'hands.json')['hands']}
    observations = []
    for w in windows:
        steps = [strokes.get(i) for i in w['Ids']]
        hands = ''.join(s['hand'][0] if s else '-' for s in steps)
        if w['Kind'] == 'ring':
            stable = (all(steps) and len(set(hands)) == 1 and all(s['technique'] == 'Rotation' for s in steps)
                      and all(any(c['channel'] == 'Button' for c in f['contacts'])
                              for f in tracks[steps[0]['hand']]
                              if steps[0]['start'] - 1e-8 <= f['time'] <= steps[-1]['start'] + 1e-8))
        else:
            stable = all(steps) and all(a != b for a, b in zip(hands, hands[1:]))
        observations.append(dict(hands=hands, stable=stable, cp=all(grades[i] == 'Perfect' for i in w['Ids'])))
    m = report['diagnostics']['movement']
    summary = {k: report[k] for k in ['notes', 'dxScore', 'isSolved', 'achievement']}
    summary.update(nonCP={i: g for i, g in grades.items() if g != 'Perfect'}, gaps=len(report['gaps']),
                   collisions=m['collisions']['count'], speedViolations=m['speedLimitViolations'],
                   projected=m['projectedCrossingCount'], reversals=m['directionReversalCount'],
                   mm=round(m['totalDistanceMillimeters'], 1))
    return summary, observations


def arms(file):
    rows = [json.loads(line) for line in file.read_text(encoding='utf8').splitlines()]
    entries = {}
    for r in rows:
        key = Path(r['path']).parent.name
        entry = {k: r[k] for k in ['sampleTicks', 'difference']}
        for which in ['current', 'rest']:
            m = r[which]
            if m['intersectionTicks'] != sum(m[k] for k in ['oneTouchingTicks', 'bothTouchingTicks', 'airborneTicks']):
                raise ValueError(key)
            entry[which] = {k: v for k, v in m.items() if k not in ('partPairTicks', 'longest', 'intervals')}
            entry[which]['longest'] = next(iter(m['longest']), None)
        if r['current']['intersectionTicks'] - r['difference']['removed'] + r['difference']['added'] != r['rest']['intersectionTicks']:
            raise ValueError(key)
        entries[key] = entry
    return entries


def summarize(folder):
    variants = ['baseline', 'candidate']
    matrices = {v: read(folder / f'micro-{v}.json') for v in variants}
    if matrices['baseline']['timing'] != matrices['candidate']['timing']:
        raise ValueError('相同输入的判定发生变化')
    report = dict(rule=matrices['baseline']['CurrentRuleVersion'], timing=matrices['baseline']['timing'],
                  core={v: m['core'] for v, m in matrices.items()}, micro={v: micro(m) for v, m in matrices.items()})
    if (folder / 'scan.json').exists():
        scan = read(folder / 'scan.json')
        report.update(files=scan['files'], scope=scan['scope'], charts=[], excerpts={})
        for v in variants:
            data = read(folder / f'excerpts-{v}.json')
            if data['core'] != report['core'][v] or data['selectionHash'] != report.setdefault('selectionHash', data['selectionHash']):
                raise ValueError('程序集或摘段样本不一致')
            report['excerpts'][v] = data['summary']
        report['exceptions'] = data['exceptions']
        for v in ['circle', 'trill']:
            report['core'][v] = sha(folder / v / 'bin/MaiPlay.GameplayHarness/release/MaiPlay.Core.dll')
        probe = folder / 'arm-probe'
        report['render'] = {p.name: sha(p) for p in sorted((probe / 'renderer').glob('*.cs'))}
        report['mirror'] = [json.loads(line) for line in (probe / 'mirror.jsonl').read_text(encoding='utf8').splitlines()]
        for v, name in [('baseline', 'rest'), ('candidate', 'candidate-frozen')]:
            entries = arms(probe / (name + '.jsonl'))
            if entries.keys() != {c['key'] for c in scan['cases']}:
                raise ValueError(f'{name} 采样谱面与清单不一致')
            report.setdefault('arms', {})[v] = entries
        for case in scan['cases']:
            key = case['key']
            item = {k: case[k] for k in ['Title', 'key', 'Level', 'chartHash']}
            windows = case['windows']
            for v in report['core']:
                run = folder / 'runs' / v / key
                if v not in variants and not run.exists():
                    continue
                item[v], results = chart_result(run, windows if v in variants else [])
                for w, result in zip(windows, results):
                    w[v] = result
            item['windows'] = windows
            report['charts'].append(item)
    trial = folder / 'exchange'
    if (trial / 'arms.jsonl').exists():
        traces = [json.loads(line) for line in (trial / 'arms.jsonl').read_text(encoding='utf8').splitlines()]
        by_gap = {int(Path(r['path']).parent.name): r['current'] for r in traces}
        report['exchange'] = read(trial / 'timing.json')
        for obs in report['exchange']:
            effect = by_gap[obs['gapMs']]
            obs.update(intersectionTicks=effect['intersectionTicks'], bothTouchingTicks=effect['bothTouchingTicks'],
                       openingTicks=sum(min(b, 12 * 240) - a for a, b in effect['intervals'] if a < 12 * 240))
    path = folder / 'summary.json'
    path.write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n', encoding='utf8', newline='\n')
    print(path.resolve())


if __name__ == '__main__':
    summarize(Path(sys.argv[1]))
