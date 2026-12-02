$ErrorActionPreference = 'SilentlyContinue'
$report = @()
function W($s) { $script:report += $s }

$files = @(
 'D:\Program Files (x86)\SogouInput\Components\biz_center\1.0.0.3450\biz_helper.exe',
 'D:\Program Files (x86)\SogouInput\Components\biz_center\1.0.0.3450\biz_bundle.dll',
 'D:\Program Files (x86)\SogouInput\Components\biz_center\1.0.0.3450\biz_notify.exe',
 'D:\Program Files (x86)\SogouInput\Components\biz_center\1.0.0.3450\biz_render.exe',
 'D:\Program Files (x86)\SogouInput\Components\biz_center\1.0.0.3450\ginkgo.exe',
 'D:\Program Files (x86)\SogouInput\Components\biz_center\1.0.0.3450\biz_shellext64.dll',
 'D:\Program Files (x86)\SogouInput\SogouExe\SogouSvc.exe',
 'D:\Program Files (x86)\SogouInput\16.10.0.6125\SGTool.exe',
 'D:\Program Files (x86)\SogouInput\16.10.0.6125\SogouCloud.exe',
 'C:\WINDOWS\SysWOW64\IME\SogouPY\SogouImeBroker.exe'
)

$pats = [ordered]@{
  'REG'   = '(?i)(Software|SOFTWARE)\\+Sogou[A-Za-z0-9_\\]{0,60}'
  'URL'   = '(?i)https?://[A-Za-z0-9._\-/]{4,90}'
  'COMP'  = '(?i)\b(biz_pdf|biz_center|biz_bundle|biz_notify|biz_render|biz_helper|biz_aurfx|game_center|systembeautify|isgpet|PicFace|IChat|SogouFlash|SGRender|HandInput|sa_pandora)\b'
  'PROC'  = '(?i)\b(SogouSvc|SogouUpdate|SogouCloud|SGTool|SogouImeBroker|SogouShow|SGDownload|SogouPlayLauncher|SOGOUSmartAssistant|isgpet|systembeautify|SGPicFaceTool|handinput|biz_notify|biz_helper|biz_render|pdfsdk|kdumprep)\b'
  'WORD'  = '(?i)\b(bundle|component|repair|recover|download|update|upgrade|promotion|advert|install|uninstall|reinstall|restore|integrity|checksum|signature|manifest|hotfix)\w{0,14}'
}

foreach ($f in $files) {
  if (-not (Test-Path $f)) { W("MISSING $f"); continue }
  $bytes = [IO.File]::ReadAllBytes($f)
  $ascii = [Text.Encoding]::ASCII.GetString($bytes)
  $uni   = [Text.Encoding]::Unicode.GetString($bytes)
  W("")
  W("################ $([IO.Path]::GetFileName($f))  ($($bytes.Length) B) ################")
  foreach ($k in $pats.Keys) {
    $hits = New-Object System.Collections.Generic.HashSet[string]
    foreach ($src in @($ascii, $uni)) {
      foreach ($m in [regex]::Matches($src, $pats[$k])) {
        $v = $m.Value.Trim()
        if ($v.Length -ge 4) { [void]$hits.Add($v) }
      }
    }
    $arr = @($hits) | Sort-Object
    W("--- $k : $($arr.Count) ---")
    if ($arr.Count -gt 0) { W(($arr -join "`r`n")) }
  }
}

$report -join "`r`n" | Out-File 'F:\soft\00selfmade\sginput_purify\reports\strings.txt' -Encoding utf8
Write-Host "written reports\strings.txt ($($report.Count) lines)"
