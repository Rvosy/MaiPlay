"""Rebuild isolated planner variants and collect the same inputs for each run."""
import argparse
import hashlib
import json
import os
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime
from pathlib import Path
from shutil import copy2
from subprocess import run

from summarize import summarize

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
HARNESS = 'MaiPlay.GameplayHarness'
CHARTS = '000143-5 000363-5 000462-5 000746-5 000756-6 000799-5 000834-5 011167-5 011175-4 011223-4 011255-5 011379-5 011663-4 011663-6 011752-4 011882-4'.split()
ABLATION = '000363-5 000799-5 011167-5 011175-4'.split()


def build(project, dest, name, *props):
    run(['dotnet', 'build', project, '-c', 'Release', '--artifacts-path', dest, *props], check=True)
    return dest / 'bin' / name / 'release' / (name + '.dll')


def planner(output, name, patches):
    target = Path('tests') / HARNESS
    if patches:
        # 在新输出目录中打补丁。工作树中的项目只读。
        copy = output / ('source-' + name)
        for folder in [Path('src/MaiPlay.Core'), target]:
            (copy / folder).mkdir(parents=True)
            for source in folder.iterdir():
                if source.suffix in {'.cs', '.csproj'}:
                    copy2(source, copy / source)
        for patch in patches:
            run(['git', 'apply', '--directory=' + copy.as_posix(), HERE / (patch + '.patch')], check=True)
        target = copy / target
    return build(target, output / name, HARNESS)


def collect(output, library):
    variants = {'baseline': [], 'candidate': ['trill', 'circle']}
    if library:
        variants.update(trill=['trill'], circle=['circle'])
    binaries = {v: planner(output, v, patches) for v, patches in variants.items()}
    for v in ['baseline', 'candidate']:
        prop = '-p:CoreAssembly=' + str(binaries[v].resolve().with_name('MaiPlay.Core.dll'))
        probe = build(HERE / 'probe', output / ('probe-' + v), 'Study', prop)
        run(['dotnet', probe, 'micro', output / f'micro-{v}.json'], check=True)
        if not library:
            continue
        if v == 'baseline':
            run(['dotnet', probe, 'scan', library, output / 'scan.json', *CHARTS], check=True)
        slices = build(HERE / 'excerpts', output / ('excerpts-' + v), 'Excerpts', prop)
        run(['dotnet', slices, library, output / f'excerpts-{v}.json'], check=True)
    if not library:
        return

    cases = json.loads((output / 'scan.json').read_text(encoding='utf8'))['cases']
    paths = {c['key']: library / c['path'] for c in cases}

    def solve(item):
        v, key = item
        dest = output / 'runs' / v / key
        code = run(['dotnet', binaries[v], '--plan-human', paths[key], dest, key.split('-')[1]]).returncode
        if code not in (0, 2):
            raise RuntimeError(f'{v} {key} 求解异常，退出码 {code}')

    with ThreadPoolExecutor(max_workers=4) as workers:
        jobs = ((v, key) for v in variants for key in (ABLATION if v in ('circle', 'trill') else CHARTS))
        list(workers.map(solve, jobs))

    probe = output / 'arm-probe'
    rendering = probe / 'renderer'
    rendering.mkdir(parents=True)
    for file in ['PlayerModel', 'PlayerMotion', 'CharacterMesh', 'SceneCamera', 'CabinetModel']:
        source = 'src/MaiPlay.Core' if file == 'PlayerMotion' else 'src/MaiPlay/Rendering'
        copy2(Path(source) / (file + '.cs'), rendering)
    arm = build(HERE / 'arms', probe / 'frozen', 'ArmProbe', '-p:Rendering=' + str(rendering.resolve()),
                '-p:CoreAssembly=' + str(binaries['baseline'].resolve().with_name('MaiPlay.Core.dll')))
    for name, args in [('mirror', ['--mirror']), ('rest', ['--rest', output / 'runs/baseline']),
                       ('candidate-frozen', ['--rest', output / 'runs/candidate'])]:
        with (probe / f'{name}.jsonl').open('wb') as log:
            run(['dotnet', arm, *args], stdout=log, check=True)
    exchange = output / 'exchange'
    run(['dotnet', output / 'probe-baseline/bin/Study/release/Study.dll', 'exchange', paths['011663-4'],
         output / 'runs/baseline/011663-4/hands.json', exchange], check=True)
    with (exchange / 'arms.jsonl').open('wb') as log:
        run(['dotnet', arm, exchange], stdout=log, check=True)
    for case in cases:
        if hashlib.sha256(paths[case['key']].read_bytes()).hexdigest().upper() != case['chartHash']:
            raise ValueError(f"谱面在实验期间变化 {case['key']}")


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--library', type=Path, help='提供转换曲库时额外复跑摘段、整谱和 3D 对照')
    args = parser.parse_args()
    library = args.library.resolve() if args.library else None
    os.chdir(ROOT)
    output = Path('artifacts') / datetime.now().strftime('technique-study-%Y%m%d-%H%M%S-%f')
    output.mkdir(parents=True)
    print(output.resolve(), flush=True)
    collect(output, library)
    summarize(output)
