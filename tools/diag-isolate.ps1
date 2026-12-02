$ErrorActionPreference = 'Continue'
$root = 'D:\Program Files (x86)\SogouInput\Components'
$rep  = 'F:\soft\00selfmade\sginput_purify\reports'
$lines = @()

$lines += '==== A. 目录属性 / ACL / 类型 ===='
foreach ($d in @('biz_center','game_center','biz_pdf','IChat','isgpet','PicFace','SogouFlash','systembeautify')) {
    $p = Join-Path $root $d
    if (-not (Test-Path -LiteralPath $p)) { $lines += "$d : NOT-PATH"; continue }
    $i = Get-Item -LiteralPath $p -Force
    $type = 'dir'
    if ($i.LinkType) { $type = "link->$($i.LinkType):$($i.Target)" }
    $acl = Get-Acl -LiteralPath $p
    $deny = @($acl.Access | Where-Object { $_.AccessControlType -eq 'Deny' } | ForEach-Object { "$($_.IdentityReference)|$($_.FileSystemRights)" }) -join ';'
    if (-not $deny) { $deny = '(none)' }
    $lines += "$d : type=$type attrs=$($i.Attributes) owner=$($acl.Owner) deny=$deny"
}

$lines += ''
$lines += '==== B. 目录内文件的 ACL deny 项（每个目录抽样 3 个） ===='
foreach ($d in @('biz_center','game_center','biz_pdf')) {
    $p = Join-Path $root $d
    if (-not (Test-Path -LiteralPath $p)) { continue }
    $files = @(Get-ChildItem -LiteralPath $p -Recurse -Force -File -ErrorAction SilentlyContinue | Select-Object -First 3)
    foreach ($f in $files) {
        $fa = Get-Acl -LiteralPath $f.FullName
        $deny = @($fa.Access | Where-Object { $_.AccessControlType -eq 'Deny' } | ForEach-Object { "$($_.IdentityReference)|$($_.FileSystemRights)" }) -join ';'
        if (-not $deny) { $deny = '(none)' }
        $lines += "  $($f.FullName.Substring($root.Length+1)) : attrs=$($f.Attributes) deny=$deny"
    }
}

$lines += ''
$lines += '==== C. 正在运行的、路径位于 SogouInput 下的进程 ===='
Get-Process -ErrorAction SilentlyContinue | ForEach-Object {
    try {
        if ($_.Path -like 'D:\Program Files (x86)\SogouInput\*') {
            $lines += "  $($_.ProcessName) PID=$($_.Id) => $($_.Path)"
        }
    } catch { }
}

$lines += ''
$lines += '==== D. explorer.exe 已加载的 Sogou 模块 ===='
try {
    $ex = Get-Process explorer -ErrorAction Stop
    $mods = @($ex.Modules | Where-Object { $_.FileName -like '*Sogou*' })
    if ($mods.Count -eq 0) { $lines += '  (none)' }
    foreach ($m in $mods) { $lines += "  $($m.FileName)" }
} catch { $lines += "  ERR: $($_.Exception.Message)" }

$lines += ''
$lines += '==== E. biz_center / game_center 是否被任何进程占用（改名试探） ===='
foreach ($d in @('biz_center','game_center')) {
    $p = Join-Path $root $d
    if (-not (Test-Path -LiteralPath $p)) { $lines += "  $d : already gone"; continue }
    $probe = "$p.__probe__"
    try {
        [System.IO.Directory]::Move($p, $probe)
        [System.IO.Directory]::Move($probe, $p)
        $lines += "  $d : RENAME OK (not locked)"
    } catch {
        $lines += "  $d : RENAME FAIL -> $($_.Exception.GetType().Name) / $($_.Exception.Message)"
        if ($_.Exception.InnerException) { $lines += "     inner: $($_.Exception.InnerException.Message)" }
    }
}

$lines += ''
$lines += '==== F. 清单中 biz_center / game_center 相关条目 ===='
$mf = 'F:\soft\00selfmade\sginput_purify\dist\purify-manifest.json'
if (Test-Path -LiteralPath $mf) {
    $raw = Get-Content -LiteralPath $mf -Raw
    $lines += "  manifest bytes = $((Get-Item -LiteralPath $mf).Length)"
    $lines += "  top-level keys: " + ((($raw | ConvertFrom-Json).PSObject.Properties.Name) -join ', ')
    $raw | Out-File -FilePath "$rep\manifest-dump.json" -Encoding utf8
    $lines += "  full copy -> $rep\manifest-dump.json"
    foreach ($kw in @('biz_center','game_center')) {
        $hits = ($raw -split "`n") | Where-Object { $_ -match $kw }
        $lines += "  [$kw] $($hits.Count) hit(s)"
        foreach ($h in $hits) { $lines += "    $($h.Trim())" }
    }
} else {
    $lines += '  manifest MISSING'
}

$lines | Out-File -FilePath "$rep\diag-isolate.txt" -Encoding utf8
$lines | Write-Output
