$ErrorActionPreference = 'SilentlyContinue'
$out = @()
function W($s) { $script:out += $s }

W("=== INVENTORY $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ===")
W("Admin: " + ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator))
W("OS: " + (Get-CimInstance Win32_OperatingSystem).Caption + " " + [System.Environment]::OSVersion.Version)
W("")

# ---- toolchain ----
W("--- TOOLCHAIN ---")
foreach ($c in 'csc.exe','dotnet.exe','msbuild.exe','ilasm.exe') {
  $f = (Get-Command $c -ErrorAction SilentlyContinue).Source
  W("$c => " + ($f ?? '<not on PATH>'))
}
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
W("Framework64 csc exists: " + (Test-Path $fw))
$net48 = Get-ChildItem 'C:\Windows\Microsoft.NET\Framework64\' -Directory -ErrorAction SilentlyContinue | Select-Object -Expand Name
W("Framework64 dirs: " + ($net48 -join ', '))
W("")

# ---- sogou install tree ----
$roots = @('D:\Program Files (x86)\SogouInput','C:\Program Files (x86)\SogouInput','C:\Program Files\SogouInput')
foreach ($r in $roots) {
  if (Test-Path $r) {
    W("--- INSTALL ROOT: $r ---")
    Get-ChildItem $r -Directory | ForEach-Object {
      $sz = (Get-ChildItem $_.FullName -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
      W(("  DIR  {0,-28} {1,12:N0} B" -f $_.Name, [int64]($sz ?? 0)))
    }
    Get-ChildItem $r -File | ForEach-Object { W(("  FILE {0,-28} {1,12:N0} B" -f $_.Name, $_.Length)) }
    W("")
    $comp = Join-Path $r 'Components'
    if (Test-Path $comp) {
      W("--- COMPONENTS TREE ($comp) ---")
      Get-ChildItem $comp -Directory | ForEach-Object {
        $cdir = $_
        $files = Get-ChildItem $cdir.FullName -Recurse -File -ErrorAction SilentlyContinue
        $sz = ($files | Measure-Object Length -Sum).Sum
        W(("COMP {0,-24} files={1,-5} {2,12:N0} B  attr={3}" -f $cdir.Name, $files.Count, [int64]($sz ?? 0), $cdir.Attributes))
        Get-ChildItem $cdir.FullName -Directory -ErrorAction SilentlyContinue | ForEach-Object {
          $vf = Get-ChildItem $_.FullName -Recurse -File -ErrorAction SilentlyContinue
          $vs = ($vf | Measure-Object Length -Sum).Sum
          W(("   VER {0,-24} files={1,-5} {2,12:N0} B  attr={3}" -f $_.Name, $vf.Count, [int64]($vs ?? 0), $_.Attributes))
          $vf | Select-Object -First 40 | ForEach-Object { W(("      {0,-40} {1,10:N0} B  {2}" -f $_.Name, $_.Length, $_.Attributes)) }
        }
        # executables directly under component (any depth, exe only)
        $exes = $files | Where-Object { $_.Extension -match '\.(exe|dll|sys|bat|cmd|ps1|vbs|js)$' }
        if ($exes) {
          W("   -- binaries --")
          $exes | ForEach-Object { W(("      {0,-52} {1,10:N0} B" -f $_.FullName.Substring($comp.Length+1), $_.Length)) }
        }
      }
      W("")
    }
  } else {
    W("--- NOT FOUND: $r ---")
  }
}

# ---- processes ----
W("--- RUNNING PROCESSES (sogou/sg/picface/ocr) ---")
Get-CimInstance Win32_Process | Where-Object {
  $n = $_.Name; $p = $_.ExecutablePath
  ($n -match '(?i)sogou|sgim|picface|ocr|ime') -or ($p -and $p -match '(?i)SogouInput')
} | ForEach-Object {
  W(("  PID {0,-6} {1,-28} {2}" -f $_.ProcessId, $_.Name, $_.ExecutablePath))
}
W("")

# ---- services ----
W("--- SERVICES ---")
Get-CimInstance Win32_Service | Where-Object { $_.Name -match '(?i)sogou|sg|ime' -or $_.PathName -match '(?i)Sogou' } | ForEach-Object {
  W(("  {0,-34} state={1,-9} start={2,-9} {3}" -f $_.Name, $_.State, $_.StartMode, $_.PathName))
}
W("")

# ---- scheduled tasks ----
W("--- SCHEDULED TASKS ---")
Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object {
  $_.TaskName -match '(?i)sogou|sg' -or ($_.Actions.Execute -join '') -match '(?i)sogou'
} | ForEach-Object {
  W(("  {0,-40} state={1,-8} {2}" -f $_.TaskPath + $_.TaskName, $_.State, ($_.Actions | ForEach-Object { $_.Execute }) -join ';'))
}
W("")

# ---- run keys ----
W("--- RUN KEYS ---")
foreach ($k in 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run','HKLM:\Software\Microsoft\Windows\CurrentVersion\Run','HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run') {
  if (Test-Path $k) {
    $props = Get-ItemProperty $k
    $props.PSObject.Properties | Where-Object { $_.Name -notmatch '^PS' } | ForEach-Object { W(("  {0,-44} {1}" -f $_.Name, $_.Value)) }
  }
}
W("")

# ---- startup folders ----
W("--- STARTUP FOLDERS ---")
foreach ($d in "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup","$env:ProgramData\Microsoft\Windows\Start Menu\Programs\Startup") {
  Get-ChildItem $d -ErrorAction SilentlyContinue | ForEach-Object { W(("  {0,-44} {1}" -f $_.FullName, $_.Length)) }
}
W("")

# ---- uninstall registry ----
W("--- UNINSTALL ENTRIES ---")
foreach ($k in 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*','HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*','HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*') {
  Get-ItemProperty $k -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match '(?i)sogou|搜狗|sgim' } | ForEach-Object {
    W(("  {0,-34} ver={1,-12} loc={2}" -f $_.DisplayName, $_.DisplayVersion, $_.InstallLocation))
  }
}
W("")

# ---- Sogou registry trees ----
W("--- REGISTRY SOGOU KEYS ---")
foreach ($k in 'HKCU:\SOFTWARE\Sogou','HKLM:\SOFTWARE\WOW6432Node\Sogou','HKLM:\SOFTWARE\Sogou','HKCU:\SOFTWARE\SogouInput') {
  if (Test-Path $k) {
    W("KEY $k")
    Get-ChildItem $k -Recurse -ErrorAction SilentlyContinue | Select-Object -First 60 | ForEach-Object { W("   " + $_.Name) }
  }
}
W("")

# --- workspace ---
W("--- WORKSPACE ---")
Get-ChildItem 'F:\soft\00selfmade\sginput_purify' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 80 | ForEach-Object {
  W(("  {0,-10} {1}" -f $(if ($_.PSIsContainer) {'DIR'} else {'FILE'}), $_.FullName))
}

$out -join "`r`n" | Out-File -FilePath 'F:\soft\00selfmade\sginput_purify\reports\inventory.txt' -Encoding utf8
Write-Host "written reports\inventory.txt"
