$ErrorActionPreference = 'Stop'
# 原生命令返回非 0 时只记录 $LASTEXITCODE，不要让 $ErrorActionPreference='Stop' 直接终止整份脚本，
# 否则 exe 启动失败或返回非 0 会让验收静默中断，屏幕上什么都看不到。
if (Get-Variable PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) { $PSNativeCommandUseErrorActionPreference = $false }
# ---------------------------------------------------------------------------
# sginput_purify 夹具验收：破坏性动作只打自造夹具，不碰真实搜狗
# 流程：造夹具 -> 指纹 -> purify(仅文件隔离) -> 断言 -> restore -> 指纹比对
# ---------------------------------------------------------------------------
$root = 'F:\soft\00selfmade\sginput_purify'
$fix  = Join-Path $root 'work\fixture'
$exe  = Join-Path $root 'dist\sginput_purify.exe'
$fail = 0
function Assert($cond, $msg) {
  if ($cond) { Write-Host ("  [PASS] " + $msg) -ForegroundColor Green }
  else { Write-Host ("  [FAIL] " + $msg) -ForegroundColor Red; $script:fail++ }
}
function Fingerprint($base) {
  Get-ChildItem $base -Recurse -File | Sort-Object FullName | ForEach-Object {
    "{0}|{1}" -f $_.FullName.Substring($base.Length), (Get-FileHash $_.FullName -Algorithm SHA256).Hash
  }
}

Write-Host "=== 1. 造夹具 ===" -ForegroundColor Cyan
if (Test-Path $fix) { Remove-Item $fix -Recurse -Force }
$sg = Join-Path $fix 'SogouInput'
$layout = @(
  'Components\biz_pdf\1.0.0.3451\biz_pdf.dll',
  'Components\biz_pdf\1.0.0.3451\certificate',
  'Components\biz_center\1.0.0.3450\biz_helper.exe',
  'Components\biz_center\1.0.0.3450\biz_shellext64.dll',
  'Components\game_center\1.0.0.3452\SogouPlayLauncher.exe',
  'Components\systembeautify\1.0.2.3455\systembeautify.exe',
  'Components\isgpet\1.0.2.3454\isgpet.exe',
  'Components\IChat\1.0.2.3453\SOGOUSmartAssistant.exe',
  'Components\PicFace\1.1.0.3184\PicFace64.dll',
  'Components\SogouFlash\2.3.0.2553\SogouFlash.exe',
  'Components\HandInput\1.1.0.3449\HandInput.dll',
  'Components\SGRender\1.1.0.2778\libcef.dll',
  'Components\SogouComMgr.exe',
  'Components\Data\dict.dat',
  'Components\Theme\theme.dat',
  'Components\AppBox\sa_pandora_icon\gc.home.ico',
  '16.10.0.6125\SGTool.exe',
  '16.10.0.6125\SogouCloud.exe',
  '16.10.0.6125\SogouExe.exe'
)
foreach ($rel in $layout) {
  $p = Join-Path $sg $rel
  New-Item -ItemType Directory -Force -Path (Split-Path $p) | Out-Null
  Set-Content -Path $p -Value ("fixture payload :: " + $rel) -Encoding utf8
}
Write-Host ("  夹具文件数: " + (Get-ChildItem $sg -Recurse -File).Count)

Write-Host "=== 2. 净化前指纹 ===" -ForegroundColor Cyan
$before = Fingerprint $sg
$before | Out-File "$fix\before.txt" -Encoding utf8

Write-Host "=== 3. 执行 purify（--scope file，只隔离文件） ===" -ForegroundColor Cyan
& $exe purify --root $sg --scope file --yes --manifest "$fix\manifest.json" --report "$fix\reports" | Out-Null
$rc = $LASTEXITCODE
Write-Host ("  退出码: " + $rc)
Assert ($rc -eq 0) "purify 退出码为 0"

Write-Host "=== 4. 断言：应被隔离的已移走 ===" -ForegroundColor Cyan
$gone = @('Components\biz_pdf','Components\biz_center','Components\game_center','Components\systembeautify',
          'Components\isgpet','Components\IChat','Components\PicFace','Components\SogouFlash',
          'Components\SogouComMgr.exe',
          '16.10.0.6125\SGTool.exe','16.10.0.6125\SogouCloud.exe')
