# Reunião simulada com o aplicativo de verdade: início e fim automáticos, pasta final,
# queda no meio da gravação e consumo em espera. Usa o microfone e a saída de som deste PC
# por alguns segundos e apaga tudo no fim. Rode com PowerShell 7, depois de compilar.
param([string]$Configuracao = 'Debug')
$ErrorActionPreference = 'Stop'
$raiz = Split-Path $PSScriptRoot
$app = "$raiz/src/Gravador.App/bin/$Configuracao/net11.0-windows/Gravador.exe"
$simulador = "$raiz/tests/Gravador.Simulador/bin/$Configuracao/net11.0-windows/Gravador.Simulador.exe"
$ffmpeg = "$raiz/ferramentas/ffmpeg/ffmpeg.exe"
$pasta = Join-Path ([IO.Path]::GetTempPath()) "gravador-ponta-$([guid]::NewGuid().ToString('N'))"
$dados = "$pasta/dados"; $base = "$pasta/base"
New-Item -ItemType Directory $dados | Out-Null
$falhas = 0
function Confirmar([bool]$ok, [string]$texto) {
    Write-Host ($(if ($ok) { 'ok    ' } else { 'FALHOU ' }) + $texto)
    if (-not $ok) { $script:falhas++ }
}
function Esperar([scriptblock]$condicao, [double]$segundos) {
    $limite = [Diagnostics.Stopwatch]::StartNew()
    while ($limite.Elapsed.TotalSeconds -lt $segundos) { if (& $condicao) { return $true }; Start-Sleep -Milliseconds 100 }
    return $false
}
function Registro { if (Test-Path "$dados/registro.log") { @(Get-Content "$dados/registro.log" -Encoding utf8) } else { @() } }
function Hora([string]$trecho) { $l = Registro | Where-Object { $_ -like "*$trecho*" } | Select-Object -Last 1; if ($l) { [datetime]::ParseExact($l.Substring(0, 23), 'yyyy-MM-dd HH:mm:ss.fff', [cultureinfo]::InvariantCulture) } }
function Duracao([string]$arquivo) {
    $texto = & $ffmpeg -hide_banner -i $arquivo 2>&1 | Out-String
    if ($texto -match 'Duration: (\d+):(\d+):([\d.]+)') { [int]$Matches[1] * 3600 + [int]$Matches[2] * 60 + [double]::Parse($Matches[3], [cultureinfo]::InvariantCulture) } else { 0 }
}
function Pastas { @(Get-ChildItem $base -Directory -Force -ErrorAction SilentlyContinue) }

@{
    PastaBase = [IO.Path]::GetFullPath($base); EsperaFimSegundos = 3; IniciarComWindows = $false; TitulosAutomaticos = @()
    Itens = @(@{ Tipo = 'MicrofoneDoPrograma' }, @{ Tipo = 'SomDoPrograma' })
    Programas = @(@{ Id = 'gravador.simulador.exe'; Nome = 'Simulador'; Acao = 'GravarETranscrever'; Sinal = 'MicrofoneESom' })
} | ConvertTo-Json -Depth 4 | Set-Content "$dados/configuracao.json" -Encoding utf8

