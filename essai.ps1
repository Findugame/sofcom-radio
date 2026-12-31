$o = @()
$srs = "C:\Program Files\DCS-SimpleRadio-Standalone\Client"; mkdir $srs -Force | Out-Null
"Vieux,192.0.2.1,False,`nLYS,radio.exemple,True,essai" | Set-Content "$srs\FavouriteServers.csv"
"[Client Settings]`nVersion=1`nSettingsProfiles={default}`nLastSeenName=Kestrel`nIncomingAudioAGC=false`n[Position Settings]`nClientX=50`nClientY=50" | Set-Content "$srs\global.cfg"
"[Client Settings]`nPTTReleaseDelay=0`n[Switch1]`nname=Clavier`nbutton=75`nvalue=1`nguid=6f1d2b61-d5a0-11cf-bfc7-444553540000`n[Ptt]`nname=Keyboard`nbutton=73`nvalue=1`nguid=6f1d2b61-d5a0-11cf-bfc7-444553540000" | Set-Content "$srs\default.cfg"
$r = Get-Content ".\sofcom-build\awacs-radios.json" -Raw | ConvertFrom-Json; $r[1].name = "SUNRAY"; $r[1].freq = 242400000; $r | ConvertTo-Json | Set-Content "$srs\awacs-radios.json"
$lnk = "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\DCS-SRS Client.lnk"; "x" | Set-Content $lnk; "x" | Set-Content "$srs\SR-ClientRadio.exe"
$avant = (Get-ChildItem $srs | Get-FileHash).Hash -join ""
$inst = (Resolve-Path ".\install-build\SOFCOM-Radio-0.11.0-Installation.exe").Path
$o += "taille " + [int]((Get-Item $inst).Length / 1MB) + " Mo"
$app = "$env:LOCALAPPDATA\Programs\SOFCOM Radio"
function Inst { $p = Start-Process $inst "/VERYSILENT /SUPPRESSMSGBOXES /LOG=`"$env:TEMP\i.log`"" -PassThru; if (-not $p.WaitForExit(120000)) { "BLOQUE" } else { "installe " + $p.ExitCode } }
$o += Inst
$o += "SRS range: " + (-not (Test-Path $srs)) + " " + (Test-Path "$srs-remplace-par-SOFCOM") + ", raccourci SRS enleve: " + (-not (Test-Path $lnk))
$o += "fichiers " + ((Get-ChildItem $app).Name -join ", ")
$dir = "$env:TEMP\cap"; mkdir $dir -Force | Out-Null; $env:SOFCOM_CAPTURE = $dir; Copy-Item ./essai-canaux.json, ./essai-orbat.json $dir
dotnet publish ./ServerCommandLine/ServerCommandLine.csproj -c Release -r win-x64 --self-contained -p:VersionPrefix=2.4.1.0 -o ./srv | Select-Object -Last 2
"[General Settings]`nEXTERNAL_AWACS_MODE=true`n[External AWACS Mode Settings]`nEXTERNAL_AWACS_MODE_BLUE_PASSWORD=essai`nEXTERNAL_AWACS_MODE_RED_PASSWORD=essai2`n[Server Settings]`nSERVER_PORT=5002`nUPNP_ENABLED=false" | Set-Content ./srv/server.cfg
Copy-Item ./srv/server.cfg "$PWD/srv/server-avant.txt"
$srv = Start-Process "$PWD/srv/SRS-Server-Commandline.exe" "--cfg `"$PWD/srv/server.cfg`"" -WorkingDirectory "$PWD/srv" -PassThru -RedirectStandardOutput "$PWD/srv/o.txt" -RedirectStandardError "$PWD/srv/e.txt"; Start-Sleep 12; $o += "serveur lance " + (-not $srv.HasExited) + " " + $srv.ExitCode
$o += (Get-ChildItem ./srv -Name | Select-Object -First 30) -join ","; $o += (Get-Content ./srv/o.txt -Tail 12) -join "`n"; $o += (Get-Content ./srv/e.txt -TotalCount 15) -join "`n"
$guet = { param($sortie, $marque) $vu = @{}
  while ($true) { foreach ($q in Get-Process "SOFCOM Radio" -ErrorAction SilentlyContinue) {
    Get-NetUDPEndpoint -OwningProcess $q.Id -ErrorAction SilentlyContinue | ForEach-Object { $vu["UDP ouvert " + $_.LocalAddress + ":" + $_.LocalPort] = 1 }
    Get-NetTCPConnection -OwningProcess $q.Id -ErrorAction SilentlyContinue | ForEach-Object { if ($_.State -eq "Listen") { $vu["TCP ouvert " + $_.LocalAddress + ":" + $_.LocalPort] = 1 } elseif ($_.RemotePort -ne 0) { $vu["TCP vers " + $_.RemoteAddress + ":" + $_.RemotePort] = 1 } } }
    ($vu.Keys | Sort-Object) -join "`n" | Set-Content $sortie; Start-Sleep -Milliseconds 300 } }
$j1 = Start-Job $guet -ArgumentList "$env:TEMP\ports1.txt"
$env:DOTNET_ROOT = ""; $p = Start-Process "$app\SOFCOM Radio.exe" -WorkingDirectory "C:\" -PassThru
if (-not $p.WaitForExit(240000)) { $o += "radio BLOQUEE"; $p.Kill() } else { $o += "radio sortie " + $p.ExitCode }
Stop-Job $j1; $o += "PORTS pendant l essai connecte:"; $o += Get-Content "$env:TEMP\ports1.txt" -Raw
if (Test-Path "$app\clientlog.txt") { $o += (Get-Content "$app\clientlog.txt" | Select-String "Exception|Error|   at .*Sofcom" | Select-Object -First 40) -join "`n" }
if (Test-Path "$dir\log.txt") { $o += Get-Content "$dir\log.txt" -Raw } elseif (Test-Path "$app\clientlog.txt") { $o += Get-Content "$app\clientlog.txt" -Raw }
Remove-Item Env:SOFCOM_CAPTURE
Clear-DnsClientCache; $j2 = Start-Job $guet -ArgumentList "$env:TEMP\ports2.txt"; Start-Sleep 3; $p = Start-Process "$app\SOFCOM Radio.exe" -PassThru; Start-Sleep 15; Stop-Job $j2; $o += "PORTS ouverture normale:"; $o += Get-Content "$env:TEMP\ports2.txt" -Raw; $o += "DNS: " + ((Get-DnsClientCache | ForEach-Object { $_.Entry + "=" + $_.Data }) -join " "); $o += "ouverte normalement: " + (-not $p.HasExited)
$o += "mise a jour, radio ouverte: " + (Inst); $o += "ancienne fermee: " + $p.HasExited
foreach ($m in "1","2") { $env:SOFCOM_MEM = $m; $env:SOFCOM_CAPTURE = $dir; $p = Start-Process "$app\SOFCOM Radio.exe" -PassThru; $p.WaitForExit(40000) | Out-Null; $o += "memoire $m : " + (Get-Content "$dir\mem$m.txt" -Raw) }
Remove-Item Env:SOFCOM_MEM; Remove-Item Env:SOFCOM_CAPTURE
Get-Process "SOFCOM Radio" -ErrorAction SilentlyContinue | Stop-Process -Force
$k = Get-ChildItem "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall" | Get-ItemProperty | Where-Object DisplayName -like "SOFCOM*"; $o += "liste Windows: " + (($k | ForEach-Object { $_.DisplayName + " " + $_.DisplayVersion }) -join ";")
$p = Start-Process "$app\unins000.exe" "/VERYSILENT" -PassThru; $p.WaitForExit(60000) | Out-Null; Start-Sleep 5
$o += "apres desinstallation, dossier present: " + (Test-Path $app) + " " + ((Get-ChildItem $app -ErrorAction SilentlyContinue).Name -join ",")
$o += "raccourci present: " + (Test-Path "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\SOFCOM Radio.lnk") + ", reglages gardes: " + (Test-Path "$env:APPDATA\SOFCOM Radio\profils.json")
$o += "raccourci SRS revenu: " + (Test-Path $lnk)
$o += "SRS intact: " + ($avant -eq ((Get-ChildItem $srs | Get-FileHash).Hash -join ""))
Add-Type -AssemblyName System.Drawing; $ic=[System.Drawing.Icon]::ExtractAssociatedIcon("$PWD\install-build\SOFCOM-Radio-0.11.0-Installation.exe"); $ic.ToBitmap().Save("$dir\1-icone.png")
Get-ChildItem "$dir\*.png" | Where-Object Name -match "^(orbat)" | ForEach-Object { $o += "IMG " + $_.Name + " " + [Convert]::ToBase64String([IO.File]::ReadAllBytes($_.FullName)) + " FIN" }
$env:DOTNET_ROOT = ""; dotnet build ./essai-voix/h.csproj -c Release | Select-Object -Last 3 | ForEach-Object { $o += $_ }
$h = "$PWD/essai-voix/bin/Release/net10.0/win-x64"; Copy-Item ./DCS-SR-Client/speexdsp.dll, ./SharedAudio/opus.dll $h -ErrorAction SilentlyContinue
$v = "$PWD/essai-voix"; Push-Location ./DCS-SR-Client; foreach ($f in 0, 1) { $o += (& "$h/h.exe" $f $v 2>&1 | Out-String) }; Pop-Location
Write-Host "RESULTATS_DEBUT"; $o | ForEach-Object { Write-Host $_ }; Write-Host "RESULTATS_FIN"
"``````", ($o -join "`n"), "``````" | Add-Content $env:GITHUB_STEP_SUMMARY
