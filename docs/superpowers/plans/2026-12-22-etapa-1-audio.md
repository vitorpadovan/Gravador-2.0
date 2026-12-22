# Etapa 1: detecção, áudio, pastas e recuperação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** aplicativo de bandeja que percebe o microfone em uso, grava cada fonte em sua track e entrega uma pasta limpa por gravação.

**Architecture:** `Gravador.Nucleo` tem as regras e a gravação em disco, sem Windows nem tela. `Gravador.Windows` implementa captura, vigia e janelas. `Gravador.App` é a tela WPF. Durante a gravação cada track é PCM contínuo em disco; ao parar, o FFmpeg gera os arquivos finais.

**Tech Stack:** .NET 11, WPF, NAudio.Wasapi 3.4.0, FFmpeg 8.1 (LGPL), xunit.v3.

**Spec:** `docs/superpowers/specs/2026-12-22-gravador-2-design.md`

As etapas 2 (transcrição), 3 (vídeo) e 4 (instalador) terão planos próprios. Nesta etapa, "gravar e transcrever" apenas grava, e a tela não mostra Transcrever nem Vídeo.

## Resultado da etapa 0 (22/12/2026)

- Som só do aplicativo: funciona. Tom do processo-alvo 9,0e-3; do outro processo, 1,8e-6. Os pacotes trazem horário do Windows (QPC, em unidades de 100 ns).
- Avisos de sessão de outros programas: funcionam. Ativa e inativa chegam na hora. `AudioSessionControl` não tem construtor público: ao receber `OnSessionCreated`, chamar `RefreshSessions` e assinar as sessões novas.
- `gfxcapture` + `h264_nvenc`: funciona. Minimizada, a janela para de gerar quadros; fechada, o filtro termina. A etapa 3 precisa preencher esses intervalos.
- Pendente: Teams no mudo e ao sair. Até medir, o Teams usa o sinal conservador `MicrofoneESom`.

## Global Constraints

- Windows 11, 64 bits; interface e documentos em português.
- Títulos de reuniões, falas e chaves nunca vão para o registro.
- FFmpeg vai junto com o aplicativo.
- Pasta base padrão: `Vídeos\Gravador`. Dados do aplicativo: `%LOCALAPPDATA%\Gravador2`.
- Espera do fim: 15 s, ajustável. Início em até 3 s; fim a até 2 s do real; espera abaixo de 150 MB.
- Uma pasta por gravação, sem subpastas; nunca sobrescrever.
- Áudio interno: 48 kHz, estéreo, 24 bits. FLAC de 24 bits na saída.

## Review Focus

1. **PC suspende durante a gravação:** o tempo suspenso não vira horas de silêncio; a gravação continua ao voltar. (Tarefa 1)
2. **Pasta base indisponível ou disco cheio ao salvar:** nada é perdido; a sessão fica guardada e é tentada de novo ao abrir. (Tarefa 4)
3. **Usuário para a gravação com a reunião ainda aberta:** não recomeça sozinha. (Tarefa 2)
4. **Reuniões coladas:** a segunda começa enquanto a primeira ainda está sendo salva. (Tarefa 7)
5. **Nenhum som na saída por muito tempo:** a track tem a duração total e segue alinhada. (Tarefa 1)

---

### Task 1: Linha do tempo e trilha em disco

**Files:** Create `Gravador.slnx`, `Directory.Build.props`, `src/Gravador.Nucleo/{Pcm,RelogioGravacao,Trilha}.cs`, `tests/Gravador.Nucleo.Tests/{RelogioGravacaoTests,TrilhaTests}.cs`; modify `.gitignore`.

**Interfaces — Produces:**
- `static class Pcm { const int Taxa = 48000; const int Canais = 2; const int BytesPorQuadro = 6; }`
- `sealed class RelogioGravacao { void Iniciar(TimeSpan t); void Pausar(TimeSpan t); void Retomar(TimeSpan t); bool Gravando(TimeSpan t); long QuadroEm(TimeSpan t); }` — `t` é o relógio do Windows. `QuadroEm` aceita instantes passados e desconta as pausas.
- `sealed class Trilha(string arquivo) : IDisposable { long Quadros; void Escrever(ReadOnlySpan<float> estereo, long quadroInicial); void Finalizar(long quadros); void Descarregar(); }` — lacuna ou sobreposição acima de 40 ms é corrigida; abaixo disso, os blocos são emendados. `Finalizar` completa com silêncio ou corta.