foreach ($rel in $gone) {
  $p = Join-Path $sg $rel
  Assert (-not (Test-Path $p)) "已隔离: $rel"
}
Write-Host "=== 5. 断言：核心应保留 ===" -ForegroundColor Cyan
$keep = @('Components\HandInput','Components\SGRender','Components\Data','Components\Theme','Components\AppBox','16.10.0.6125\SogouExe.exe')
foreach ($rel in $keep) {
  $p = Join-Path $sg $rel
  Assert (Test-Path $p) "保留完好: $rel"
}
Write-Host "=== 6. 断言：隔离区与清单存在 ===" -ForegroundColor Cyan
Assert (Test-Path (Join-Path $sg 'Components.purified\biz_pdf')) "隔离区存在 biz_pdf"
Assert (Test-Path "$fix\manifest.json") "清单文件已生成"
try {
  $m = Get-Content "$fix\manifest.json" -Raw -Encoding utf8 | ConvertFrom-Json
  Assert ($m.actions.Count -ge 10) ("清单记录条数 >= 10 (实际 " + $m.actions.Count + ")")
  Assert ($m.quarantineRoot -like '*Components.purified*') "清单记录了隔离区路径"
} catch { Assert $false "清单可解析: $_" }

Write-Host "=== 7. 回滚 restore ===" -ForegroundColor Cyan
& $exe restore --manifest "$fix\manifest.json" --yes | Out-Null
$rc2 = $LASTEXITCODE
Write-Host ("  退出码: " + $rc2)
Assert ($rc2 -eq 0) "restore 退出码为 0"

Write-Host "=== 8. 回滚后指纹比对（逐文件 SHA256） ===" -ForegroundColor Cyan
$after = Fingerprint $sg
$beforeClean = $before | Where-Object { $_ -notmatch 'Components\.purified' }
$afterClean  = $after  | Where-Object { $_ -notmatch 'Components\.purified' }
$diff = Compare-Object $beforeClean $afterClean
if ($diff) {
  Write-Host ($diff | Format-Table -AutoSize | Out-String) -ForegroundColor Red
  Assert $false "回滚后文件集合与内容与净化前完全一致"
} else {
  Assert $true "回滚后文件集合与内容与净化前完全一致（SHA256 逐文件比对）"
}

