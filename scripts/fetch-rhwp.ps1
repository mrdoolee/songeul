# rhwp Windows CLI를 tools/rhwp에 받는다. 버전과 SHA-256을 고정한다(MIT, https://github.com/edwardkim/rhwp).
$ErrorActionPreference = 'Stop'
$version = 'v0.9.1'
$sha256 = '2214c5b07408f18417e450e6e8f44a9f0a4cd917b09839f3ec3577ba19945c9c'
# 압축 안 rhwp.exe의 SHA-256. 이미 받아 둔 실행 파일도 이것과 같아야 설치 파일에 넣는다.
$exeSha256 = '9ddf57ba8a6888d4b9ee36a29188189334b8f0d7901496a60473bf401643a24b'
$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $root 'tools'
$exe = Join-Path $dest 'rhwp\rhwp.exe'
if (Test-Path $exe) {
    if ((Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant() -eq $exeSha256) { Write-Host 'rhwp already present (verified)'; exit 0 }
    Write-Host 'rhwp.exe does not match the pinned SHA-256. Downloading again.'
    Remove-Item (Join-Path $dest 'rhwp') -Recurse -Force
}
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("rhwp-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $tmp | Out-Null
$zip = Join-Path $tmp 'rhwp.zip'
Invoke-WebRequest -Uri "https://github.com/edwardkim/rhwp/releases/download/$version/rhwp-$version-windows-x86_64.zip" -OutFile $zip
$actual = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actual -ne $sha256) { throw "rhwp SHA-256 mismatch: $actual" }
Expand-Archive $zip -DestinationPath $dest -Force
$exeActual = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
if ($exeActual -ne $exeSha256) { Remove-Item (Join-Path $dest 'rhwp') -Recurse -Force; throw "rhwp.exe SHA-256 mismatch: $exeActual" }
Remove-Item $tmp -Recurse -Force
Write-Host "rhwp $version -> $dest\rhwp"