- [ ] Testes: `Desconta_pausas`, `Quadro_de_instante_anterior_a_uma_pausa_nao_muda`, `Suspensao_do_pc_tratada_como_pausa_nao_gera_silencio`, `Emenda_blocos_com_variacao_menor_que_40ms`, `Preenche_lacuna_com_silencio`, `Ignora_trecho_sobreposto`, `Finalizar_completa_trilha_que_nunca_recebeu_som`, `Finalizar_corta_a_sobra`, `Satura_amostras_fora_da_faixa`.
- [ ] Ver falhar, implementar, ver passar: `dotnet test --project tests/Gravador.Nucleo.Tests`. Commit.

### Task 2: Regra da reunião

**Files:** Create `src/Gravador.Nucleo/RegraReuniao.cs`; test `RegraReuniaoTests.cs`.

**Interfaces — Produces:**
- `enum AcaoPrograma { SoAbrir, GravarETranscrever }`, `enum SinalDeFim { Microfone, MicrofoneESom }`
- `record ProgramaMonitorado(string Id, string Nome, AcaoPrograma Acao, SinalDeFim Sinal)` — `Id` é o executável em minúsculas, ex.: `ms-teams.exe`.
- `record UsoDeAudio(string ProgramaId, bool Microfone, bool Som)`
- `abstract record Comando` com `Abrir(string ProgramaId)`, `Gravar(string ProgramaId)`, `Encerrando(TimeSpan Marcado)`, `Continuar`, `Finalizar(TimeSpan Marcado)`.
- `sealed class RegraReuniao { RegraReuniao(IReadOnlyList<ProgramaMonitorado>, TimeSpan espera); IReadOnlyList<Comando> Atualizar(TimeSpan agora, IReadOnlyCollection<UsoDeAudio> usos, bool janelaFechada = false); void GravacaoManualIniciada(); void GravacaoParada(); }`

- [ ] Testes: `Grava_quando_programa_da_lista_usa_o_microfone`, `So_abre_uma_vez_por_uso`, `Ignora_programa_fora_da_lista`, `Marca_o_fim_no_instante_em_que_solta_o_microfone`, `Volta_do_microfone_na_espera_continua`, `Finaliza_apos_15_segundos_com_o_instante_marcado`, `No_mudo_com_som_aberto_nao_encerra`, `No_mudo_encerra_quando_a_janela_fecha`, `Segundo_programa_nao_interrompe_e_comeca_depois`, `Parada_pelo_usuario_nao_recomeca_ate_soltar_o_microfone`, `Gravacao_manual_nao_encerra_sozinha`.
- [ ] RED, GREEN, commit.

### Task 3: Nome da pasta e publicação

**Files:** Create `src/Gravador.Nucleo/{NomePasta,Publicacao}.cs`; tests correspondentes.

**Interfaces — Produces:**
- `static class NomePasta { string LimparTitulo(string titulo); string Criar(DateTimeOffset inicio, string? titulo, string? programa); string NomeArquivo(string nome); }` — formato `yyyy-MM-dd HH-mm Título`; título com até 80 caracteres; sem título usa o programa ou `Gravação`.
- `static class Publicacao { string Publicar(string origem, string pastaBase, string nome); }` — acrescenta ` (2)`; entre discos, copia e só então renomeia; em falha, a origem fica intacta.

- [ ] Testes: `Remove_organizacao_conta_e_sufixo_do_Teams`, `Mantem_barra_de_titulo_que_nao_e_do_Teams`, `Troca_caracteres_invalidos`, `Usa_programa_sem_titulo`, `Limita_o_tamanho`, `Nao_termina_em_ponto_ou_espaco`, `Publica_sem_sobrescrever`, `Falha_preserva_a_origem`.
- [ ] RED, GREEN, commit.

