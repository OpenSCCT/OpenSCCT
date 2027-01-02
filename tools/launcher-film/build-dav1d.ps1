<#
.SYNOPSIS
    Builds dav1d, the AV1 decoder behind the launcher's background film, for Windows and Linux from its official source.

.DESCRIPTION
    Downloads dav1d 1.5.5 from videolan.org, NASM 2.16.03 from nasm.us and the Zig, Meson and Ninja packages from PyPI,
    checks their SHA-256, and builds both libraries on this Windows PC. Zig is the C compiler: it needs no Visual Studio
    and links the Linux library against glibc 2.17. Only 10-bit films are supported and only the functions the launcher
    calls are exported. The same inputs give the same bytes, so a second run shows whether the files in git are honest.

.PARAMETER Work
    The folder for downloads and objects. It must not exist yet or come from an earlier run.

.PARAMETER Install
    Copies the two libraries to src/OpenScct.Launcher.UI/Film/native. Without it their hashes are only compared.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Work,
    [switch]$Install
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$native = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'src/OpenScct.Launcher.UI/Film/native'
New-Item -ItemType Directory -Force -Path $Work | Out-Null
$Work = (Resolve-Path -LiteralPath $Work).Path

function Invoke-Checked([string]$What, [scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed ($LASTEXITCODE)." }
}

function Get-Checked([string]$Url, [string]$Sha256) {
    $file = Join-Path $Work (Split-Path -Leaf $Url)
    if (-not (Test-Path -LiteralPath $file)) { Invoke-WebRequest -Uri $Url -OutFile $file }
    $actual = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $Sha256) { throw "$Url has SHA-256 $actual, expected $Sha256." }
    $file
}

$source = Get-Checked 'https://downloads.videolan.org/pub/videolan/dav1d/1.5.5/dav1d-1.5.5.tar.xz' 'ca96b1d0ba3f01f55de7231d775892b64994ba061aaeeaaa4f662a390b3abf9e'
$nasmZip = Get-Checked 'https://www.nasm.us/pub/nasm/releasebuilds/2.16.03/win64/nasm-2.16.03-win64.zip' '3ee4782247bcb874378d02f7eab4e294a84d3d15f3f6ee2de2f47a46aa7226e6'
Invoke-Checked 'tar' { & "$env:SystemRoot\System32\tar.exe" -xf $source -C $Work }
Expand-Archive -LiteralPath $nasmZip -DestinationPath (Join-Path $Work 'nasm') -Force
$venv = Join-Path $Work 'venv'
if (-not (Test-Path -LiteralPath $venv)) { Invoke-Checked 'venv' { python -m venv $venv } }
$requirements = Join-Path $Work 'requirements.txt'
@'
meson==1.13.1 --hash=sha256:a00d772ab99f1388b360f9641563927261b27856f61d0f34e3efee791967acf7
ninja==1.13.2 --hash=sha256:1293f4078278b70d0ee4b6cc8f3a9e030656c9b2f59909970343c4fe76070118
ziglang==0.17.1 --hash=sha256:69c3dfc3aff6a297ec4017aa904782c0e450eb988982d7f675d83edce27526fb
'@ | Set-Content -LiteralPath $requirements -Encoding ascii
Invoke-Checked 'pip' { & "$venv\Scripts\python.exe" -m pip install --quiet --disable-pip-version-check --require-hashes --only-binary :all: -r $requirements }
$env:PATH = "$venv\Scripts;$(Join-Path $Work 'nasm/nasm-2.16.03');$env:PATH"
$zig = (Join-Path $venv 'Lib\site-packages\ziglang\zig.exe').Replace('\', '/')

$exports = 'dav1d_default_settings', 'dav1d_open', 'dav1d_close', 'dav1d_send_data', 'dav1d_get_picture', 'dav1d_picture_unref', 'dav1d_data_create', 'dav1d_data_unref'
[string[]]$keep = $exports | ForEach-Object { "-Wl,-u,$_" }
"LIBRARY dav1d`nEXPORTS`n$($exports -join "`n")`n" | Set-Content -LiteralPath (Join-Path $Work 'dav1d.def') -NoNewline -Encoding ascii
"{ global: $($exports -join '; '); local: *; };`n" | Set-Content -LiteralPath (Join-Path $Work 'dav1d.map') -NoNewline -Encoding ascii

$made = foreach ($system in @(
        @{ Rid = 'win-x64'; Name = 'windows'; Target = 'x86_64-windows-gnu'; File = 'dav1d.dll' }
        @{ Rid = 'linux-x64'; Name = 'linux'; Target = 'x86_64-linux-gnu.2.17'; File = 'libdav1d.so' })) {
    $cross = Join-Path $Work "$($system.Name).ini"
    @"
[binaries]
c = ['$zig', 'cc', '-target', '$($system.Target)']
ar = ['$zig', 'ar']
strip = ['$zig', 'strip']
[host_machine]
system = '$($system.Name)'
cpu_family = 'x86_64'
cpu = 'x86_64'
endian = 'little'
"@ | Set-Content -LiteralPath $cross -Encoding ascii
    Push-Location (Join-Path $Work 'dav1d-1.5.5')
    try {
        $objects = "../out-$($system.Name)"
        if (Test-Path -LiteralPath $objects) { Remove-Item -Recurse -Force -LiteralPath $objects }
        Invoke-Checked 'meson' { meson setup --cross-file $cross --buildtype release --default-library static -Dbitdepths=16 -Denable_tools=false -Denable_tests=false -Dlogging=false -Db_ndebug=true $objects . | Out-Null }
        Invoke-Checked 'ninja' { ninja -C $objects | Out-Null }
    }
    finally { Pop-Location }
    Push-Location $Work
    try {
        [string[]]$shape = if ($system.Rid -eq 'win-x64') { 'dav1d.def' } else { '-Wl,--version-script=dav1d.map', '-Wl,-soname,libdav1d.so' }
        [string[]]$with = if ($system.Rid -eq 'win-x64') { @() } else { '-lpthread', '-ldl', '-lm' }
        Invoke-Checked 'link' { & $zig cc -target $system.Target -shared -O2 -s -o $system.File @shape @keep "out-$($system.Name)/src/libdav1d.a" @with }
    }
    finally { Pop-Location }
    [pscustomobject]@{ Built = Join-Path $Work $system.File; Kept = Join-Path $native "$($system.Rid)/$($system.File)" }
}

foreach ($file in $made) {
    if ($Install) { New-Item -ItemType Directory -Force -Path (Split-Path -Parent $file.Kept) | Out-Null; Copy-Item -LiteralPath $file.Built -Destination $file.Kept -Force }
    $hash = (Get-FileHash -LiteralPath $file.Built -Algorithm SHA256).Hash.ToLowerInvariant()
    $same = (Test-Path -LiteralPath $file.Kept) -and (Get-FileHash -LiteralPath $file.Kept -Algorithm SHA256).Hash -eq $hash
    Write-Host "$(if ($same) { 'same     ' } else { 'DIFFERENT' }) $hash $(Split-Path -Leaf $file.Built)"
    if (-not $same) { $script:differs = $true }
}
if (Get-Variable -Name differs -Scope Script -ErrorAction Ignore) { exit 1 }
