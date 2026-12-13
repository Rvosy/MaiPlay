#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$Library,
    [Parameter(Mandatory)][string]$Evaluation,
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Output
)

$ErrorActionPreference = 'Stop'
$player = Get-Item -LiteralPath $Exe
$cases = (Get-Content -LiteralPath (Join-Path $Baseline 'scan.json') -Raw -Encoding UTF8 | ConvertFrom-Json).cases
# 起播秒数直接写入命令行，避免本机小数点格式影响解析。
$starts = [ordered]@{
    '011175-4' = '157.5'
    '011663-4' = '4.5'
    '000363-5' = '59.5'
    '011167-5' = '130.5'
    '011223-4' = '116'
    '011882-4' = '121'
    '011663-6' = @('49', '73.5')
}
$runs = [ordered]@{
    'A 原手顺' = Join-Path $Baseline 'runs\baseline'
    'B 新手顺' = Join-Path $Evaluation 'runs'
}

# 先核对所有谱面和回放路径，避免只生成半组快捷方式。
$index = 0
$links = foreach ($key in $starts.Keys) {
    $case = $cases | Where-Object key -eq $key
    if (-not $case) { throw "scan.json 缺少谱面 $key" }
    $chart = (Get-Item -LiteralPath (Join-Path $Library $case.path)).FullName
    foreach ($seconds in $starts[$key]) {
        $index++
        foreach ($label in $runs.Keys) {
            $hands = (Get-Item -LiteralPath (Join-Path $runs[$label] "$key\hands.json")).FullName
            [pscustomobject]@{
                Name = '{0:00}{1} - {2} - {3} - {4}s.lnk' -f $index, $label, $case.Title, $key, $seconds
                Arguments = '"{0}" --difficulty {1} --input "{2}" --preview-at {3} --preview-name "{4}"' -f $chart, $case.Difficulty, $hands, $seconds, $label
            }
        }
    }
}

$folder = New-Item -ItemType Directory -Path $Output -Force
$shell = New-Object -ComObject WScript.Shell
foreach ($link in $links) {
    $path = Join-Path $folder.FullName $link.Name
    $shortcut = $shell.CreateShortcut($path)
    $shortcut.TargetPath = $player.FullName
    $shortcut.WorkingDirectory = $player.DirectoryName
    $shortcut.Arguments = $link.Arguments
    $shortcut.Save()
    Write-Output $path
}
