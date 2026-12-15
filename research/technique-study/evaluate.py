"""Compare this checkout with a recorded technique-study baseline, without patching either tree."""
import argparse
import json
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from subprocess import PIPE, run

from run import HARNESS, HERE, ROOT, build
from summarize import chart_result, micro, read, sha


def probes(report, old, previous, library, output, prop):
    study = build(HERE / 'probe', output / 'probe', 'Study', prop)
    run(['dotnet', study, 'micro', output / 'micro.json'], check=True)
    matrix = read(output / 'micro.json')
    if matrix['CurrentRuleVersion'] != old['rule'] or matrix['timing'] != old['timing']:
        raise ValueError('规则版本或相同接触的判定已变化')
    baseline = read(previous / 'micro-baseline.json')
    for a, b in zip(baseline['cases'], matrix['cases'], strict=True):
        if any(a[k] != b[k] for k in ('kind', 'ms', 'direction', 'start')):
            raise ValueError('合成样本不一致')
    sample = build(HERE / 'excerpts', output / 'excerpts', 'Excerpts', prop)
    run(['dotnet', sample, library, output / 'excerpts.json'], check=True)
    excerpts = read(output / 'excerpts.json')
    if matrix['core'] != report['core']['candidate'] or excerpts['core'] != matrix['core']:
        raise ValueError('探针与整谱使用的 Core 不一致')
    if excerpts['selectionHash'] != old['selectionHash']:
        raise ValueError('摘段样本指纹不一致')
    report['selectionHash'] = excerpts['selectionHash']
    report['micro'] = dict(baseline=old['micro']['baseline'], candidate=micro(matrix))
    report['excerpts'] = dict(baseline=old['excerpts']['baseline'], candidate=excerpts['summary'])


def compare(case, baseline, candidate):
    entry = {k: case[k] for k in ('key', 'Title', 'chartHash')}
    windows = [{k: w[k] for k in ('Kind', 'Start', 'End', 'Ids', 'MaxMs')} for w in case['windows']]
    for label, path in [('baseline', baseline), ('candidate', candidate)]:
        stats, observations = chart_result(path, windows)
        for w, result in zip(windows, observations, strict=True):
            w[label] = result
        data = read(path / 'results.json')
        if data['title'] != case['Title'] or data['difficulty'] != case['Difficulty']:
            raise ValueError(f"{case['key']} 曲名或难度不一致")
        stats['peakMmPerSecond'] = round(data['diagnostics']['movement']['peakSpeedMillimetersPerSecond'], 2)
        stats['seconds'] = round(data['seconds'], 3)
        entry[label] = stats
    a, b = entry['baseline'], entry['candidate']
    if a['notes'] != b['notes']:
        raise ValueError(f"{case['key']} 音符数不一致")
    entry['windows'] = windows
    entry['lostCP'] = sorted(b['nonCP'].keys() - a['nonCP'].keys())
    entry['gainedCP'] = sorted(a['nonCP'].keys() - b['nonCP'].keys())
    entry['newMiss'] = sorted(i for i, grade in b['nonCP'].items() if grade in ('Miss', 'TooFast')
                              and a['nonCP'].get(i) not in ('Miss', 'TooFast'))
    return entry


def arm_sample(record):
    current = record['current']
    longest = current['longest']
    if isinstance(longest, list):
        longest = next(iter(longest), None)
    return dict(sampleTicks=record['sampleTicks'], longest=longest, **{k: current[k] for k in (
        'intersectionTicks', 'limbTicks', 'bothTouchingTicks', 'oneTouchingTicks',
        'airborneTicks', 'palmDistance', 'peakPalmSpeed', 'peakVelocityChange', 'windows')})


