# Baixa a versão fixa do FFmpeg (LGPL) usada pelo Gravador para ferramentas/ffmpeg.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$nome = 'ffmpeg-n8.1.3-1018-g945159fc5b-win64-lgpl-8.1'
$url = "https://github.com/BtbN/FFmpeg-Builds/releases/download/autobuild-2026-11-30-12-45/$nome.zip"
$sha256 = 'a38f0e8a61686838186ac51e7b81afe3e23a5950b5e9346b38114689da8e02bc'

$destino = Join-Path $PSScriptRoot 'ffmpeg'
$marca = Join-Path $destino 'versao.txt'
if ((Test-Path $marca) -and (Get-Content $marca -Raw).Trim() -eq $nome) { Write-Host 'FFmpeg já está pronto.'; exit 0 }

$zip = Join-Path ([IO.Path]::GetTempPath()) "$([guid]::NewGuid()).zip"
try {
    Invoke-WebRequest $url -OutFile $zip
    if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $sha256) { throw 'O arquivo baixado do FFmpeg não confere com o esperado.' }
    New-Item -ItemType Directory -Force $destino | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $arquivo = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($item in @("$nome/bin/ffmpeg.exe", "$nome/LICENSE.txt")) {
            $entrada = $arquivo.GetEntry($item)
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entrada, (Join-Path $destino $entrada.Name), $true)
        }
    } finally { $arquivo.Dispose() }
    Set-Content $marca $nome
    Write-Host "FFmpeg pronto em $destino"
} finally { if (Test-Path $zip) { Remove-Item $zip } }
