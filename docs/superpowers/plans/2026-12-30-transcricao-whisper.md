# Transcrição com Whisper: plano

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** transcrever cada gravação com o Whisper, neste PC, com modelo escolhido e baixado em Configurações.

**Architecture:** `Gravador.Nucleo` guarda modelos, fila e texto, sem conhecer o motor. O projeto novo `Gravador.Transcricao` usa o Whisper.net. O aplicativo abre a si mesmo com `--transcrever <pedido.json>`: um erro do motor não derruba a gravação e a memória volta toda ao fim.

**Tech Stack:** .NET 11, WPF, Whisper.net 1.9.6 (processador e Vulkan), FFmpeg já embutido, xunit.v3.

**Spec:** `docs/superpowers/specs/2026-12-30-transcricao-whisper-design.md`

## Resultado da sonda (30/12/2026, RTX 3060 Laptop)

- large-v3 compactado e small funcionam com Vulkan ao lado de outros programas usando a placa.
- Depois de soltar o modelo, o processo ainda prende cerca de 240 MB. Daí o processo separado.
- O motor exige o Visual C++ Redistributable x64.

## Global Constraints

- **Nenhum commit até o Vitor revisar.** Os passos de commit não existem neste plano.
- Interface e documentos em português. Falas, títulos e caminhos de gravações nunca vão para o registro.
- Modelos em `%LOCALAPPDATA%\Gravador2\modelos`; nada de modelo no Git ou no aplicativo.
- Em espera, memória abaixo de 150 MB.
- Falha na transcrição nunca para nem altera uma gravação.

## Review Focus

1. **Placa de vídeo sem memória:** tenta de novo só com o processador. (Tarefa 3)
2. **Arquivo do faster-whisper escolhido como modelo:** recusado, com explicação. (Tarefa 1)
3. **Pasta renomeada ou apagada antes da transcrição:** a pendência some sem erro nem repetição. (Tarefa 3)
4. **Download interrompido ou corrompido:** nunca vira modelo pronto. (Tarefa 1)
5. **PC sem o Visual C++:** aviso claro em vez de falha genérica. (Tarefa 4)

---

### Task 1: Configuração e modelos

**Files:** Modify `Configuracao.cs`; create `src/Gravador.Nucleo/ModelosWhisper.cs`; test `ModelosWhisperTests.cs`, `CoordenadorTests.cs`.

**Produces:**
- `enum ModeloWhisper { LargeV3, LargeV3Turbo, Small, Arquivo }`
- Em `Configuracao`: `ModeloWhisper Modelo`, `string? ArquivoModelo`, `bool DetectarIdioma`, `bool SoProcessador`, `bool Transcrever` (última escolha; começa desligada).
- `record ArquivoParaBaixar(string Nome, Uri Url, long Tamanho, string Sha256)`
- `class ModelosWhisper(string pasta, HttpClient http)`: `static ArquivoParaBaixar? Item(ModeloWhisper)`, `static ArquivoParaBaixar Detector`, `string CaminhoDetector`, `string? Caminho(ModeloWhisper, string? arquivo)`, `IReadOnlyList<ArquivoParaBaixar> Faltando(ModeloWhisper)`, `bool Pronto(ModeloWhisper, string? arquivo)`, `static bool FormatoValido(string arquivo)`, `Task BaixarAsync(IReadOnlyList<ArquivoParaBaixar>, IProgress<double>, CancellationToken)`.

URLs fixadas em um commit do Hugging Face, com SHA-256. O detector de fala (Silero, 0,9 MB) é baixado junto. Os primeiros bytes de um modelo válido são `lmgg`.

- [ ] Testes: `Baixa_confere_e_fica_pronto`, `Conteudo_errado_nao_vira_modelo`, `Cancelar_nao_deixa_restos`, `Recusa_modelo_de_outro_formato`, `Arquivo_do_usuario_so_precisa_do_detector`, `Guarda_as_escolhas_de_transcricao`.
- [ ] RED, GREEN.

### Task 2: Texto e trechos

**Files:** Create `src/Gravador.Nucleo/Transcricao.cs`; test `TranscricaoTests.cs`.

**Produces:**
- `record Trecho(TimeSpan Inicio, TimeSpan Fim)`, `record Fala(TimeSpan Inicio, string Origem, string Texto)`
- `static class Transcricao`: `IReadOnlyList<Trecho> Juntar(IEnumerable<Trecho>)` (une pausas de até 1 s, no máximo 28 s por trecho), `IEnumerable<Fala> SemRepeticoes(IReadOnlyList<Fala>)` (4 ou mais iguais em sequência viram uma), `string Montar(IEnumerable<Fala>)`.