def evaluate(previous, library, output, charts, jobs):
    if output.is_relative_to(previous):
        raise ValueError('请在基线之外选择输出目录')
    old = read(previous / 'summary.json')
    selected = {c['key']: c for c in read(previous / 'scan.json')['cases']}
    cases = [selected[k] for k in dict.fromkeys(charts or selected)]
    paths = {c['key']: library / c['path'] for c in cases}
    for case in cases:
        if sha(paths[case['key']]) != case['chartHash']:
            raise ValueError(f"{case['key']} 谱面指纹不一致")
    harness = build(ROOT / 'tests' / HARNESS, output / 'player', HARNESS)
    core = harness.with_name('MaiPlay.Core.dll')
    prop = '-p:CoreAssembly=' + str(core)
    report = dict(rule=old['rule'], core=dict(baseline=old['core']['baseline'], candidate=sha(core)))
    arm = build(HERE / 'arms', output / 'arms', 'ArmProbe', prop)
    rendering = ROOT / 'src/MaiPlay/Rendering'
    sources = [*sorted((ROOT / 'src/MaiPlay.Core/Motion').glob('PlayerMotion*.cs')),
               *(rendering / name for name in ('PlayerModel.cs', 'HandRig.cs', 'FingerChain.cs', 'CabinetModel.cs')),
               HERE / 'arms/CharacterMesh.cs']
    report['render'] = {source.name: sha(source) for source in sources}
    if not charts:
        probes(report, old, previous, library, output, prop)

    def solve(case):
        key = case['key']
        original = previous / 'runs/baseline' / key
        current = output / 'runs' / key
        code = run(['dotnet', harness, '--plan-human', paths[key], current, str(case['Difficulty'])]).returncode
        if code not in (0, 2):
            raise RuntimeError(f'{key} 求解异常，退出码 {code}')
        result = compare(case, original, current)
        # 用同一版模型分别播放新旧轨迹，分开测量角色姿态与手顺的变化。
        inputs = [p / 'hands.json' for p in (original, current)]
        checks = run(['dotnet', arm, *inputs], check=True, stdout=PIPE, encoding='utf8')
        same, new = (arm_sample(json.loads(row)) for row in checks.stdout.splitlines())
        result['baseline']['arms'] = arm_sample(old['arms']['baseline'][key])
        result['oldHandsNewModel'] = same
        result['candidate']['arms'] = new
        return result

    with ThreadPoolExecutor(max_workers=jobs) as pool:
        report['charts'] = list(pool.map(solve, cases))
    return report