Write-Host "=== 9. 勾选式过滤验收（--except 按编号排除两项） ===" -ForegroundColor Cyan
$before2 = Fingerprint $sg
$planOut = & $exe plan --root $sg --scope file
Assert ($LASTEXITCODE -eq 0) "plan 退出码为 0"
$noPdf = $null
$noTool = $null
$planLines = 0
foreach ($ln in $planOut) {
  if ($ln -match '^\s*(\d+)\.\s+\[([A-Za-z]+)\s*\]\s*(.*)$') {
    $planLines++
    $n  = [int]$Matches[1]
    $d  = $Matches[3]
    if ($d -like '*biz_pdf*'   -and $null -eq $noPdf)  { $noPdf = $n }
    if ($d -like '*SGTool*'    -and $null -eq $noTool) { $noTool = $n }
  }
}
Assert ($planLines -ge 8) ("plan 输出可解析的项目行 >= 8 (实际 " + $planLines + ")")
Assert ($null -ne $noPdf)  ("在 plan 输出里找到 biz_pdf 的编号: " + $noPdf)
Assert ($null -ne $noTool) ("在 plan 输出里找到 SGTool 的编号: " + $noTool)
if ($null -ne $noPdf -and $null -ne $noTool) {
  $exceptSpec = "$noPdf,$noTool"
  Write-Host ("  使用 --except " + $exceptSpec) -ForegroundColor DarkGray
  & $exe purify --root $sg --scope file --except $exceptSpec --yes --manifest "$fix\manifest2.json" --report "$fix\reports" | Out-Null
  Assert ($LASTEXITCODE -eq 0) "带 --except 的 purify 退出码为 0"
  Assert (Test-Path (Join-Path $sg 'Components\biz_pdf'))      "被排除的项仍在原位: Components\biz_pdf"
  Assert (Test-Path (Join-Path $sg '16.10.0.6125\SGTool.exe')) "被排除的项仍在原位: 16.10.0.6125\SGTool.exe"
  foreach ($rel in @('Components\biz_center','Components\game_center','Components\IChat','Components\PicFace','Components\SogouFlash')) {
    Assert (-not (Test-Path (Join-Path $sg $rel))) ("未排除的项已隔离: " + $rel)
  }
  try {
    $m2 = Get-Content "$fix\manifest2.json" -Raw -Encoding utf8 | ConvertFrom-Json
    Assert ($m2.actions.Count -ge 5) ("第二份清单记录条数 >= 5 (实际 " + $m2.actions.Count + ")")
    $hasPdf = $false
    foreach ($a in $m2.actions) { if ($a.src -like '*biz_pdf*') { $hasPdf = $true } }
    Assert (-not $hasPdf) "第二份清单里不含被排除的 biz_pdf"
  } catch { Assert $false "第二份清单可解析: $_" }

  Write-Host "=== 10. 回滚第二份清单并做全量指纹比对 ===" -ForegroundColor Cyan
  & $exe restore --manifest "$fix\manifest2.json" --yes | Out-Null
  Assert ($LASTEXITCODE -eq 0) "第二份清单 restore 退出码为 0"
  $after2 = Fingerprint $sg
  $b2 = $before2 | Where-Object { $_ -notmatch 'Components\.purified' }
  $a2 = $after2  | Where-Object { $_ -notmatch 'Components\.purified' }
  $diff2 = Compare-Object $b2 $a2
  if ($diff2) {
    Write-Host ($diff2 | Format-Table -AutoSize | Out-String) -ForegroundColor Red
    Assert $false "二次回滚后文件集合与内容与过滤前完全一致"
  } else {
    Assert $true "二次回滚后文件集合与内容与过滤前完全一致（SHA256 逐文件比对）"
  }
} else {
  Assert $false "无法从 plan 输出解析编号，后续过滤验收跳过"
}

Write-Host "=== 11. 勾选界面：逻辑自测 + 交互链路验收 ===" -ForegroundColor Cyan
$stOut = & $exe selftest
$stOut | ForEach-Object { Write-Host ("  " + $_) }
Assert ($LASTEXITCODE -eq 0) "selftest 退出码为 0"
Assert (($stOut -join "`n") -like '*SELFTEST_ALL_OK*') "勾选逻辑自测全部通过"

Write-Host "  --- 坏样本：非交互终端且未给编号，必须拒绝执行 ---" -ForegroundColor DarkGray
$before3 = Fingerprint $sg
$out3 = cmd /c "$exe purify --root $sg --scope file --manifest $fix\manifest3.json --report $fix\reports < NUL"
Write-Host ("  输出: " + (($out3 | Select-Object -Last 2) -join ' | '))
Assert (($out3 -join "`n") -like '*交互式终端*') "非交互终端时明确提示改用 --only/--except"
Assert (($out3 -join "`n") -like '*--only*') "非交互终端时给出了 --only/--except 的替代方案"
Assert (-not (Test-Path "$fix\manifest3.json")) "非交互且未指定编号时没有生成清单（未执行）"
$after3 = Fingerprint $sg
Assert ($before3.Count -eq $after3.Count) "非交互取消后零改动（文件数一致）"
Assert (-not (Test-Path (Join-Path $sg 'Components.purified\IChat'))) "非交互取消后没有隔离任何组件"