- [ ] Testes: `Junta_falas_proximas_ate_28_segundos`, `Pausa_longa_separa`, `Repeticao_inventada_vira_uma`, `Repeticao_curta_e_mantida`, `Junta_as_faixas_em_ordem` (`[00:12:31] Microfone: Oi`), `Sem_fala_diz_isso`.
- [ ] RED, GREEN.

### Task 3: Fila e ligação com a gravação

**Files:** Create `src/Gravador.Nucleo/FilaTranscricao.cs`; modify `SessaoEmDisco.cs`, `Montador.cs`, `Coordenador.cs`; test `FilaTranscricaoTests.cs`, `CoordenadorTests.cs`, `MontadorTests.cs`.

**Produces:**
- `record FaixaPronta(string Nome, string Arquivo)`; `class PedidoTranscricao { Pasta, Faixas, Modelo, Detector, Idioma, SoProcessador, Falhas }`
- `class TranscricaoException(string mensagem, bool definitiva)`
- `class FilaTranscricao(string raiz, Func<PedidoTranscricao, bool> preparar, Func<string, PedidoTranscricao, IProgress<int>, CancellationToken, Task> transcrever, Registro) : IAsyncDisposable`: `Adicionar(pasta, faixas)`, `Continuar()`, `int? Progresso`, `Task AguardarAsync()`, eventos `Mudou`, `Aviso`, `Pronta`.
- `DadosSessao.Transcrever`; `Montador(string ffmpeg, Action<string, IReadOnlyList<FaixaPronta>>? transcrever = null)`, chamado depois de publicar e antes de excluir a sessão.
- `Coordenador`: parâmetro opcional `Func<bool>? modeloPronto`, `bool Transcrever`, `Task MarcarTranscreverAsync(bool)`.

Um pedido por vez. Falha com a placa de vídeo repete só com o processador. Três falhas encerram a pendência, com aviso.

- [ ] Testes da fila: `Transcreve_e_esquece_o_pedido`, `Pendencia_continua_depois_de_reabrir`, `Falha_na_placa_tenta_o_processador`, `Desiste_depois_de_tres_falhas`, `Pasta_apagada_some_da_fila`, `Sem_modelo_a_pendencia_espera`.
- [ ] Testes do coordenador: `Gravar_e_transcrever_comeca_ligado_sem_mudar_a_escolha`, `Gravacao_manual_segue_e_lembra_a_escolha`, `Sem_modelo_grava_e_avisa`.
- [ ] Teste do montador: `Pede_transcricao_so_quando_ligada`.
- [ ] RED, GREEN.

### Task 4: Motor

**Files:** Create `src/Gravador.Transcricao/{Gravador.Transcricao.csproj,Motor.cs,ProcessoTranscricao.cs}`; modify `Gravador.slnx`, `Gravador.App.csproj`, `Programa.cs`; test `tests/Gravador.Transcricao.Tests`.

**Produces:**
- `static class Motor { Task TranscreverAsync(PedidoTranscricao, string ffmpeg, Action<int> progresso) }`: escreve `transcricao.txt` só ao fim.
- `static class ProcessoTranscricao`: `int Executar(string arquivoPedido, string ffmpeg)` no processo filho; `Task IniciarAsync(string executavel, string arquivoPedido, IProgress<int>, CancellationToken)` no principal. O filho fecha se o principal morrer, e roda com prioridade baixa.

Só as DLLs de Windows x64 vão para a saída. O teste real usa `GRAVADOR_MODELOS`; sem ele, é ignorado.

- [ ] Teste: `Transcreve_fala_em_portugues_e_marca_o_horario`.
- [ ] RED, GREEN.

### Task 5: Telas e uso

**Files:** Modify `Controle.cs`, `JanelaPrincipal.xaml(.cs)`, `JanelaConfiguracoes.xaml(.cs)`, `docs/uso-e-desenvolvimento.md`, `tests/ponta-a-ponta.ps1`.

- [ ] Caixa Transcrever na tela principal; situação "Transcrevendo: 43%" em espera.
- [ ] Seção Transcrição em Configurações, com Baixar, progresso e Cancelar. O download continua com a janela fechada.
- [ ] Conferir as duas telas por imagem, com `--dados` em pasta temporária.
- [ ] Compilar, rodar todos os testes e a ponta a ponta, atualizar o guia.
