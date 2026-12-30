# Gravador 2.0: uso e desenvolvimento

## Uso

O Gravador fica na bandeja, ao lado do relógio. Quando um programa cadastrado (o Teams já vem) usa o microfone, ele começa a gravar. Quando a reunião termina, ele para e salva.

- **Janela da reunião:** o título dela dá nome à pasta. Se houver uma só candidata, ela é escolhida sozinha.
- **Microfone e som do programa:** seguem o que a reunião está usando, mesmo que você troque de dispositivo no meio. O som de outros programas, como o Spotify, fica de fora.
- **Microfones e Sons do computador:** a lista separa a entrada (a sua voz) da saída (o que você ouve). "Mostrar todos os dispositivos" permite adicionar outros, cada um em seu arquivo.
- **Fone Bluetooth:** gravar pelo microfone dele passa o fone para o modo de chamada, com som pior. A janela avisa e não abre esse microfone antes da gravação, por isso ele fica sem medidor até lá.
- **Gravar sem reunião:** use o botão vermelho. Nesse caso só você encerra.
- **Fechar a janela** não encerra o programa. Para isso, use Sair no menu da bandeja.

Cada gravação vira uma pasta em `Vídeos\Gravador`:

| Arquivo | Conteúdo |
|---|---|
| `gravacao.mkv` | A mistura na primeira track e cada dispositivo em uma track própria |
| `microfone.flac`, `teams.flac` e outros | Um arquivo por dispositivo |

Se o PC desligar no meio, a gravação é recuperada na próxima abertura. O registro de erros fica em `%LOCALAPPDATA%\Gravador2\registro.log` e não contém títulos nem falas.

Nesta etapa ainda não há transcrição, vídeo nem instalador: "Gravar e transcrever" apenas grava.

## Desenvolvimento

Requisitos: Windows 11, .NET SDK 11 e PowerShell 7.

```powershell
./ferramentas/obter-ffmpeg.ps1     # uma vez: baixa o FFmpeg da versão fixada
dotnet build Gravador.slnx
dotnet test --project tests/Gravador.Nucleo.Tests
dotnet test --project tests/Gravador.Windows.Tests   # usa o microfone e a saída de som reais
./tests/ponta-a-ponta.ps1          # reunião simulada com o aplicativo de verdade
```

Não rode os dois últimos ao mesmo tempo: ambos usam o simulador de reunião.

Para abrir sem tocar nos seus dados nem no início com o Windows:

```powershell
./src/Gravador.App/bin/Debug/net11.0-windows/Gravador.exe --dados C:\alguma\pasta
```

| Pasta | Papel |
|---|---|
| `src/Gravador.Nucleo` | Regras: início e fim, relógio, tracks, nomes, montagem e recuperação |
| `src/Gravador.Windows` | Conversa com o Windows: áudio, processos e janelas |
| `src/Gravador.App` | Bandeja e telas |
| `tests/Gravador.Simulador` | Programa que finge ser uma reunião |

O desenho completo está em [superpowers/specs/2026-12-22-gravador-2-design.md](superpowers/specs/2026-12-22-gravador-2-design.md).
