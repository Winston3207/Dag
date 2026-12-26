param(
    [ValidateSet('base', 'small', 'turbo')]
    [string]$Model = 'small',
    [string]$WhisperVersion = 'v1.8.2',
    [switch]$SkipBinary
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$whisperDir = Join-Path $repoRoot 'whisper'
New-Item -ItemType Directory -Force -Path $whisperDir | Out-Null

$modelMap = @{
    base  = @{ File = 'ggml-base-q5_1.bin';           Url = 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base-q5_1.bin' }
    small = @{ File = 'ggml-small-q5_1.bin';          Url = 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small-q5_1.bin' }
    turbo = @{ File = 'ggml-large-v3-turbo-q5_0.bin'; Url = 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo-q5_0.bin' }
}

if (-not $SkipBinary) {
    $zipUrl = "https://github.com/ggml-org/whisper.cpp/releases/download/$WhisperVersion/whisper-bin-x64.zip"
    $zipPath = Join-Path $env:TEMP "whisper-bin-x64-$WhisperVersion.zip"
    Write-Host "Downloading whisper.cpp $WhisperVersion Windows x64 binary..."
    try {
        Invoke-WebRequest -Uri $zipUrl -OutFile $zipPath -UseBasicParsing
        Expand-Archive -Path $zipPath -DestinationPath $whisperDir -Force
        $nested = Join-Path $whisperDir 'Release'
        if (Test-Path (Join-Path $nested 'whisper-server.exe')) {
            Copy-Item (Join-Path $nested '*') $whisperDir -Force -Recurse
        }
    }
    finally {
        if (Test-Path $zipPath) { Remove-Item $zipPath -Force -ErrorAction SilentlyContinue }
    }
    Write-Host "Binary ready in: $whisperDir"
}

$entry = $modelMap[$Model]
$targetModel = Join-Path $whisperDir $entry.File
if (-not (Test-Path $targetModel)) {
    Write-Host "Downloading Whisper model '$Model' ($($entry.File))..."
    Invoke-WebRequest -Uri $entry.Url -OutFile $targetModel -UseBasicParsing
}
Write-Host "Model ready: $targetModel"
Write-Host "Tip: For GPU acceleration (Vulkan), extract a whisper.cpp Vulkan release into '$repoRoot\whisper-vulkan\'."
Write-Host "Tip: Text input and cloud STT (gpt-4o-transcribe) work immediately without local Whisper."