def markdown(report):
    rows = report['charts']
    lines = ['# 手顺验收对照', '', f"规则 `{report['rule']}`，基线 `{report['core']['baseline'][:12]}`，"
             f"实验版 `{report['core']['candidate'][:12]}`。共 {len(rows)} 张完整谱面，3D 相交按 240 Hz 采样。", '',
             '| 项目 | 基线 | 实验版 |', '|---|---:|---:|']
    versions = ['baseline', 'candidate']

    def metric(label, values):
        lines.append(f'| {label} | {values[0]} | {values[1]} |')

    if 'micro' in report:
        for kinds, key, label in [(None, 'solved', '合成例已解'), (('ring8', 'ring9'), 'continuous', '合成连续单手圈'),
                                  (('adjacent',), 'alternating', '合成邻键固定分工')]:
            groups = [[c for c in report['micro'][v] if not kinds or c['kind'] in kinds] for v in versions]
            metric(label, [f"{sum(c[key] for c in g)}/{sum(c['n'] for c in g)}" for g in groups])
        for kind, label in [('ring', '闭圈连续单手'), ('adjacent', '邻键固定分工'), ('distant', '非邻键固定分工')]:
            groups = [next(g for g in report['excerpts'][v] if g['kind'] == kind) for v in versions]
            metric('摘段已解且' + label, [f"{g['solvedAndStable']}/{g['samples']}" for g in groups])
    for kind, label in [('ring', '同手连续外圈'), ('adjacent', '固定分工交互')]:
        windows = [w for r in rows for w in r['windows'] if w['Kind'] == kind]
        if windows:
            counts = [sum(w[v]['stable'] and w[v]['cp'] for w in windows) for v in versions]
            metric(f'整谱内全部打出 Critical Perfect 的{label}', [f'{count}/{len(windows)}' for count in counts])
    for key, label in [('isSolved', '已解谱面'), ('nonCP', '未达到 Critical Perfect 的音符'), ('gaps', '缺口'),
                       ('collisions', '平面碰撞'), ('speedViolations', '超速段'), ('reversals', '方向反转')]:
        metric(label, [sum(len(r[v][key]) if key == 'nonCP' else r[v][key] for r in rows) for v in versions])
    metric('Miss 或 TooFast', [sum(grade in ('Miss', 'TooFast') for r in rows
                                        for grade in r[v]['nonCP'].values()) for v in versions])
    metric('3D 采样总数', [sum(r[v]['arms']['sampleTicks'] for r in rows) for v in versions])
    metric('3D 相交采样', [sum(r[v]['arms']['intersectionTicks'] for r in rows) for v in versions])
    metric('双接触时相交采样', [sum(r[v]['arms']['bothTouchingTicks'] for r in rows) for v in versions])
    metric('峰值手速（毫米/秒）', [max(r[v]['peakMmPerSecond'] for r in rows) for v in versions])
    control = sum(r['oldHandsNewModel']['intersectionTicks'] for r in rows)
    new = sum(r['candidate']['arms']['intersectionTicks'] for r in rows)
    worse = sum(r['candidate']['arms']['intersectionTicks'] > r['oldHandsNewModel']['intersectionTicks'] for r in rows)
    lines += ['', '上表比较旧版和完整实验版。相交按发生重叠的采样时刻计数，每个时刻只计一次。',
              f'快捷方式 A 和 B 都用实验版角色。固定模型后，相交采样从 {control} 变为 {new}，其中 {worse} 张谱面增加。'
              '下表最后一列单独列出这一变化，正数表示相交增多。', '',
              '| 谱面 | 新增 Critical Perfect | 丢失 Critical Perfect | 新增 Miss 或 TooFast | 达成率变化（百分点） | 整版相交变化 | 同模型相交变化 |',
              '|---|---:|---:|---:|---:|---:|---:|']
    for r in rows:
        a, b = r['baseline'], r['candidate']
        lines.append(f"| {r['Title']} ({r['key']}) | {len(r['gainedCP'])} | {len(r['lostCP'])} | "
                     f"{len(r['newMiss'])} | {b['achievement'] - a['achievement']:+.5f} | "
                     f"{b['arms']['intersectionTicks'] - a['arms']['intersectionTicks']:+} | "
                     f"{b['arms']['intersectionTicks'] - r['oldHandsNewModel']['intersectionTicks']:+} |")
    lines += ['', f"总计新增 {sum(len(r['gainedCP']) for r in rows)} 个 Critical Perfect，"
              f"丢失 {sum(len(r['lostCP']) for r in rows)} 个 Critical Perfect，"
              f"新增 {sum(len(r['newMiss']) for r in rows)} 个 Miss 或 TooFast。"
              '逐音符变动、手序和运动指标见 [详细结果](report.json)。']
    return '\n'.join(lines) + '\n'


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description='沿用旧验收组，只求解本工作树版本。')
    parser.add_argument('previous', type=Path, help='先前 technique-study 的本地输出目录')
    parser.add_argument('library', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--charts', nargs='+', help='仅测试选定整谱，例如 011175-4 011663-4')
    parser.add_argument('--jobs', type=int, default=4)
    args = parser.parse_args()
    folder = args.output.resolve()
    data = evaluate(args.previous.resolve(), args.library.resolve(), folder, args.charts, args.jobs)
    (folder / 'report.json').write_text(json.dumps(data, ensure_ascii=False, indent=2) + '\n',
                                       encoding='utf8', newline='\n')
    (folder / 'report.md').write_text(markdown(data), encoding='utf8', newline='\n')
    print(folder / 'report.md')
