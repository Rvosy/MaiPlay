"""按实际起滑时刻比较双滑分手、整谱判定和只保留单手输入时的判定。"""
import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path
from subprocess import PIPE, run

from continuity import VERSIONS, collect
from run import HERE, build
from summarize import read, sha


def category(slides):
    if len(slides) > 2:
        return 'multi'
    a, b = slides
    if any(s['isWifi'] for s in slides):
        return 'wifi'
    if a['startPosition'] == b['startPosition']:
        return 'commonHead'
    if all(abs(s['startPosition'] - s['endPosition']) == 4 for s in slides):
        return 'oppositeDiameter' if a['startPosition'] == b['endPosition'] else 'crossDiameter'
    return 'other'


def observe(key, group, index, results, strokes):
    actions, grades = [], []
    for slide in group['slides']:
        note = slide['id']
        event = slide['runs'][index]
        result = results[note]
        if (result['source'], result['time'], result['grade']) != (slide['source'], slide['time'], event['grade']):
            raise ValueError(f"{key} {VERSIONS[index]} #{note} 的谱面或重放判定与原记录不一致")
        actions.append(strokes[note])
        grades.append(event)
    # 单手重放能过判仅表示这只手的输入足够，原分工仍由两条轨各自的动作确认。
    row = dict(gestures=actions, results=grades, perfect=all(g['grade'] == 'Perfect' for g in grades),
               oneSideCP=[side for side in ('left', 'right') if all(g[side] == 'Perfect' for g in grades)],
               hands=[''.join(s['hand'][0] for s in path) or '-' for path in actions])
    if group['category'] in ('wifi', 'multi'):
        return row
    # 一条轨可能有接力。取不同手分别执行两轨时最长的重叠，负数表示最短间隔。
    overlap = max((min(a['end'], b['end']) - max(a['start'], b['start'])
                   for a in actions[0] for b in actions[1] if a['hand'] != b['hand']), default=None)
    if not all(actions):
        row['state'] = 'missing'
    elif overlap is None:
        row['state'] = 'singleHand'
    else:
        row['state'] = 'overlap' if overlap > 0 else 'staggered'
        row['overlapMs'] = round(1000 * overlap, 3)
    return row


def compare(probe, key, path, folders):
    reports = [read(folder / 'results.json') for folder in folders]
    difficulty = reports[0]['difficulty']
    cmd = ['dotnet', probe, path, str(difficulty), *(folder / 'hands.json' for folder in folders)]
    meta = json.loads(run(cmd, check=True, stdout=PIPE).stdout)
    for group in meta['groups']:
        group['category'] = category(group['slides'])
    for i, report in enumerate(reports):
        if report['title'] != meta['title'] or report['difficulty'] != difficulty:
            raise ValueError(f'{key} 曲名或难度不一致')
        results = {r['id']: r for r in report['results']}
        strokes = defaultdict(list)
        for stroke in sorted(report['strokes'], key=lambda r: r['start']):
            strokes[stroke['noteId']].append(stroke)
        for group in meta['groups']:
            group[VERSIONS[i]] = observe(key, group, i, results, strokes)
    for group in meta['groups']:
        for slide in group['slides']:
            del slide['runs'], slide['source']
    return dict(key=key, chartHash=sha(path), **meta)


def summarize(groups, version, standard):
    totals = Counter(groups=0, perfect=0, oneSideCP=0)
    if standard:
        totals.update(overlap=0, overlapCP=0, staggered=0, singleHand=0, missing=0)
    for group in groups:
        row = group[version]
        totals['groups'] += 1
        totals['perfect'] += row['perfect']
        totals['oneSideCP'] += bool(row['oneSideCP'])
        if standard:
            totals[row['state']] += 1
            totals['overlapCP'] += row['state'] == 'overlap' and row['perfect']
    return totals


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    for name in ('baseline', 'candidate', 'library', 'scan', 'output'):
        cli.add_argument(name, type=Path)
    cli.add_argument('--extra', nargs=2, action='append', default=[], metavar=('KEY', 'MAIDATA'),
                     help='补充 scan.json 之外的谱面，可多次使用，路径相对于曲库或为绝对路径')
    cli.add_argument('--core', type=Path, help='使用指定的 MaiPlay.Core.dll 统一重放两版输入')
    args = cli.parse_args()
    old, new = collect([args.baseline]), collect([args.candidate])
    if not old or old.keys() != new.keys():
        raise ValueError(f'两版应提供相同且非空的谱面集，差异为 {sorted(old.keys() ^ new.keys())}')
    cases = {c['key']: c for c in read(args.scan)['cases']}
    paths = {k: args.library / c['path'] for k, c in cases.items()}
    paths.update({key: args.library / path for key, path in args.extra})
    props = ['-p:CoreAssembly=' + str(args.core.resolve())] if args.core else []
    probe = build(HERE / 'dual', args.output / 'build', 'Dual', *props)
    report = dict(core=sha(probe.with_name('MaiPlay.Core.dll')), charts=[], summary={})
    for key in sorted(old):
        if key not in paths:
            raise ValueError(f'缺少 {key} 的谱面路径，请用 --extra 补充')
        chart = compare(probe, key, paths[key], [old[key], new[key]])
        if key in cases and chart['chartHash'] != cases[key]['chartHash']:
            raise ValueError(f'{key} 谱面指纹不一致')
        report['charts'].append(chart)
        for g in chart['groups']:
            a, b = g['baseline'], g['candidate']
            if any(a.get(field) != b.get(field) for field in ('state', 'hands', 'perfect', 'oneSideCP')):
                print(key, g['start'], '/'.join(s['path'] for s in g['slides']),
                      a['hands'], a.get('state'), '→', b['hands'], b.get('state'))
    groups = [g for chart in report['charts'] for g in chart['groups']]
    # Wi-Fi 和同起三轨以上单列。后四项是普通双滑的细分。
    standard = [g for g in groups if g['category'] not in ('wifi', 'multi')]
    print(f"{len(old)} 谱，同起 {len(groups)} 组，其中普通双滑 {len(standard)} 对")
    for kind in ('standard', 'wifi', 'multi', 'oppositeDiameter', 'crossDiameter', 'commonHead', 'other'):
        selected = standard if kind == 'standard' else [g for g in groups if g['category'] == kind]
        totals = {v: summarize(selected, v, kind not in ('wifi', 'multi')) for v in VERSIONS}
        report['summary'][kind] = totals
        for v in VERSIONS:
            print(kind, v, dict(totals[v]))
    (args.output / 'dual-slides.json').write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n',
                                                  encoding='utf8', newline='\n')


if __name__ == '__main__':
    main()
