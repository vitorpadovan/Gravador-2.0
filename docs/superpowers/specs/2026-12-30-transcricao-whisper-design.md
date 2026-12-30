# Transcrição com Whisper: desenho

Data: 30/12/2026. Situação: aprovado pelo Vitor em 30/12/2026, na conversa.

Complementa a seção 7.8 do [desenho do Gravador 2.0](2026-12-22-gravador-2-design.md). Marcação: **[Vitor]** é decisão dele; **[Proposta]** é escolha nossa, que ele pode corrigir.

## Intenção

Configurar o Whisper no Gravador e, havendo um modelo pronto, transcrever cada gravação sem depender de scripts pessoais. O projeto precisa ser compartilhável. **[Vitor]**

## Caminhos considerados

| Caminho | A favor | Contra |
|---|---|---|
| **A. Motor do Whisper no aplicativo (escolhido)** | Sem Python; usa placas NVIDIA, AMD e Intel | O modelo já instalado pelo Vitor é de outro formato; exige baixar outro |
| B. Chamar uma instalação do faster-whisper | Aproveita o que ele já tem | Cada pessoa monta o ambiente; só NVIDIA acelera |

O Vitor escolheu a A depois de confirmar que o modelo não pesa no executável nem no Git.

## Comportamento

**Configurações, seção Transcrição**

- Modelo: large-v3 compactado (1,1 GB, padrão), large-v3-turbo compactado (574 MB), small (487 MB) ou um arquivo do usuário no formato do whisper.cpp.
- Botão Baixar, com progresso e cancelamento. O arquivo só vale depois de conferido.
- Idioma: português (padrão) ou detectar.
- Processamento: automático (placa de vídeo; sem ela, processador) ou só processador.

**Tela principal**

- Caixa Transcrever, antes ou durante a gravação. Lembra a última escolha e vale para gravações manuais.
- "Gravar e transcrever" sempre começa ligada, sem mudar a escolha lembrada.
- Nesta entrega, vale o estado da caixa ao fim da gravação, para a gravação inteira. **[Proposta]**

**Ao terminar**

- A pasta é publicada primeiro. A transcrição vem depois e nunca atrasa nem derruba uma gravação.
- Cada faixa é transcrita separadamente. O silêncio não é enviado ao Whisper.
- Um único `transcricao.txt` junta as falas em ordem: `[00:12:31] Microfone: ...`. Só aparece quando está completo.
- Sem modelo, grava normalmente e avisa.
- Falha ou queda: a gravação fica intacta e a transcrição é retomada na próxima abertura.

## Restrições

- O modelo fica em `%LOCALAPPDATA%\Gravador2\modelos`, fora do Git e do aplicativo. **[Vitor]**
- O áudio não sai da máquina. A única conexão é o download do modelo, a pedido do usuário.
- Falas, títulos e caminhos de gravações não vão para o registro.
- Em espera, a memória continua abaixo de 150 MB: o modelo só fica carregado enquanto transcreve.
- Nenhum commit até o Vitor revisar. **[Vitor]**

## Fora desta entrega

Transcrição ao vivo, Deepgram, "Transcrever de novo" e os formatos srt, vtt, tsv e json do script antigo.

## Fica com quem construir

Biblioteca do motor, forma de detectar fala, formato da pendência e detalhes visuais.
