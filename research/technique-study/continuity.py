"""Compare matched GameplayHarness runs. Nominal slide waits come from the converted library's [seconds##…]."""
import argparse
import json
import re
from collections import Counter, defaultdict
from pathlib import Path
from subprocess import PIPE, run

from evaluate import arm_sample
from summarize import read, sha

VERSIONS = ('baseline', 'candidate')


def pairs(notes):
    # 双押按名义时刻和键位排序，不受求解器时移、判定先后或谱面两键书写顺序影响。
    groups = defaultdict(list)
    for n in notes:
        groups[round(n['time'], 7)].append(n)
    chords = {}
    for time, group in sorted(groups.items()):
        heads = sorted((n for n in group if n['kind'] != 'Slide'), key=lambda n: n['source'])
        if not heads:
            continue
        chords[time] = None  # 其他配置打断连打。
        if len(heads) != 2 or any(n['kind'] != 'Tap' for n in heads):
            continue
        keys = ''.join(n['source'][0] for n in heads)
        if keys[0] == keys[1]:
            continue
        slides = sorted((n for n in group if n['kind'] == 'Slide'), key=lambda n: n['source'])
        guide = None
        if [n['source'] for n in slides] == [n['source'] for n in heads]:
            starts = []
            for n in slides:
                wait = re.search(r'\[([\d.]+)##', n['source'])
                if not wait:
                    raise ValueError(f"音符 {n['id']} 缺少显式 Slide 等待秒数")
                starts.append(n['time'] + float(wait[1]))
            if abs(starts[0] - starts[1]) <= 1e-6:
                guide = starts[0], [n['id'] for n in slides]
        chords[time] = keys, [n['id'] for n in heads], guide

    times = list(chords)
    for i, start in enumerate(times):
        if chords[start] is None:
            continue
        keys, ids, guide = chords[start]
        targets = []
        if i + 1 < len(times) and times[i + 1] - start <= .1250001:
            targets.append(('repeat', i + 1))
        if guide:
            # 名义起滑可与下一组双星头重叠，中间允许有其他落键。实际触屏时移不改变选样。
            targets.extend(('guide', j) for j in range(i + 1, len(times)) if abs(times[j] - guide[0]) <= 1e-6)
        for kind, j in targets:
            end = times[j]
            if chords[end] and chords[end][0] == keys:
                edge = dict(kind=kind, keys=keys, start=start, end=end, first=ids, second=chords[end][1])
                if kind == 'guide':
                    edge.update(slides=guide[1], intervening=j - i - 1)
                yield edge


def observe(data, edges, version):
    buttons = {s['noteId']: s['hand'][0] for s in data['strokes'] if s['channel'] == 'Button'}
    slides = defaultdict(set)
    previous = {}
    last = {}
    for s in sorted(data['strokes'], key=lambda s: s['start']):
        hand, note = s['hand'][0], s['noteId']
        if s['technique'] == 'Slide':
            slides[note].add(hand)
        if s['channel'] == 'Button':
            previous[note] = last.get(hand)
        last[hand] = note
    motion = data['diagnostics']['movement']
    totals = Counter(notes=data['notes'], solved=int(data['isSolved']), gaps=len(data['gaps']),
                     nonCP=sum(n['grade'] != 'Perfect' for n in data['results']),
                     collisions=motion['collisions']['count'], speedViolations=motion['speedLimitViolations'],
                     repeat=0, repeat_same=0, repeat_swap=0, repeat_unknown=0,
                     guide=0, guide_same=0, guide_swap=0, guide_unknown=0,
                     idle=0, idle_swap=0, launch_same=0, launch_swap=0, launch_unknown=0)
    for edge in edges:
        a, b = (''.join(buttons.get(i, '-') for i in edge[name]) for name in ('first', 'second'))
        # 被其他动作覆盖的 CP 也可能没有独立手位。缺失不算换手或保持。
        status = 'unknown' if a not in ('LR', 'RL') or b not in ('LR', 'RL') else 'swap' if a != b else 'same'
        edge[version] = dict(first=a, second=b, status=status)
        if edge['kind'] == 'guide':
            # 有滑轨穿插时，下一拍可能恰好在对侧接回。把双手都没有中间动作的情况另计。
            idle = status != 'unknown' and {previous.get(i) for i in edge['second']} == set(edge['first'])
            totals['idle'] += int(idle)
            totals['idle_swap'] += int(idle and status == 'swap')
            hands = ''.join(next(iter(slides[i])) if len(slides[i]) == 1 else '-' for i in edge['slides'])
            launch = 'unknown' if '-' in hands or b not in ('LR', 'RL') else 'same' if hands == b else 'swap'
            totals['launch_' + launch] += 1
            edge[version].update(idle=idle, slides=hands, launch=launch)
        totals[edge['kind']] += 1
        totals[edge['kind'] + '_' + status] += 1
    return totals


