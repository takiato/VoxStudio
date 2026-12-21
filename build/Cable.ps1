param([Parameter(Mandatory)][ValidateSet('Build','Probe','Install')][string]$Mode)
$ErrorActionPreference = 'Stop'
$package = 'VBCABLE_Driver_Pack46.zip'
$pin = 'bc44e8974191a5a2427d6c979e2dab08dbb09925f3f435dfa2f0ba3e45b6eb90'
$publisher = 'BUREL VINCENT Entrepreneur individuel'

function Assert-Publisher($Path, $Name) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or
        $signature.SignerCertificate.GetNameInfo('SimpleName', $false) -cne $Name) {
        throw "Untrusted signature or unexpected publisher: $Path ($($signature.Status), $($signature.SignerCertificate.Subject))"
    }
    [Console]::WriteLine("Authenticode valid: $Name")
}

function Expand-Verified($Archive, $Destination) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $inputFile = [IO.File]::OpenRead($Archive)
        try {
            $actual = [BitConverter]::ToString($sha.ComputeHash($inputFile)).Replace('-', '')
        } finally { $inputFile.Dispose() }
    } finally { $sha.Dispose() }
    if ($actual -ne $pin) {
        throw 'Unexpected VB-CABLE package. Review before changing the pin.'
    }
    [Console]::WriteLine("Pack46 SHA256 verified $actual")
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($Archive, $Destination)
    Assert-Publisher (Join-Path $Destination 'VBCABLE_Setup_x64.exe') $publisher
    Assert-Publisher (Join-Path $Destination 'vbaudio_cable64_win10.cat') 'Microsoft Windows Hardware Compatibility Publisher'
}

function Get-BaseCable {
    # Include disconnected and disabled devices. Never infer absence from audio endpoints.
    $all = @(Get-PnpDevice -ErrorAction Stop)
    if (!$all.Count) { throw 'Cannot enumerate devices' }
    foreach ($device in $all) {
        if ($device.Service -eq 'VBAudioVACMME' -or
            $device.HardwareID -contains 'VBAudioVACWDM' -or
            $device.FriendlyName -eq 'VB-Audio Virtual Cable') {
            $device
        }
    }
}

try {
    [Console]::WriteLine("Cable $Mode PS $($PSVersionTable.PSVersion) $env:PROCESSOR_ARCHITECTURE $PSHOME")
    # Use inbox modules in this child only, even if ISCC inherited a pwsh module path.
    $env:PSModulePath = "$PSHOME\Modules"
    $null = Get-Command Get-AuthenticodeSignature -CommandType Cmdlet -ErrorAction Stop
    $archive = Join-Path $PSScriptRoot $package
    if ($Mode -eq 'Build') {
        $work = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
        $null = New-Item -ItemType Directory -Path $work
        try {
            $download = Join-Path $work $package
            Invoke-WebRequest -UseBasicParsing -Uri "https://download.vb-audio.com/Download_CABLE/$package" -MaximumRedirection 0 -OutFile $download
            Expand-Verified $download (Join-Path $work 'verified')
            Copy-Item -LiteralPath $download -Destination $archive -Force
        } finally {
            Remove-Item -LiteralPath $work -Recurse -Force
        }
        exit 0
    }

    if ($env:PROCESSOR_ARCHITECTURE -ne 'AMD64') { exit 20 }
    if (![Environment]::Is64BitProcess) { throw 'Native PowerShell required' }
    Import-Module "$PSHOME\Modules\PnpDevice\PnpDevice.psd1" -ErrorAction Stop
    $null = Get-Command Get-PnpDevice -ErrorAction Stop
    [Console]::WriteLine('Get-AuthenticodeSignature and Get-PnpDevice available')
    $service = 'HKLM:\SYSTEM\CurrentControlSet\Services\VBAudioVACMME'
    if ((Test-Path -LiteralPath $service) -or @(Get-BaseCable).Count) { exit 20 }
    if ($Mode -eq 'Probe') { exit 10 }

    $folder = Join-Path $PSScriptRoot ([guid]::NewGuid().ToString())
    Expand-Verified $archive $folder
    if ((Test-Path -LiteralPath $service) -or @(Get-BaseCable).Count) { exit 20 }
    # Only the vendor wizard requests elevation. No undocumented command line switches.
    $wizard = Start-Process -FilePath (Join-Path $folder 'VBCABLE_Setup_x64.exe') -WorkingDirectory $folder -Verb RunAs -Wait -PassThru
    if ($wizard.ExitCode -notin @(0,3010)) { throw 'Vendor wizard returned an unexpected code' }
    for ($attempt = 0; $attempt -lt 10; $attempt++) {
        $installed = @(Get-BaseCable | Where-Object {
            $_.Service -eq 'VBAudioVACMME' -and $_.ConfigManagerErrorCode -in @(0,14) -and $null -ne $_.ConfigManagerErrorCode
        })
        if ($installed.Count -and (Test-Path -LiteralPath $service)) { exit 30 }
        Start-Sleep -Seconds 1
    }
    throw 'Driver registration not confirmed'
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
