# Gravador 2.0: projeto

Data: 22/12/2026. Situação: aprovado pelo Vitor em 22/12/2026.

Marcação usada: **[Vitor]** é decisão dele. **[Proposta]** é escolha nossa, que ele pode corrigir.

## 1. Intenção e motivo

Aplicativo de Windows, de uso pessoal, que grava reuniões do Teams e de outros programas: som, transcrição e, quando necessário, vídeo.

Motivos para refazer em vez de evoluir o [Gravador 1.0](https://github.com/vitorpadovan/Gravador) **[Vitor]**:

- quer desempenho melhor;
- os arquivos do 1.0 ficam bagunçados;
- às vezes ele não faz o papel direito;
- quer gravar vídeo sem precisar abrir o OBS.

## 2. Objetivos

1. Perceber sozinho que um programa escolhido começou a usar o microfone e abrir ou gravar.
2. Entregar cada gravação em uma única pasta, sem subpastas.
3. Gravar um arquivo com várias tracks e também um arquivo isolado por dispositivo.
4. Transcrever ao vivo com Deepgram ou Whisper.
5. Gravar em vídeo a janela escolhida, quando ligado.
6. Gastar o mínimo enquanto espera.
7. Gerar instalador e releases no GitHub, com versão calculada pelo GitVersion.

## 3. Fora do escopo

- Modelo LFM3 e resumo por IA.
- Modelo Parakeet v3. Fica para depois, se vencer o Whisper em um teste com reunião em português.
- Silenciar uma fonte só na gravação. **[Proposta]**
- Palavras-chave e busca em reuniões. Fica para depois.
- Edição de vídeo, cenas, transmissão ao vivo ou câmera.
- Identificar falantes pelo nome.
- Importar gravações ou configurações do 1.0. **[Proposta]**

## 4. O que seria fracasso, mesmo funcionando

- Perder ou cortar uma reunião em andamento.
- Espalhar uma gravação por várias pastas ou deixar temporários para trás.
- Ficar pesado enquanto não grava.
- Encher a tela de controles.
- Gravar a saída de som errada sem avisar.

## 5. Restrições

- Windows 11, 64 bits. A máquina de referência tem uma RTX 3060 Laptop com 6 GB.
- Interface e documentos em português.
- O áudio só sai da máquina quando o Deepgram está selecionado e transcrevendo.
- Títulos de reuniões, falas e chaves nunca vão para o registro (log).
- FFmpeg vai junto com o aplicativo. O usuário não instala nada à parte.

## 6. Caminhos considerados

| Caminho | A favor | Contra |
|---|---|---|
| **A. .NET 11 + FFmpeg embutido (escolhido)** | Leve em espera, uma linguagem, vídeo comprimido pela placa de vídeo | Sincronizar som e vídeo é responsabilidade nossa; a captura de janela do FFmpeg é recente |
| B. .NET 11 + motor do OBS | Tracks, janela e som por aplicativo prontos | Mais pesado, integração difícil, licença GPL na distribuição |
| C. Electron | Tela fácil de estilizar | Mantém um navegador na memória e ainda exige código nativo para o áudio |

O Vitor escolheu a A em 22/12/2026. O motivo é desempenho.

## 7. Comportamento

### 7.1 Espera

- Um único programa, com ícone perto do relógio. Inicia com o Windows, sem abrir janela. **[Vitor aceitou, no lugar de um serviço do Windows]**
- Observa quais programas usam o microfone. Prefere avisos do Windows; se não forem confiáveis, consulta em intervalos curtos.
- Menu do ícone: Abrir, Transcrever de novo, Configurações, Sair. Abrir o programa de novo mostra a instância existente.
- Fechar a janela não encerra o programa nem uma gravação em andamento.

### 7.2 Início

- A configuração tem uma lista de programas. O usuário adiciona a partir dos que estão abertos ou já usaram o microfone.
- Cada programa tem uma ação: **só abrir** ou **gravar e transcrever**. **[Vitor: depende do programa]**
- Programas fora da lista são ignorados.
- O Teams já vem na lista como "gravar e transcrever". **[Proposta]**
- Também é possível iniciar manualmente, sem reunião.
- Toda gravação é guardada, mesmo muito curta. O usuário apaga as que não quiser. **[Vitor]**
- Se já houver uma gravação, um novo programa usando o microfone não inicia outra nem altera a atual. Quando ela terminar, se um programa da lista ainda estiver usando o microfone, a ação dele é executada nesse momento. A exceção é o programa cuja gravação o usuário acabou de parar ou descartar: ele só dispara de novo depois de soltar o microfone. **[Proposta]**

### 7.3 Fim

- O fim é marcado quando o programa que iniciou a gravação solta o microfone.
- Há uma espera de 15 segundos, ajustável. **[Proposta]** A tela mostra "Reunião encerrada, finalizando" e a captura continua por segurança.
- Se o mesmo programa voltar ao microfone na espera, a gravação segue sem corte.
- Se não voltar, o arquivo final termina no instante marcado. O trecho da espera é descartado do áudio, do vídeo e da transcrição.
- Se um programa solta o microfone ao ficar mudo, a regra muda para ele: só há fim quando ele também fechar a reprodução de som ou quando a janela da reunião fechar. Silêncio, sozinho, nunca encerra. O teste inicial (seção 10) define qual sinal vale para o Teams.
- Na dúvida, grava a mais: cortar uma reunião é pior do que sobrar um trecho no fim. **[Proposta]**
- Gravação iniciada manualmente só para manualmente.

### 7.4 Janela e pasta

- O usuário escolhe, em uma lista de janelas abertas, a janela da reunião. O título dela dá nome à pasta, e ela é a janela gravada no vídeo. **[Vitor]**
- Se um título cadastrado para seleção automática aparecer, a janela é escolhida sozinha. Se houver uma única janela candidata do programa que disparou, ela também é escolhida. **[Proposta]**
- A janela pode ser trocada durante a gravação. A pasta recebe o nome da última escolhida quando tudo termina de ser escrito.
- Sem janela escolhida, o nome usa o programa ou "Gravação".
- Do título do Teams são removidos a organização, a conta e "Microsoft Teams". Caracteres inválidos são trocados.

### 7.5 Arquivos

Uma pasta por gravação, direto na pasta base (padrão `Vídeos\Gravador` **[Proposta]**):

```
2026-12-22 14-00 Daily do time\
  gravacao.mkv        vídeo (se ligado) + tracks
  microfone.flac
  teams.flac
  transcricao.txt     só se houve transcrição
```

- `gravacao.mkv`: a track 1 é a mistura, para players comuns. As demais são uma por dispositivo, com o nome dele.
- Um FLAC por dispositivo, com o mesmo conteúdo da track correspondente.
- Todos os arquivos começam no mesmo instante e têm a mesma duração. Silêncio é preenchido, pois o Windows pode não entregar som quando nada toca.
- Se o nome da pasta existir, acrescenta " (2)". Nunca sobrescreve.
- Temporários ficam em uma área própria do aplicativo e somem após o sucesso.

### 7.6 Dispositivos

- A lista mostra microfones, saídas de som e a opção **som só do aplicativo** (padrão para o programa que disparou). **[Vitor quer; ser padrão é proposta]**
- Cada item marcado vira uma track. O padrão são dois itens automáticos: **microfone do programa** e **som do programa**.
- Os itens automáticos seguem o programa: se o Teams passar para um headset no meio da reunião, a gravação passa junto, na mesma track e no mesmo arquivo. Um dispositivo escolhido à mão fica fixo. **[Proposta]**
- Assim, música do Spotify toca, mas não entra na gravação.
- Se a captura por aplicativo falhar, passa a gravar a saída de som que o programa está usando e avisa na tela.
- Cada dispositivo tem um medidor de som.
- É possível trocar, marcar ou desmarcar dispositivos sem parar. Um dispositivo adicionado no meio tem silêncio antes; um removido, silêncio depois.
- Se um dispositivo desconectar, os demais continuam e a tela avisa. Se ele voltar, a captura é retomada na mesma track. Fones Bluetooth têm uma tolerância maior antes do aviso, pois caem e voltam. **[Vitor]**

### 7.7 Controles

- Gravar, pausar/continuar, parar e descartar. O tempo pausado não entra em nenhum arquivo.
- Descartar pede confirmação, com "Não" como padrão, e apaga a gravação inteira.

### 7.8 Transcrição

- **Deepgram Nova-3**: português, com Falante 1, Falante 2. A chave é protegida pelo Windows para o usuário atual.
- **Whisper large-v3 compactado**: local, idioma fixo em português, usando a placa de vídeo. O modelo, de cerca de 1 GB, é baixado na primeira escolha, com progresso e verificação.
- Um botão **Transcrever** na tela liga ou desliga a transcrição, antes ou durante a gravação. Ele lembra a última escolha e vale para gravações manuais e para as iniciadas depois de "só abrir". **[Vitor]**
- A ação "gravar e transcrever" sempre começa transcrevendo, sem mudar a escolha lembrada. O botão permite desligar naquela reunião. **[Proposta]**
- Trechos gravados com a transcrição desligada não são transcritos nem enviados depois. **[Proposta]**
- O modelo padrão é o último escolhido. Sem chave nem modelo baixado, grava sem transcrever e avisa.
- Cada track isolada é transcrita separadamente. Um único `transcricao.txt` junta as falas em ordem: `[00:12:31] Microfone: ...` ou `[00:12:35] Teams, Falante 2: ...`. **[Proposta]**
- Para o Whisper, a fala é detectada antes: o áudio é cortado nas pausas, não em blocos fixos, e o silêncio não é enviado. **[Vitor]**
- Um filtro leve remove repetições em sequência inventadas pelo Whisper. Na dúvida, mantém o texto. **[Vitor]**
- **Transcrever de novo**, no menu do ícone: o usuário escolhe a pasta de uma gravação pronta e o modelo. **[Vitor]** O texto antigo só é substituído quando o novo termina com sucesso. Com o Deepgram, a tela avisa que o áudio será enviado. **[Proposta]**
- Só texto final entra no arquivo. O provisório aparece apenas na tela.
- Falha ou atraso na transcrição nunca para a gravação. Os trechos que faltaram são completados depois, a partir do áudio salvo e com o mesmo modelo. A pasta fica pronta sem esperar por isso, e a pendência continua após reiniciar o programa. Se não for possível completar, o texto marca o trecho que falta. **[Proposta]**

### 7.9 Vídeo

- Um botão liga o vídeo, antes ou durante a gravação. Vem desligado. **[Vitor: "quando necessário"]**
- Grava só a janela escolhida, a 30 quadros por segundo, comprimida pela placa de vídeo quando houver. **[Proposta]**
- Ligado no meio, o vídeo começa nesse ponto da linha do tempo; antes dele, a imagem é preta.
- Janela fechada ou minimizada: mantém a última imagem e o som continua.
- Falha no vídeo nunca derruba o áudio.

### 7.10 Queda do programa ou do PC

- Os dados são gravados em disco continuamente, em formato que resiste a interrupção.
- Ao abrir, o programa encontra gravações incompletas, finaliza o que for possível e avisa. Se falhar, preserva os temporários e mostra onde estão.
- Perda aceitável: os últimos segundos.

## 8. Tela

A mais minimalista possível **[Vitor]**. Uma janela pequena:

```
┌──────────────────────────────────────┐
│ ● 00:12:31    Ⅱ   ■   🗑             │
│ ☑ Transcrever   ☐ Vídeo              │
│ Janela: Daily do time              ▾ │
│ ☑ Microfone Realtek      ▮▮▮▮▯▯▯     │
│ ☑ Som do Teams           ▮▮▯▯▯▯▯     │
│ ▸ Transcrição                        │
└──────────────────────────────────────┘
```

A transcrição se expande. O resto fica em Configurações: programas, títulos automáticos, pasta base, modelo e chave do Deepgram, chave de atualização, espera do fim e iniciar com o Windows. Segue o tema claro ou escuro do Windows.

## 9. Partes

| Parte | Responsabilidade |
|---|---|
| Vigia do microfone | Informa quando cada programa começa e para de usar o microfone |
| Regra da reunião | Decide abrir, gravar, esperar ou encerrar; não toca em áudio |
| Captura de áudio | Uma fonte por dispositivo ou aplicativo, em um relógio comum |
| Captura de vídeo | Grava a janela; pode ser trocada sem afetar o resto |
| Montagem | Usa o FFmpeg para cortar, misturar e gerar os arquivos finais |
| Transcrição | Recebe cópia do áudio; Deepgram e Whisper atrás do mesmo contrato |
| Pastas | Nome, temporários, movimentação e recuperação |
| Tela e ícone | Mostram o estado e enviam comandos |

O [Meetily](https://github.com/Zackriya-Solutions/meetily) (licença MIT) serve de referência para detecção de fala e filtro de repetições. Trechos adaptados mantêm o aviso de autoria. No Windows, o Whisper usa Vulkan, sem o pacote CUDA.

A regra da reunião, os nomes de pastas e a linha do tempo devem ser testáveis sem microfone nem Teams. O código do 1.0 serve de referência, principalmente o preenchimento de silêncio, a limpeza de títulos e a integração com Deepgram e Whisper.

## 10. Ordem de entrega

**0. Teste curto, descartável.** Responde, antes de construir:
   - O Teams solta o microfone no mudo? Quanto demora para soltar ao sair?
   - Os avisos do Windows funcionam para programas de terceiros?
   - O som só do Teams é captado, dado que ele usa vários processos?
   - O FFmpeg grava uma janela com a placa de vídeo, em sincronia com o áudio?

Se um teste falhar, troca-se só a peça afetada. Se isso mudar o comportamento descrito aqui, a decisão volta para o Vitor.

1. **Detecção, áudio, pastas e recuperação**, com a tela básica. Já substitui o uso diário do 1.0 sem transcrição.
2. **Transcrição.**
3. **Vídeo.**
4. **Instalador e releases.**

## 11. Instalador e versões

- Um script local gera o instalador. **[Vitor]**
- Um push na branch principal roda os testes, calcula a versão com GitVersion, cria a tag e publica o instalador nas Releases do GitHub. **[Vitor]**
- Mensagens `feat`, `fix` e com `!` definem o incremento, como no 1.0.
- O repositório é **privado**. **[Vitor]** Para consultar e baixar versões, cada PC guarda uma chave de acesso do GitHub, só de leitura e só desse repositório, protegida pelo Windows. Ela é informada em Configurações e nunca vai no instalador, no código ou no registro. Sem chave, ou com ela vencida, tudo funciona, menos a atualização, e a tela de Configurações avisa. **[Proposta]**
- O 2.0 usa um repositório próprio, sem as tags do 1.0, e começa na versão 2.0.0. **[Proposta]**
- O aplicativo avisa que há versão nova e só atualiza quando o usuário clica, nunca durante uma gravação. **[Proposta]**
- O instalador é por usuário, sem pedir administrador. Sem assinatura digital, o Windows pode exibir um alerta na instalação. **[Proposta]**
- Ferramenta prevista: Velopack.

## 12. Como saber que deu certo

- Entrar em uma reunião do Teams inicia a gravação em até 3 segundos.
- Ao sair, o arquivo termina a no máximo 2 segundos do fim real.
- Uma reunião de 1 hora, com mudo, troca de dispositivo e janela minimizada, sai inteira.
- Som e vídeo ficam alinhados a menos de 100 ms após 1 hora.
- Em espera, o uso de processador fica perto de zero e a memória abaixo de 150 MB.
- Encerrar o programa à força durante uma gravação perde só os últimos segundos.
- Cada gravação deixa uma pasta e nenhum temporário.

Os números são **[Proposta]**.

## 13. Fica com quem construir

Bibliotecas, organização interna do código, formato dos temporários, parâmetros de compressão, detalhes visuais e estratégia de testes, respeitando o que está acima.
