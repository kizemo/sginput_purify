$ErrorActionPreference = 'Stop'
# 原生命令返回非 0 时只记录 $LASTEXITCODE，不要让 $ErrorActionPreference='Stop' 直接终止整份脚本。
if (Get-Variable PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) { $PSNativeCommandUseErrorActionPreference = $false }
# ---------------------------------------------------------------------------
# sginput_purify GUI 验收
#   A) 好样本：造自造夹具 -> 跑 GUI 无头自检（真实建窗口、真实点按钮、真实跑引擎）
#      -> 断言体检/计划/勾选口径/自检/日志/快照/清单/隔离区 -> 指纹比对回滚后零漂移
#   B) 坏样本：空目录 -> 必须判失败（证明判据有鉴别力，0 命中不等于生效）
#   破坏性动作只打自造夹具（work\gui-fixture），不碰真实搜狗。
# ---------------------------------------------------------------------------
$root = 'F:\soft\00selfmade\sginput_purify'
$fix  = Join-Path $root 'work\gui-fixture'
$exe  = Join-Path $root 'dist\sginput_purify.exe'
$rep  = Join-Path $fix 'reports'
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

Write-Host "=== A1. 造 GUI 夹具（与 CLI 夹具同一套布局）===" -ForegroundColor Cyan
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
  Set-Content -Path $p -Value ("gui fixture payload :: " + $rel) -Encoding utf8
}
Write-Host ("  夹具文件数: " + (Get-ChildItem $sg -Recurse -File).Count)

Write-Host "=== A2. 净化前指纹 ===" -ForegroundColor Cyan
$before = Fingerprint $sg

Write-Host "=== A3. GUI 无头自检（真实窗口 + 真实点按钮）===" -ForegroundColor Cyan
$out = & $exe guitest --root $sg --scope file --manifest "$fix\manifest.json" --report $rep
$rc = $LASTEXITCODE
$out | ForEach-Object { Write-Host ("  " + $_) }
Assert ($rc -eq 0) ("GUI 自检退出码为 0（实际 " + $rc + "）")
$all = ($out -join "`n")
Assert ($all.Contains('GUI_SELFTEST_ALL_OK')) "GUI 自检报告全部通过"
Assert ($all.Contains('[PASS]')) "存在通过项"
Assert (-not $all.Contains('[FAIL]')) "不存在失败项"

Write-Host "=== A4. 界面快照证据 ===" -ForegroundColor Cyan
$png = Get-ChildItem $rep -Filter 'gui-snapshot-*.png' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
Assert ($null -ne $png) "GUI 快照 PNG 已生成"
if ($null -ne $png) {
  Write-Host ("  快照: " + $png.FullName + "  大小=" + $png.Length + " B")
  Assert ($png.Length -gt 5000) ("快照文件非空（> 5000 B，实际 " + $png.Length + "）")
}

Write-Host "=== A5. 清单与隔离区 ===" -ForegroundColor Cyan
Assert (Test-Path "$fix\manifest.json") "GUI 净化生成了处置清单"
Assert (Test-Path (Join-Path $sg 'Components.purified')) "GUI 净化建立了隔离区"

Write-Host "=== B. 坏样本：空目录必须判失败 ===" -ForegroundColor Cyan
$empty = Join-Path $fix 'empty'
New-Item -ItemType Directory -Force -Path $empty | Out-Null
Set-Content -Path (Join-Path $empty 'nothing.txt') -Value 'not a sogou install' -Encoding utf8
$outBad = & $exe guitest --root $empty --scope file --manifest "$fix\manifest-bad.json" --report $rep
$rcBad = $LASTEXITCODE
$outBad | Select-Object -Last 5 | ForEach-Object { Write-Host ("  " + $_) }
Assert ($rcBad -ne 0) ("坏样本（空目录）必须判失败，退出码非 0（实际 " + $rcBad + "）")
Assert (($outBad -join "`n").Contains('[FAIL]')) "坏样本明确报出失败项"

Write-Host "=== C. 指纹比对：GUI 净化并回滚后应与初始一致 ===" -ForegroundColor Cyan
$after = Fingerprint $sg
$b = $before | Where-Object { $_ -notmatch 'Components\.purified' }
$a = $after  | Where-Object { $_ -notmatch 'Components\.purified' }
$diff = Compare-Object $b $a
if ($diff) {
  Write-Host ($diff | Format-Table -AutoSize | Out-String) -ForegroundColor Red
  Assert $false "回滚后夹具与初始完全一致"
} else {
  Assert $true "回滚后夹具与初始完全一致（逐文件 SHA256 比对）"
}

if ($fail -eq 0) { Write-Host "GUI 验收全部通过" -ForegroundColor Green; exit 0 }
else { Write-Host ("GUI 验收失败项: " + $fail) -ForegroundColor Red; exit 1 }
