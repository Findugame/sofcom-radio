# Temporary: looks at the published 0.8.2, nothing is built here
param([string]$VersionPrefix)
$ErrorActionPreference = "Continue"; $o = @()
$inst = "$env:TEMP\SOFCOM-0.8.2.exe"
Invoke-WebRequest "https://github.com/Findugame/sofcom-radio/releases/download/radio-v0.8.2/SOFCOM-Radio-Installation.exe" -OutFile $inst
$o += "sha256 " + (Get-FileHash $inst).Hash
$app = "$env:LOCALAPPDATA\Programs\SOFCOM Radio"
Clear-DnsClientCache
$p = Start-Process $inst "/VERYSILENT /SUPPRESSMSGBOXES" -PassThru; $p.WaitForExit(120000) | Out-Null
$o += "DNS pendant l installation: " + ((Get-DnsClientCache | ForEach-Object { $_.Entry }) | Sort-Object -Unique) -join " "
$o += Get-ChildItem $app -File | ForEach-Object { $s = Get-AuthenticodeSignature $_.FullName; $_.Name + " | " + $_.Length + " | " + (Get-FileHash $_.FullName).Hash + " | " + $s.Status + " " + $s.SignerCertificate.Subject }
$o += "--- adresses dans les fichiers installes"
foreach ($f in Get-ChildItem $app -File | Where-Object Extension -in ".exe", ".dll") {
  $b = [IO.File]::ReadAllBytes($f.FullName)
  $t = [Text.Encoding]::Latin1.GetString($b)
  $u = [regex]::Matches($t, '(?:h\x00t\x00t\x00p\x00s?\x00?:\x00/\x00/\x00(?:[\x21-\x7e]\x00){3,120})|(?:https?://[\x21-\x7e]{3,120})') | ForEach-Object { ($_.Value -replace "\x00", "") -replace '^(https?://[^/"<>'')]+).*', '$1' } | Sort-Object -Unique
  $r = [regex]::Matches(($t -replace "\x00", ""), '(?i)[a-z0-9-]{3,}\.(?:ru|su|by)(?=[/:"\s])') | ForEach-Object { $_.Value } | Sort-Object -Unique
  $o += $f.Name + " LIENS " + ($u -join " "); $o += $f.Name + " RUSSE " + ($r -join " ")
}
$o += "--- antivirus Windows"
Set-MpPreference -DisableRealtimeMonitoring $false -ErrorAction SilentlyContinue
$mp = Get-ChildItem "C:\ProgramData\Microsoft\Windows Defender\Platform\*\MpCmdRun.exe", "C:\Program Files\Windows Defender\MpCmdRun.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
if ($mp) { & $mp.FullName -SignatureUpdate | Select-Object -Last 2 | ForEach-Object { $o += $_ }
  foreach ($x in $inst, $app) { $o += "analyse $x"; $o += (& $mp.FullName -Scan -ScanType 3 -File $x -DisableRemediation) -join " / "; $o += "code " + $LastExitCode } } else { $o += "absent" }
$o += "--- radio ouverte 4 minutes"
Clear-DnsClientCache; $vu = @{}; $p = Start-Process "$app\SOFCOM Radio.exe" -PassThru; $fin = (Get-Date).AddMinutes(4)
while ((Get-Date) -lt $fin) {
  $ids = @($p.Id) + @((Get-CimInstance Win32_Process -Filter "ParentProcessId=$($p.Id)").ProcessId | Where-Object { $_ })
  foreach ($i in $ids) {
    Get-NetTCPConnection -OwningProcess $i -ErrorAction SilentlyContinue | ForEach-Object { if ($_.State -eq "Listen") { $vu["TCP ouvert " + $_.LocalPort] = 1 } elseif ($_.RemotePort) { $vu["TCP vers " + $_.RemoteAddress + ":" + $_.RemotePort] = 1 } }
    Get-NetUDPEndpoint -OwningProcess $i -ErrorAction SilentlyContinue | ForEach-Object { $vu["UDP ouvert " + $_.LocalAddress + ":" + $_.LocalPort] = 1 } }
  Get-DnsClientCache | ForEach-Object { $vu["DNS (tout le PC) " + $_.Entry + " = " + $_.Data] = 1 }
  Start-Sleep -Milliseconds 300 }
$o += "toujours ouverte: " + (-not $p.HasExited); $o += $vu.Keys | Sort-Object
$o += "--- serveur de l unite"; $ip = (Resolve-DnsName srs.gardiensdulys.com -Type A -ErrorAction SilentlyContinue).IPAddress | Select-Object -First 1
$o += "nom inverse: " + (Resolve-DnsName $ip -ErrorAction SilentlyContinue).NameHost
Write-Host "RESULTATS_DEBUT"; $o | ForEach-Object { Write-Host $_ }; Write-Host "RESULTATS_FIN"
mkdir install-build -Force | Out-Null; $o | Set-Content install-build/analyse.txt
exit 0