Write-Host "  --- 好样本：注入按键脚本，走完整交互链路 ---" -ForegroundColor DarkGray
$planOut2 = & $exe plan --root $sg --scope file
$rows = @()
foreach ($ln in $planOut2) {
  if ($ln -match '^\s*(\d+)\.\s+\[([A-Za-z]+)\s*\]\s*(.*)$') {
    $rows += [pscustomobject]@{ No = [int]$Matches[1]; Kind = $Matches[2]; Detail = $Matches[3] }
  }
}
Assert ($rows.Count -ge 8) ("plan 可解析项目行 >= 8 (实际 " + $rows.Count + ")")
$excluded = @()
foreach ($no in @(1,2)) {
  $row = $rows | Where-Object { $_.No -eq $no }
  if ($null -ne $row -and $row.Kind -eq 'quarantineDir' -and $row.Detail -match '\(([^)]+)\)') {
    $excluded += (Join-Path $sg ("Components\" + $Matches[1]))
  }
}
Assert ($excluded.Count -eq 2) ("从 plan 输出解析出被取消勾选的两个组件路径: " + ($excluded -join ' , '))
$env:SGINPUT_PURIFY_KEYS = 'space down space y y'
$out4 = cmd /c "$exe purify --root $sg --scope file --manifest $fix\manifest4.json --report $fix\reports 2>&1"
$rc4 = $LASTEXITCODE
$env:SGINPUT_PURIFY_KEYS = $null
if ($rc4 -ne 0) { Write-Host "  [按键脚本用例失败，exe 真实输出如下]" -ForegroundColor Red; Write-Host ($out4 | Out-String) }
Assert ($rc4 -eq 0) "按键脚本驱动的 purify 退出码为 0"
foreach ($p in $excluded) {
  Assert (Test-Path $p) ("未勾选的项仍在原位: " + $p.Replace($sg, ''))
}
foreach ($rel in @('Components\IChat','Components\PicFace','Components\SogouFlash','Components\SogouComMgr.exe','16.10.0.6125\SGTool.exe')) {
  Assert (-not (Test-Path (Join-Path $sg $rel))) ("勾选后已隔离: " + $rel)
}
try {
  $m4 = Get-Content "$fix\manifest4.json" -Raw -Encoding utf8 | ConvertFrom-Json
  $hasBiz = $false
  foreach ($a in $m4.actions) { if ($a.src -like '*biz_center*' -or $a.src -like '*biz_pdf*') { $hasBiz = $true } }
  Assert (-not $hasBiz) "清单里不含被取消勾选的 biz_center / biz_pdf"
} catch { Assert $false "第四份清单可解析: $_" }

Write-Host "=== 12. 回滚勾选净化并做全量指纹比对 ===" -ForegroundColor Cyan
& $exe restore --manifest "$fix\manifest4.json" --yes | Out-Null
Assert ($LASTEXITCODE -eq 0) "勾选净化回滚退出码为 0"
$after4 = Fingerprint $sg
$b4 = $before3 | Where-Object { $_ -notmatch 'Components\.purified' }
$a4 = $after4 | Where-Object { $_ -notmatch 'Components\.purified' }
$diff4 = Compare-Object $b4 $a4
if ($diff4) {
  Write-Host ($diff4 | Format-Table -AutoSize | Out-String) -ForegroundColor Red
  Assert $false "勾选净化回滚后文件集合与内容完全一致"
} else {
  Assert $true "勾选净化回滚后文件集合与内容完全一致（SHA256 逐文件比对）"
}

Write-Host ""
Write-Host "=== 13. 默认台账路径（机器级唯一台账）验收 ===" -ForegroundColor Cyan
$machineLedger = Join-Path $env:ProgramData 'SogouInputPurify\purify-manifest.json'
$localLedger   = Join-Path (Split-Path $exe -Parent) 'purify-manifest.json'
$machineBefore = if (Test-Path $machineLedger) { (Get-FileHash $machineLedger -Algorithm SHA256).Hash } else { 'ABSENT' }
Assert (-not (Test-Path $localLedger)) "exe 同目录不存在分裂台账（旧的默认路径产物已清理）"
& $exe verify --root $sg --report "$fix\reports" | Out-Null
$machineAfter = if (Test-Path $machineLedger) { (Get-FileHash $machineLedger -Algorithm SHA256).Hash } else { 'ABSENT' }
Assert ($machineBefore -eq $machineAfter) "只读 verify 未改动机器级台账"
Assert (-not (Test-Path $localLedger)) "未指定 --manifest 时不会在 exe 同目录生成分裂台账"
Assert ($machineBefore -ne 'ABSENT') "机器级台账存在（权威台账唯一）"

if ($fail -eq 0) { Write-Host "夹具验收全部通过" -ForegroundColor Green; exit 0 }
else { Write-Host ("夹具验收失败项: " + $fail) -ForegroundColor Red; exit 1 }