$processo = Start-Process $app -ArgumentList '--bandeja', '--dados', "`"$dados`"" -PassThru
$reuniao = $null
try {
    Confirmar (Esperar { Registro | Where-Object { $_ -like '*Gravador iniciado*' } } 15) 'o aplicativo abre na bandeja'
    Start-Sleep 6
    $processo.Refresh(); $cpu = $processo.TotalProcessorTime; $relogio = [Diagnostics.Stopwatch]::StartNew()
    Start-Sleep 8
    $processo.Refresh()
    $uso = ($processo.TotalProcessorTime - $cpu).TotalSeconds / $relogio.Elapsed.TotalSeconds * 100
    $memoria = $processo.PrivateMemorySize64 / 1MB
    Confirmar ($uso -lt 1) ('em espera: {0:N2}% de um núcleo' -f $uso)
    Confirmar ($memoria -lt 150) ('em espera: {0:N0} MB de memória própria ({1:N0} MB em uso)' -f $memoria, ($processo.WorkingSet64 / 1MB))

    # Abrir de novo mostra a janela do que já está rodando; depois de fechada, a memória tem de voltar.
    $segundo = Start-Process $app -ArgumentList '--bandeja', '--dados', "`"$dados`"" -PassThru
    Confirmar ($segundo.WaitForExit(10000)) 'uma segunda abertura não cria outro gravador'
    Confirmar (Esperar { $processo.Refresh(); $processo.MainWindowHandle -ne 0 } 10) 'e mostra a janela do primeiro'
    Start-Sleep 2
    [void]$processo.CloseMainWindow(); Start-Sleep 3; $processo.Refresh()
    $memoria = $processo.PrivateMemorySize64 / 1MB
    Confirmar (-not $processo.HasExited -and $processo.MainWindowHandle -eq 0) 'fechar a janela mantém o gravador na bandeja'
    Confirmar ($memoria -lt 150) ('depois de fechar a janela: {0:N0} MB de memória própria' -f $memoria)

    $inicio = Get-Date
    $reuniao = Start-Process $simulador -ArgumentList '7', 'mic', 'tom:440', '"janela:Reunião ponta a ponta"' -PassThru
    Confirmar (Esperar { Hora 'gravar.' } 6) 'a reunião dispara a gravação'
    $atraso = ((Hora 'gravar.') - $inicio).TotalSeconds
    Confirmar ($atraso -le 3) ('começa em {0:N1} s' -f $atraso)
    $reuniao.WaitForExit(); $fim = Get-Date
    Confirmar (Esperar { (Pastas).Count -eq 1 } 12) 'termina sozinha e entrega uma pasta'
    $destino = (Pastas)[0]
    Confirmar ($destino.Name -like '* Reunião ponta a ponta') "nome da pasta: $($destino.Name)"
    $arquivos = (Get-ChildItem $destino.FullName | Sort-Object Name).Name -join ', '
    Confirmar ($arquivos -eq 'gravacao.mkv, microfone.flac, simulador.flac') "arquivos: $arquivos"
    $real = ($fim - (Hora 'gravar.')).TotalSeconds
    $gravado = Duracao "$($destino.FullName)/gravacao.mkv"
    Confirmar ([Math]::Abs($gravado - $real) -le 2) ('duração {0:N1} s; reunião {1:N1} s' -f $gravado, $real)
    $volume = & $ffmpeg -hide_banner -i "$($destino.FullName)/simulador.flac" -af volumedetect -f null - 2>&1 | Out-String
    Confirmar ($volume -match 'max_volume: -(3\d|4\d)') 'a track do programa tem o tom da reunião'
    Confirmar ((Get-ChildItem "$dados/sessoes" -Force).Count -eq 0) 'nenhum temporário'

    $reuniao = Start-Process $simulador -ArgumentList '8', 'mic', 'tom:440', '"janela:Reunião interrompida"' -PassThru
    Start-Sleep 5
    $processo.Kill(); $processo.WaitForExit()
    $antes = ((Get-ChildItem "$dados/sessoes" -Recurse -Filter *.pcm | Measure-Object Length -Maximum).Maximum) / 288000
    $reuniao.Kill(); $reuniao.WaitForExit()
    $processo = Start-Process $app -ArgumentList '--bandeja', '--dados', "`"$dados`"" -PassThru
    Confirmar (Esperar { (Pastas).Count -eq 2 } 15) 'recupera a gravação após uma queda'
    $recuperada = Pastas | Where-Object Name -like '* Reunião interrompida'
    $gravado = if ($recuperada) { Duracao "$($recuperada.FullName)/gravacao.mkv" } else { 0 }
    Confirmar ($gravado -gt 1.5 -and [Math]::Abs($gravado - $antes) -lt 0.2) ('recuperados {0:N1} s de {1:N1} s em disco' -f $gravado, $antes)
    Confirmar (-not ((Registro) -match 'ponta a ponta|interrompida')) 'o registro não contém títulos'
}
finally {
    foreach ($p in $processo, $reuniao) { if ($p -and -not $p.HasExited) { $p.Kill(); $p.WaitForExit() } }
    Get-Content "$dados/registro.log" -ErrorAction SilentlyContinue | Select-Object -Last 30 | ForEach-Object { Write-Host "  $_" }
    Remove-Item $pasta -Recurse -Force
}
if ($falhas) { Write-Host "$falhas verificação(ões) falharam."; exit 1 }
Write-Host 'Tudo certo.'
exit 0
