# Gerçek gh'nin terminalsiz (yönlendirilmiş girdi/çıktı) `auth login --web` davranışını gözlemler: kod/adres yazıyor mu, tarayıcıyı kendisi açıyor mu.
# Yalıtım: geçici GH_CONFIG_DIR (gerçek girişe dokunmaz), BROWSER sahte betik (gerçek tarayıcı açılmaz), 10 sn sonra süreç öldürülür.
$ErrorActionPreference = 'Stop'
$t = Join-Path ([IO.Path]::GetTempPath()) ("ghdeneme-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $t | Out-Null
$log = Join-Path $t 'tarayici.log'
$br = Join-Path $t 'br.cmd'
Set-Content $br "@echo off`r`necho %* >> `"$log`"" -Encoding ascii
$psi = [Diagnostics.ProcessStartInfo]::new('C:\Program Files\GitHub CLI\gh.exe')
foreach ($a in 'auth','login','--web','--hostname','github.com','--git-protocol','https') { $psi.ArgumentList.Add($a) }
$psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
$psi.RedirectStandardOutput = $psi.RedirectStandardError = $psi.RedirectStandardInput = $true
$psi.Environment['GH_CONFIG_DIR'] = Join-Path $t 'cfg'
$psi.Environment['BROWSER'] = $br
$psi.Environment['GH_BROWSER'] = $br
$p = [Diagnostics.Process]::Start($psi)
Start-Sleep -Seconds 10
$exited = $p.HasExited
if (-not $exited) { $p.Kill($true) }
"cikti satirlari (kod maskeli):"
foreach ($l in (($p.StandardOutput.ReadToEnd() + "`n" + $p.StandardError.ReadToEnd()) -split "`n")) { if ($l.Trim()) { $l -replace '[A-Z0-9]{4}-[A-Z0-9]{4}', 'XXXX-XXXX' } }
"surec 10 sn sonra kendiliginden bitti mi: $exited"
"gh tarayiciyi kendisi acmaya calisti mi (BROWSER betigi cagrildi): " + (Test-Path $log)
if (Test-Path $log) { Get-Content $log | ForEach-Object { $_ -replace 'user_code=[A-Z0-9-]+', 'user_code=…' } }
Remove-Item -Recurse -Force $t