### Task 4: Sessão em disco, montagem e recuperação

**Files:** Create `src/Gravador.Nucleo/{SessaoEmDisco,Montador}.cs`, `ferramentas/obter-ffmpeg.ps1`; tests `MontadorTests.cs`.

**Interfaces — Produces:**
- `sealed class SessaoEmDisco { static SessaoEmDisco Criar(string raiz, DateTimeOffset inicio, string pastaBase); static IReadOnlyList<SessaoEmDisco> Pendentes(string raiz); string Pasta; DadosSessao Dados; string NovaFaixa(string nome); void Salvar(); void Excluir(); }` — `DadosSessao`: início, pasta base, título, programa, faixas (nome e arquivo).
- `sealed class Montador(string ffmpeg) { Task<string> MontarAsync(SessaoEmDisco sessao); }` — devolve a pasta final e exclui a sessão só após o sucesso.
- MKV: track 1 `Mistura` (`amix normalize=0` + `alimiter=limit=0.95:level=false:latency=1`), depois uma por faixa com o nome; um FLAC por faixa.

- [ ] Testes com o FFmpeg real: `Gera_mkv_com_mistura_e_uma_track_por_faixa`, `Todos_os_arquivos_tem_a_mesma_duracao`, `Faixas_com_mesmo_nome_nao_se_sobrescrevem`, `Recupera_sessao_interrompida_com_trilhas_desiguais`, `Falha_ao_salvar_mantem_a_sessao_pendente`, `Sucesso_nao_deixa_temporarios`.
- [ ] RED, GREEN, commit.

### Task 5: Gravação com troca de fontes

**Files:** Create `src/Gravador.Nucleo/{Fontes,Gravacao}.cs`; test `GravacaoTests.cs` com fontes simuladas.

**Interfaces — Produces:**
- `enum TipoOrigem { MicrofoneDoPrograma, SomDoPrograma, Microfone, Saida }`, `record OrigemAudio(TipoOrigem Tipo, string? DispositivoId = null, string? Nome = null)`, `record ProgramaAlvo(string Id, string Nome)`
- `interface IFonteAudio : IAsyncDisposable { event BlocoRecebido? Bloco; event Action<Exception?>? Interrompida; void Iniciar(); }`, `delegate void BlocoRecebido(ReadOnlySpan<float> estereo, TimeSpan instante)`
- `interface IFabricaFontes { string? Chave(OrigemAudio o, ProgramaAlvo? alvo); string Nome(OrigemAudio o, ProgramaAlvo? alvo); TimeSpan Tolerancia(OrigemAudio o, ProgramaAlvo? alvo); Task<IFonteAudio> CriarAsync(OrigemAudio o, ProgramaAlvo? alvo); }` — `Chave` identifica o dispositivo atual; `null` significa desconhecido e não provoca troca.
- `sealed class Gravacao : IAsyncDisposable { IReadOnlyList<Faixa> Faixas; Task IniciarAsync(IEnumerable<OrigemAudio>); Task MarcarAsync(OrigemAudio); Task DesmarcarAsync(OrigemAudio); Task AtualizarFontesAsync(); void Pausar(); void Retomar(); TimeSpan Decorrido; Task EncerrarAsync(TimeSpan? marcado); event Action<string>? Aviso; }`
- `AtualizarFontesAsync` é chamado a cada aviso do vigia e a cada 2 s: troca fontes cuja chave mudou e reabre as interrompidas.

- [ ] Testes: `Troca_de_dispositivo_continua_na_mesma_faixa`, `Fonte_nova_que_falha_mantem_a_anterior`, `Dispositivo_desconectado_nao_para_os_demais`, `Dispositivo_que_volta_retoma_a_mesma_faixa`, `So_avisa_apos_a_tolerancia`, `Faixa_adicionada_no_meio_tem_silencio_antes`, `Pausa_nao_entra_nos_arquivos`, `Encerrar_corta_no_instante_marcado`, `Falha_de_uma_fonte_no_inicio_grava_as_outras`.
- [ ] RED, GREEN, commit.