def compare(key, folders, probe):
    reports = [read(p / 'results.json') for p in folders]
    if any(reports[0][k] != reports[1][k] for k in ('title', 'difficulty')):
        raise ValueError(f'{key} 曲名或难度不一致')
    notes = [sorted(r['results'], key=lambda n: n['id']) for r in reports]
    changes = []
    for a, b in zip(*notes, strict=True):
        if any(a[k] != b[k] for k in ('id', 'time', 'kind', 'source')):
            raise ValueError(f"{key} 音符 {a['id']} 不一致")
        if a['grade'] != b['grade']:
            changes.append(dict(id=a['id'], kind=a['kind'], time=a['time'], baseline=a['grade'], candidate=b['grade']))
    if any(r['notes'] != len(notes[0]) for r in reports):
        raise ValueError(f'{key} 未结算所有音符')
    edges = list(pairs(notes[0]))
    stats = {v: observe(data, edges, v) for v, data in zip(VERSIONS, reports)}
    if probe:
        process = run(['dotnet', probe, *(p / 'hands.json' for p in folders)], check=True, stdout=PIPE, encoding='utf8')
        for v, line in zip(VERSIONS, process.stdout.splitlines(), strict=True):
            arms = arm_sample(json.loads(line))
            for metric in ('sampleTicks', 'intersectionTicks', 'bothTouchingTicks', 'limbTicks'):
                stats[v][metric] = arms[metric]
    return dict(key=key, title=reports[0]['title'], edges=edges, **stats, changes=changes,
                achievementDelta=round(reports[1]['achievement'] - reports[0]['achievement'], 7),
                dxScoreDelta=reports[1]['dxScore'] - reports[0]['dxScore'],
                lostCP=[c['id'] for c in changes if c['baseline'] == 'Perfect'],
                gainedCP=[c['id'] for c in changes if c['candidate'] == 'Perfect'],
                newMiss=[c['id'] for c in changes if c['candidate'] in ('Miss', 'TooFast')
                         and c['baseline'] not in ('Miss', 'TooFast')])


def collect(roots):
    runs = {}
    for root in roots:
        for path in root.glob('*/results.json'):
            key = path.parent.name
            if key in runs:
                raise ValueError(f'重复谱面 {key}')
            runs[key] = path.parent
    return runs


def compare_runs(before, after, probe):
    keys = sorted(before.keys() & after.keys())
    if not keys:
        raise ValueError('两个 runs 目录没有同名谱面')
    summary = dict(charts=[], baseline=Counter(), candidate=Counter(),
                   onlyBaseline=sorted(before.keys() - after.keys()), onlyCandidate=sorted(after.keys() - before.keys()))
    if probe:
        summary['armProbe'] = sha(probe)
    if summary['onlyBaseline'] or summary['onlyCandidate']:
        print('仅基线', summary['onlyBaseline'], '仅实验版', summary['onlyCandidate'])
    for key in keys:
        row = compare(key, [before[key], after[key]], probe)
        summary['charts'].append(row)
        for v in VERSIONS:
            summary[v].update(row[v])
        for edge in row['edges']:
            if any(edge[v]['status'] != 'same' or edge[v].get('launch', 'same') != 'same' for v in VERSIONS):
                hands = ["→".join(edge[v][k] for k in ('first', 'second', 'slides') if k in edge[v]) for v in VERSIONS]
                print(key, edge['kind'], edge['keys'], f"{edge['start']:.4f}–{edge['end']:.4f}", *hands)
        for c in row['changes']:
            print(key, f"#{c['id']} {c['time']:.4f}s", c['baseline'], '→', c['candidate'])
    print(f'{len(keys)} 谱。按键号升序，- 表示无独立动作。换手按双押间的转换次数统计。')
    for v in VERSIONS:
        s = summary[v]
        print(v, f"连打换手 {s['repeat_swap']}/{s['repeat']}，未定 {s['repeat_unknown']}，"
                 f"星头到复打换手 {s['guide_swap']}/{s['guide']}，未定 {s['guide_unknown']}，"
                 f"其中无中间动作换手 {s['idle_swap']}/{s['idle']}，"
                 f"复打到滑轨分手变化 {s['launch_swap']}，未定 {s['launch_unknown']}，非 CP {s['nonCP']}",
              f"3D 相交 {s['intersectionTicks']}，双接触 {s['bothTouchingTicks']}" if probe else '')
    for k in ('gainedCP', 'lostCP', 'newMiss'):
        summary[k] = sum(len(row[k]) for row in summary['charts'])
        print(k, summary[k])
    return summary


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description='比较双押连打和双滑起点的左右手分工。')
    parser.add_argument('baseline', type=Path)
    parser.add_argument('candidate', type=Path)
    parser.add_argument('--extra-baseline', type=Path, action='append', default=[])
    parser.add_argument('--arm-probe', type=Path, help='使用同一个 ArmProbe.dll 重放两个版本')
    parser.add_argument('--output', type=Path, help='可选的 JSON 明细文件')
    args = parser.parse_args()
    report = compare_runs(collect([args.baseline, *args.extra_baseline]), collect([args.candidate]), args.arm_probe)
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n', encoding='utf8', newline='\n')