### Task 6: Integração com o Windows

**Files:** Create `src/Gravador.Windows/{FonteWasapi,FabricaFontes,VigiaAudio,Processos,Janelas,Energia}.cs`; tests `tests/Gravador.Windows.Tests`.

**Interfaces — Produces:**
- `sealed class ArvoreProcessos { string? Resolver(uint pid, IReadOnlySet<string> programas); uint? Raiz(string programa); }` — sobe pelos processos pais, pois o Teams e o WhatsApp usam `msedgewebview2.exe`.
- `sealed class VigiaAudio : IDisposable { event Action? Mudou; IReadOnlyList<SessaoAudio> Consultar(); }` — avisos do Windows mais conferência a cada 5 s.
- `FabricaFontes : IFabricaFontes` — `SomDoPrograma` usa loopback por processo; se falhar, usa a saída em uso pelo programa e avisa.
- `static class Janelas { IReadOnlyList<JanelaAberta> Listar(); bool Existe(nint) }`, `record JanelaAberta(nint Id, uint Pid, string ProgramaId, string Titulo)`

- [ ] Testes: `Resolve_processo_filho_para_o_programa_da_lista`, `Nao_entra_em_ciclo_de_processos`, `Pai_mais_novo_que_o_filho_nao_e_pai`, e, com som real, `Capta_so_o_som_do_programa_alvo`, `Avisa_quando_outro_processo_abre_e_solta_o_microfone`.
- [ ] RED, GREEN, commit.

### Task 7: Coordenador e configuração

**Files:** Create `src/Gravador.Nucleo/{Coordenador,Configuracao,Registro}.cs`; tests correspondentes.

**Interfaces — Produces:**
- `Configuracao` em JSON; arquivo inválido é guardado como `.invalido` e volta ao padrão. Padrão: Teams com `GravarETranscrever` e `MicrofoneESom`; itens `MicrofoneDoPrograma` e `SomDoPrograma`.
- `sealed class Coordenador : IAsyncDisposable` com `Estado` (`Esperando`, `Gravando`, `Pausado`, `Encerrando`), `GravarAsync`, `PausarOuContinuarAsync`, `PararAsync`, `DescartarAsync`, `EscolherJanela`, `AtualizarAsync`, `RecuperarAsync`, `SuspenderAsync`, `AcordarAsync`, eventos `Mudou`, `AbrirTela`, `Aviso`.
- Comandos são executados um por vez. A montagem roda em segundo plano, e o estado volta a `Esperando` na hora.

- [ ] Testes: `Reuniao_completa_gera_uma_pasta`, `Segunda_reuniao_comeca_durante_a_montagem_da_primeira`, `Descartar_nao_deixa_nada`, `Janela_unica_do_programa_da_nome_a_pasta`, `Titulo_cadastrado_escolhe_a_janela`, `Ultima_janela_escolhida_vale`, `Configuracao_invalida_volta_ao_padrao_e_guarda_o_arquivo`, `Registro_nao_contem_titulo`.
- [ ] RED, GREEN, commit.

### Task 8: Tela, bandeja e configurações

**Files:** Create `src/Gravador.App/*`.

- Janela pequena conforme a seção 8 da spec; medidores só funcionam com a janela visível. Fechar esconde.
- Bandeja: Abrir, Configurações, Sair. Sair durante a gravação pergunta e salva antes.
- Uma instância; a segunda abre a primeira. `--bandeja` inicia sem janela. Início com o Windows por `HKCU\...\Run`.
- Suspender o PC pausa e retomar continua. Durante a gravação, o PC não suspende por inatividade.

- [ ] Compilar sem avisos, abrir, capturar a tela e conferir. Commit.

### Task 9: Verificação de ponta a ponta

- [ ] Reunião simulada: um processo de teste cadastrado usa o microfone e toca um tom. Conferir início em até 3 s, fim a até 2 s, uma pasta e nenhum temporário.
- [ ] Encerrar o programa à força durante a gravação, reabrir e conferir a recuperação.
- [ ] Medir memória e processador em espera.
- [ ] README com uso e desenvolvimento. Commit.
