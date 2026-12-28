# Relatório de testes

## 0.1.0-beta.39

Publicada em 28/12/2026, Safe Build, 17 de 17 partes aprovadas, 11 min 57 s.

- **Causa do brilho forte e em faixas:** as cores dos prints do dono coincidem com a mistura em luz linear (previsto 122, 92 e 61; medido 125, 94 e 62). A luz passou para dentro do fundo quase opaco do menu.
- **Brilho:** o teste do núcleo reprova sequências compridas do mesmo tom e degraus entre colunas. Nas fotos clareadas dos dois Windows não há faixas visíveis.
- **Ícones:** SVG, WebP, ICO, JPG e PNG aceitos, com proporção e transparência conferidas ponto a ponto; arquivo que não é imagem recusado; original apagado sem perder a troca; restaurar apaga a cópia e devolve a luz.
- **SVG:** programas, endereços da internet, arquivos locais e entidades em cascata são retirados ou recusados.
- **Não verificado:** a aparência do brilho no monitor do usuário e a permanência do ícone depois de reiniciar o computador dele.

## 0.1.0-beta.38

Publicada em 28/12/2026, Fast Build, 6 de 6 partes aprovadas, 7 min 28 s.

- **Brilho dos jogos:** opacidade de 0,32 para 0,12. No print do dono, a luz ao lado do ícone do Roblox somava 70 níveis de azul, contra 30 na imagem de referência.
- **Não verificado:** o resultado no monitor do usuário, onde as cores aparecem mais fortes do que nas máquinas de teste.

## 0.1.0-beta.37

Publicada em 28/12/2026, Smart Build, 7 de 7 partes aprovadas, 6 min 58 s.

- **Fixados:** a primeira linha tem cinco ícones e vai até o fim da área.
- **Brilho dos jogos:** mais fraco e mais largo, comparado por simulação com a imagem de referência e com o print do dono.
- **Primeira tentativa reprovada:** a área do brilho cobria o botão + dos jogos, que não recebia o clique. Corrigido antes de publicar.
- **Não verificado:** a aparência do brilho com os jogos e o monitor do usuário.

## 0.1.0-beta.36

Publicada em 28/12/2026, Smart Build, 8 de 8 partes aprovadas, 7 min 31 s.

- **Painel conforme a imagem de referência:** colunas alinhadas, jogos embaixo dos fixados, cinco jogos na linha e o sexto alcançado pela roda do mouse, calendário que muda de mês e volta para hoje.
- **Primeira tentativa reprovada:** no Windows 11 ARM, um arraste não começou. A causa provável é o teste ter achado o quadro antigo antes de a tela se atualizar. A ordem das áreas foi corrigida no menu e o teste passou a esperar.
- **Consumo:** escondido, de 0 a 0,04% do processador; com o Painel aberto e chuva no céu, de 3,4% a 5%.
- **Não verificado:** o brilho atrás dos ícones dos jogos do usuário; nas máquinas de teste, a linha foi conferida com programas do Windows.

## 0.1.0-beta.35

Publicada em 28/12/2026, Safe Build, 17 de 17 partes aprovadas, 11 min 41 s.

- **Painel sem quadros:** nenhum programa, jogo ou previsão com fundo próprio, e o texto da previsão na mesma linha do da hora, nas duas máquinas.
- **Vídeo:** uma imagem de teste de 480 x 360, com as faixas pretas do YouTube, apareceu sem elas, na horizontal e com a largura do texto.
- **Consumo:** escondido, 0,04% do processador no Windows Server; com o Painel aberto e chuva no céu, 4,14%.
- **Não verificado:** a miniatura enviada pelo Chrome e a foto da conta do Windows, que as máquinas de teste não têm.

## 0.1.0-beta.34

Publicada em 27/12/2026, Safe Build, 17 de 17 partes aprovadas, 12 min 19 s.

- **Ícones da barra parados:** 4 de 4 nítidos no Windows Server; 5 de 6 no Windows 11 ARM. O que falta é um programa sem identificação própria no Windows, para o qual não há desenho grande.
- **Ícone que o Windows entrega depois:** um programa ainda desconhecido começou sem o desenho grande e ficou nítido em 6 s, sem o mouse, nas duas máquinas. Reproduz a causa provável do Discord, que não existe nas máquinas de teste.
- **Piscada ao abrir:** as rodadas anteriores desta versão reprovaram, com o Tela cheia clareando de 90 para 126 (de 255) por um quadro e o Painel de 91 para 100 por cerca de 200 ms. Com a troca no instante do desenho, a cor dos cinco menus só se aproxima do fim, nas duas máquinas.
- **Trocar ícone:** imagem de 600 x 400 aplicada, original apagada, arquivo que não é imagem recusado e volta ao ícone original sem deixar cópia.
- **Atalho de versão apagada:** o ícone veio do programa da versão mais nova, com pastas de teste.
- **Não verificado:** Discord, Roblox e San Andreas Multiplayer reais.

## 0.1.0-beta.33

GitHub Actions, em 27/12/2026: Windows Server 2025 x64 e Windows 11 ARM. Safe Build, 17 de 17 partes aprovadas, 11 min 24 s do envio à atualização disponível.

- **Ícones parados**: o módulo informou o desenho grande em 4 de 4 programas no x64 e em 5 de 6 no ARM. O programa que falta não foi identificado; o módulo mantém o ícone original quando o desenho não é o mesmo. O primeiro ensaio reprovou: logo ao ligar, nada mudava até o primeiro movimento da barra. O módulo não mudou nisso; o teste passou a abrir e fechar uma janela antes de conferir.
- **Movimento do zoom**: de 6 a 8 imagens diferentes em 700 ms, com 25 a 35 fotos possíveis. As máquinas não têm placa de vídeo, e a foto da tela é o limite da medição. Isso prova que há movimento, não a fluidez.
- **Movimento dos menus**, no x64: de 12 a 15 imagens diferentes em 850 ms. A imagem de cada menu ficou pronta em 9 a 32 ms.
- **Cidade**: o Windows mostrou o pedido de permissão, o teste respondeu Sim, e a cidade foi preenchida em 7,1 s, contando a espera de 6 s do próprio teste.
- **Consumo do Explorador**: até 1% no x64 e 3,5% no ARM passando o mouse; parado, até 0,08%.

**Não verificado**: a fluidez em um monitor de 180 Hz com placa de vídeo, os ícones do Discord e do Claude parados, a cidade real do usuário e a previsão por hora vinda da internet.

## 0.1.0-beta.32

GitHub Actions, em 27/12/2026: Windows Server 2025 x64 e Windows 11 ARM. Safe Build, 17 de 17 partes aprovadas, 12 min 05 s do envio à atualização disponível. Foi a primeira versão publicada sem nenhuma etapa manual.

- Testes automatizados aprovados: 518 do núcleo e 117 do Windows, nenhum reprovado ou ignorado.
- **Barra**: a faixa logo abaixo do ícone teve diferença 0 em 255 com e sem o mouse, nos dois Windows: não há quadro atrás dele. A correção do contorno foi comparada com uma conta independente em 12 imagens, para cada processador.
- **Ícone pequeno**: um ícone de 32 pontos com borda transparente, lido pelo Windows, veio sem moldura, sem contorno claro e do tamanho dos outros.
- **Painel**, com o mouse de verdade: adicionar pelo +, mudar a ordem, passar de um lado para o outro e voltar, desistir com `Esc` e fora das áreas, remover com o botão direito e escolher pela lista. O primeiro ensaio mostrou, nas fotos, uma cópia do ícone presa na tela depois do arraste; foi corrigido e agora é conferido.
- **Abertura**: os cinco menus sobem ao abrir e descem ao fechar, sem voltar atrás em nenhum quadro.
- **Consumo**: escondido, 0,08% do processador no ARM. Com o Painel aberto e chuva no céu, 10,7% no ARM, sem placa de vídeo para ajudar.

**Não verificado**: a previsão por hora vinda da internet (o serviço recusou as consultas deste ambiente por excesso de acessos; a leitura foi testada com o formato documentado), o alerta do Windows, os ícones do CS2 e do San Andreas Multiplayer, as temperaturas e o consumo com placa de vídeo. As máquinas de teste não têm nada disso.

## 0.1.0-beta.31

Novo processo de compilação, testes e publicação, em 27/12/2026. O aplicativo não muda por fora.

| Do começo dos testes à atualização disponível | Tempo |
| --- | --- |
| Beta 29, processo anterior | 27 min 05 s |
| Beta 30, processo anterior | 27 min 42 s |
| Beta 31, Safe Build, com todos os testes | 13 min 00 s |

Os outros dois modos foram medidos em mudanças pequenas de verdade, sem versão nova. É o tempo dos testes; a publicação leva cerca de mais um minuto.

| Modo | Testes |
| --- | --- |
| Fast Build | 4 min 51 s |
| Smart Build, mudança no menu Iniciar | 5 min 52 s |

- **Mesmos testes, em menos tempo**: os registros dos dois processos, no mesmo código, foram comparados. As 101 verificações do Windows Glass em cada Windows, os 616 testes automatizados e as 57 medidas da interface continuam lá. Nenhum foi reprovado ou ignorado na versão publicada.
- **Ensaios sem distribuir**: o primeiro passou em 14 min 55 s. O segundo reprovou por uma medição feita cedo demais, corrigida sem mudar o limite: o processador do Explorador era lido com o Windows ainda carregando. O terceiro passou em 11 min 18 s.
- **O processo anterior continua funcionando**: rodou inteiro com o código novo. Uma parte reprovou, também por medir a altura da barra antes de o Explorador redimensioná-la. A medição foi corrigida e vale para os dois processos.
- **Sem etapa manual**: o commit do Fast Build, com `[publicar]`, chegou sozinho à `main` depois de aprovado.
- **Atualização automática**: a beta 30 encontrou, baixou e comprovou a beta 31 pelo link público.

**Não verificado**: a volta ao processo anterior foi conferida em uma cópia, sem publicar uma versão por ela. A beta 31 mudou os próprios workflows e por isso foi levada à `main` à mão; a primeira versão publicada sem nenhuma etapa manual será a próxima.

## 0.1.0-beta.23

GitHub Actions, em 26/12/2026: Windows Server 2025 x64 e Windows 11 ARM. Release conferido pelo link público: SHA-256 e atestado de origem válidos. As duas máquinas não têm placa de vídeo.

- Testes automatizados aprovados: 437 do núcleo e 110 do Windows, nenhum reprovado ou ignorado. Autoteste da interface, instalador e ciclo do Windows Glass aprovados.
- **Temperatura do processador**: a atualização guardou a autorização de quem já lia a temperatura. O leitor começou sozinho na abertura com o Windows, depois de fechar e abrir e depois de atualizar, sem nenhum pedido. Quem escolheu ser avisado foi respeitado, e desinstalar retirou a autorização. O leitor derrubado de propósito voltou sozinho.
- **Painel igual à barra**: a barra de verdade e o fundo do painel, lidos na tela sobre a mesma imagem em quatro ajustes, tiveram diferença máxima de 2 em 255 nos dois Windows.
- **Custo do desfoque**, com o processador no lugar da placa de vídeo: T9Boost de 0,20% para 0,13%; `dwm.exe` de 10,2% para 13,4%; programa de teste sem limite de quadros de 14.576 para 13.933 FPS. Ligar e desligar o desfoque 30 vezes não deixou objetos abertos.

**Não verificado**: reiniciar um PC de verdade com o aviso do Windows ligado, a temperatura na tela (as máquinas de teste não a informam) e o custo do desfoque em uma placa de vídeo.

## 0.1.0-beta.21

GitHub Actions, em 26/12/2026: Windows Server 2025 x64 e Windows 11 ARM. Release conferido pelo link público: SHA-256 e atestado de origem válidos.

- Testes automatizados aprovados: 415 do núcleo e 110 do Windows, nenhum reprovado ou ignorado. Autoteste da interface e ciclo do Windows Glass aprovados.
- **Reabertura depois de atualizar**: o T9Boost voltou a abrir ao terminar e também quando a atualização falhou, com os direitos comuns do usuário, sem deixar atalho para trás.

**Não verificado**: a atualização em um computador com o aviso do Windows ligado. Nas máquinas de teste ele fica desligado.

## 0.1.0-beta.20

GitHub Actions, em 26/12/2026: Windows Server 2025 x64 e Windows 11 ARM. Release conferido pelo link público: SHA-256 e atestado de origem válidos.

- Testes automatizados aprovados: 415 do núcleo e 110 do Windows, nenhum reprovado ou ignorado. Autoteste da interface e ciclo do Windows Glass aprovados.
- **CS2 Boost**, com um programa de teste de ritmo conhecido no lugar do jogo:
  - o benchmark mediu 50,0 FPS em um programa que roda a 50;
  - a mudança que ajudava foi reconhecida e mantida; a que piorava foi reprovada e desfeita ao fechar o programa;
  - uma queda no meio de um teste foi percebida e a mudança, desfeita;
  - pelo T9Recovery, o arquivo de configuração voltou idêntico ao original.

| Consumo do T9Boost, em duas execuções | Memória | CPU |
| --- | --- | --- |
| Bandeja | 90 MB | 0,1% |
| Página CS2 Boost aberta | 133 e 166 MB | 0,05% |
| Durante o benchmark | não medida | 2% |
| Painel flutuante | 100 MB | até 0,08% |

**Publicação reprovada antes desta**: a beta.19, porque o CS2 Boost descartou um ganho real por uma irregularidade imperceptível. Corrigido no aplicativo.

**Não verificado**: o Counter-Strike 2 de verdade e qualquer ganho nele, a medição detalhada com placa de vídeo, a proteção térmica e o perfil de energia Jogos em uma partida.

## 0.1.0-beta.18

GitHub Actions, em 26/12/2026: Windows Server 2025 x64 e Windows 11 ARM. Release conferido pelo link público: SHA-256 e atestado de origem válidos. O ciclo do Windows Glass passou três vezes seguidas em cada Windows.

- Testes automatizados aprovados: 368 do núcleo e 103 do Windows, nenhum reprovado ou ignorado. O núcleo tinha 421 antes de sair o macOS Experience, com os testes dele.
- **Janelas de pastas**, medidas pela cor na tela com uma janela preta e branca atrás:

| Escolha na barra | Quanto passa do que está atrás | Borda atrás |
| --- | --- | --- |
| Opacidade 45%, sem desfoque | 55% | nítida |
| Opacidade 45%, com desfoque | 44% a 45% | suavizada |
| Opacidade 100%, com e sem desfoque | 0% | não aparece |
| Opacidade 0%, com desfoque | 80% a 83% | suavizada |
| Transparente, em uma pasta aberta depois | 100% | nítida |
| Dock escuro, opacidade 60% | 40% | nítida |
| Glass desativado | 0% | não aparece |

- **Consumo do T9Boost**: na bandeja, 85 a 87 MB e até 0,03% de CPU; na beta.15, 93 MB. Com a janela aberta, 119 MB em duas execuções e 178 MB em uma.
- **Consumo do vidro no Windows**: em [Consumo medido](WINDOWS-GLASS.md#consumo-medido). As pastas com desfoque ao vivo pesam mais ao mover janelas do que na beta.15.

**Publicações reprovadas antes desta**: a beta.16, por um fundo que o Windows não atualizou atrás da pasta e por um aviso interno das listas do aplicativo; a beta.17, porque o console da máquina de testes cobriu a pasta na medição. O aviso das listas foi corrigido no aplicativo; os outros dois, no teste, que agora repete a medição e registra o que estiver na frente.

**Limitação observada**: o Windows às vezes não atualiza o fundo da pasta quando uma janela surge atrás. Em um ensaio com o desfoque, aconteceu 2 vezes em 14 com o T9Boost e 2 em 14 sem o ajuste dele. No Windows 11, foi visto duas vezes com o T9Boost, uma delas sem desfoque, e uma vez sem o ajuste. Ao desativar, o vidro pode levar até 27 segundos para sair do Explorador.

**Não verificado**: placa de vídeo, mais de um monitor, escalas diferentes, CS2 e reinício do computador.

## 0.1.0-beta.15

GitHub Actions, em 26/12/2026: Windows Server 2025 x64 e Windows 11 ARM. Release conferido pelo link público: SHA-256 e atestado de origem válidos.

- Testes automatizados aprovados: 421 do núcleo e 103 do Windows, nenhum reprovado ou ignorado. Autoteste da interface e ciclo do Windows Glass aprovados.
- **macOS Experience**: espaço da barra superior reservado e devolvido, janela maximizada abaixo dela, item do menu do Bloco de Notas acionado e lido de volta, central, tema trocado e desfeito pelo T9Recovery, pesquisa, cantos, ocultação automática, jogo, reinício do Explorador, 12 ciclos sem vazamento e temas exportados e importados. Encerrado à força um processo que reservava o topo da tela, o Windows devolveu o espaço em 0,2 s. A experiência completa ligou em 33,5 s e foi desfeita por inteiro.
- **Barra de tarefas** nos dois Windows: todos os modos, com posição medida, itens ocultos e clique real no relógio. Suspensão para jogos e volta à altura original.
- **Widgets** com mouse e teclado reais: arrastar, bloquear, redimensionar, anotar, `Win+D` repetido, parados quando cobertos, fechados durante um jogo e reinício do Explorador.
- **Cursor**: os seis estilos gravados e lidos de volta, importação, arquivo inválido e restauração exata pelo T9Recovery.

| Consumo do T9Boost | beta.13 | beta.15 |
| --- | --- | --- |
| Abertura | 1,2 s | 0,8 s |
| Janela aberta | 124 MB, 0,1% de CPU | 133 MB, 0,34% |
| Bandeja | 90 MB, 0,03% | 93 MB, 0,07% |
| Bandeja com os widgets do padrão | não existia | 96 MB, 0,08% |
| Bandeja com a barra superior e as leituras | não existia | 107 MB, 0,03% |
| Experiência completa ligada | não existia | 109 MB, 0,16% |

| Interface do Windows com o Glass | Memória, Server 2025 | CPU ao mover uma janela | Memória, Windows 11 ARM | CPU ao mover uma janela |
| --- | --- | --- | --- | --- |
| Original | 255 MB | 7,2% | 375 MB | 7,6% |
| Leve | 334 MB | 20,3% | 477 MB | 30,8% |
| Equilibrado | 342 MB | 15,9% | 494 MB | 14% |
| Intenso | 353 MB | 40,5% | 508 MB | 44,8% |
| Suspenso para um jogo | 392 MB | 5,8% | 509 MB | 14,8% |
| Desativado | 387 MB | 7,2% | 457 MB | 6,4% |

Cada valor é de uma única execução, e a CPU varia bastante entre elas: o Leve saiu mais caro que o Equilibrado. Sem placa de vídeo, essas máquinas desenham o efeito no processador, e os números não servem para prever um computador com placa de vídeo.

**Defeitos encontrados e corrigidos antes de publicar**: os widgets podiam sumir com `Win+D`, o que reprovou a publicação da beta.14, que não saiu; mudar o vidro falhava se outro processo segurasse a configuração; a pesquisa continuava na barra nas versões novas do Windows; o widget do tempo cobria os vizinhos; o campo de atalho aparecia vazio; a memória na bandeja passou da meta de 100 MB.

**Não verificado**: o tamanho do ponteiro na tela. O Windows aceitou 80 pixels, mas continuou informando 32, e a verificação que exigia a mudança foi trocada por uma que só confere o pedido aceito. Também não verificados: uso da placa de vídeo, mais de um monitor, escalas diferentes, Wi-Fi, Bluetooth, volume, brilho, bateria, arquivos na pesquisa (o índice estava desligado na máquina), previsão do tempo com uma cidade real, música com um programa real, CS2, anticheats e volta depois de reiniciar o computador.

## 0.1.0-beta.13

GitHub Actions, em 25/12/2026, nas mesmas máquinas da versão anterior. Release conferido pelo link público: SHA-256 e atestado de origem válidos.

- Testes automatizados aprovados: 309 do núcleo e 100 do Windows, nenhum reprovado ou ignorado. Autoteste da interface e ciclo do Windows Glass aprovados.
- Fan Boost, com controlador simulado só nos testes: curvas, proteção, recusa da placa-mãe, falha de leitura, conflito, suspensão, devolução e retirada de ventoinha durante o Turbo.
- Fan Boost no Windows Server 2025 x64, sem ventoinhas: processo administrativo recusando o hardware, vigia publicado, cancelamento sem alterações, editor de curvas e relatório.
- Página do Fan Boost aberta, sem controle ativo: 128 MB e 0,12% de CPU. CPU Boost: 114 MB. Na bandeja: 90 MB. Na versão anterior: 108 a 113 MB no CPU Boost e 87 MB na bandeja.

**Defeitos encontrados e corrigidos antes de publicar**: a aba nova era montada mesmo escondida; o relatório da sessão saía quase vazio nos primeiros minutos; retirar a última ventoinha, ou uma durante o Turbo, não a soltava.

**Não verificado**: leitura e controle de ventoinhas em uma placa-mãe real, efeito na temperatura, vigia e suspensão com hardware, e o consumo dos processos administrativos com o controle ativo.

## 0.1.0-beta.12

GitHub Actions, em 25/12/2026, nas mesmas máquinas da versão anterior. Release conferido pelo link público: SHA-256 e atestado de origem válidos.

- Testes automatizados aprovados: 270 do núcleo e 90 do Windows, nenhum reprovado ou ignorado. Autoteste da interface e ciclo do Windows Glass aprovados.
- CPU Boost no Windows Server 2025 x64: plano de energia real copiado, ativado, lido de volta, restaurado e apagado; perfis Eco e Jogos, desfazer, restauração pelo T9Recovery, benchmark, cancelamento e recusa do teste de estabilidade sem temperatura.
- Página do CPU Boost aberta: 108 a 113 MB e de 0,1% a 0,6% de CPU, em três execuções. Na bandeja: 87 MB.

**Defeitos encontrados e corrigidos antes de publicar**: o Windows Glass falhava se o Windhawk lesse a configuração durante a gravação, o que reprovou a publicação da beta.11, que não saiu; a compatibilidade não mudava ao ligar o leitor de temperatura.

**Não verificado**: temperatura, consumo, tensão e ventoinhas reais; efeito dos perfis (na máquina virtual a frequência não mudou); troca de plano por um usuário comum; interrupção por temperatura e teste de estabilidade em um processador real.

## 0.1.0-beta.10

GitHub Actions, em 25/12/2026, nas mesmas máquinas da versão anterior. Release conferido pelo link público: SHA-256 e atestado de origem válidos.

- Testes automatizados aprovados: 222 do núcleo e 78 do Windows, nenhum reprovado ou ignorado. Autoteste da interface e ciclo do Windows Glass aprovados.
- PawnIO 2.2.0 baixado, conferido, instalado e removido de verdade no Windows Server 2025 x64, a partir do clique em **ver °C** e do **Desfazer** no T9Recovery. Recusar não altera nada.
- O driver aceitou módulos da biblioteca de sensores. Um PawnIO que já era do usuário não foi removido.

**Defeitos encontrados e corrigidos antes de publicar**: a remoção falhava com a pasta do driver em uso; o `N/D` aparecia junto com **ver °C**; um pedido em modo de simulação poderia instalar de verdade.

**Não verificado**: o valor em graus, porque a máquina virtual esconde o sensor; o aviso do Windows a cada abertura; FACEIT, VAC e qualquer outro anticheat.

## 0.1.0-beta.9

GitHub Actions, em 24/12/2026, nas mesmas máquinas da versão anterior. Release conferido pelo link público: SHA-256 e atestado de origem válidos.

- Testes automatizados aprovados: 216 do núcleo e 74 do Windows, nenhum reprovado ou ignorado. Autoteste da interface e ciclo do Windows Glass aprovados.
- O comando exato que o Windows executa ao entrar abre o painel sozinho, sem a janela principal, e o painel volta mesmo depois de fechado.
- Preferências de uma versão anterior recebem a opção ligada uma única vez. Desligada, ela não volta ao reabrir nem ao atualizar.
- Marca de desativado do Gerenciador de Tarefas reconhecida e desfeita ao ligar a opção.

**Não verificado**: ligar um computador de verdade e o tempo que o Windows leva para abrir os programas de inicialização.

## 0.1.0-beta.8

GitHub Actions, em 24/12/2026: Windows Server 2025 x64 e Windows 11 25H2 ARM, os dois sem placa de vídeo real. Release conferido pelo link público: SHA-256 e atestado de origem válidos.

- Testes automatizados aprovados: 215 do núcleo e 73 do Windows, nenhum reprovado ou ignorado. Autoteste da interface aprovado.
- Ciclo real do Windows Glass nas duas máquinas, com o Windhawk 1.7.3 baixado do endereço oficial: primeira ativação em 30 s no x64 e 39 s no ARM, ligar e desligar em 7 a 8 s.
- Níveis, cada componente sozinho, tema claro e escuro, três ativações e desativações seguidas, suspensão e volta, T9Boost reaberto, motor encerrado e religação pela entrada do Windows.
- Falhas: sem internet, instalação cancelada, mudança interrompida, Explorador derrubado de propósito e módulos que não carregam.
- Windhawk do usuário, portátil e instalado: usado sem reinstalar, com o módulo dele intacto no fim.
- Usuário comum instala e remove sem administrador. Só processos da interface do Windows receberam o motor. Ocupa 28 MB no x64 e 23 MB no ARM.
- Consumo medido em [WINDOWS-GLASS.md](WINDOWS-GLASS.md#consumo-medido).

**Defeitos encontrados e corrigidos antes de publicar**: textos ilegíveis no tema claro sobre janelas escuras; "restaurado" informado um instante antes de o Explorador soltar o efeito; instalador deixado para trás após cancelar; chave vazia no registro após remover.

**Não verificado**: placa de vídeo e FPS, CS2 e outros jogos de verdade, qualquer anticheat, reinício real do computador (a entrada no Windows foi simulada), atualização real do Windows, ponto de restauração, mais de um monitor e outras escalas.

## 0.1.0-beta.7

GitHub Actions (Windows Server 2025, sem placa de vídeo real), em 24/12/2026. Release conferido pelo link público: SHA-256 e atestado de origem válidos.

- Testes automatizados aprovados: 186 do núcleo e 59 do Windows, nenhum reprovado ou ignorado. Autoteste da interface aprovado.
- Central de análise no aplicativo publicado, com arquivos descartáveis: pausa, seleção, exclusão definitiva, cópia mantida, `node_modules` removido sem tocar no código, transferência e desfazer.
- Desinstalador que continua em outro processo é esperado; desinstalador fechado sem concluir não é informado como sucesso. Chaves descartáveis do registro.
- Inicialização desativada e devolvida ao valor original.

**Não verificado**: análise de discos inteiros com centenas de milhares de arquivos, transferência entre discos físicos pela central, desinstalação de um programa real e a precisão da última abertura em um computador de uso diário.

## 0.1.0-beta.6

GitHub Actions (Windows Server 2025, sem placa de vídeo real), em 24/12/2026.

- Testes automatizados aprovados: 170 do núcleo e 54 do Windows, nenhum reprovado ou ignorado. Autoteste da interface aprovado.
- Atualização com um programa chamado `cs2.exe` aberto e sendo medido: ele continuou aberto, o T9Boost voltou na bandeja sem janela e retomou a medição.
- Encerrar no meio da medição, inclusive logo depois de ela começar, não deixou o PresentMon aberto. Este teste nasceu de um defeito real encontrado pelo teste de atualização e presente na beta.5.
- Notas de versão conferidas nas telas dos temas escuro e claro.

**Não verificado**: atualização com o Counter-Strike 2 real e o comportamento do aviso de administrador do Windows sobre um jogo.

## 0.1.0-beta.5

GitHub Actions (Windows Server 2025, sem placa de vídeo real), em 23/12/2026. Release conferido pelo link público: SHA-256 e atestado de origem válidos.

- Testes automatizados aprovados: 169 do núcleo e 53 do Windows, nenhum reprovado ou ignorado.
- Autorizar com o jogo já aberto: um programa Direct3D 11 passou a ser medido sem reiniciar, com diferença menor que 15% do ritmo real. Uma segunda partida usou a mesma autorização, e nenhum processo ficou aberto ao final.
- Aplicativo publicado: um clique real em **autorizar** abriu a medição sem tirar o foco da janela ativa.
- Sem quadros, a medição alternou para o modo completo e para outro processo do jogo (fonte de quadros simulada).
- Reconhecimento pela escolha do usuário, pela lista de jogos do Windows e distinção entre tela inteira e janela.

**Não verificado**: o aviso de administrador do Windows (a máquina de testes já é administradora), jogos reais em Vulkan ou OpenGL e o reconhecimento pelo uso da placa de vídeo, que a máquina não tem.

## 0.1.0-beta.4

GitHub Actions (Windows Server 2025, sem placa de vídeo real), em 23/12/2026.

- Testes automatizados aprovados: 162 do núcleo e 44 do Windows, nenhum reprovado ou ignorado.
- FPS: um programa Direct3D 11 com ritmo conhecido foi medido pelo PresentMon com diferença menor que 15%, a partida foi gravada e nenhum medidor ficou aberto depois.
- Release conferido pelo link público: SHA-256 e atestado de origem válidos.
- Permissão: um usuário comum não consegue medir sem o grupo e consegue com ele, sem administrador. Conceder e retirar pelo processo administrativo funciona.
- Painel, com mouse e teclado reais: abre em 352 × 98, não tira o foco ao abrir, clicar ou arrastar, encaixa nos quatro cantos, lembra a posição e responde ao atalho. Tamanho, opacidade e passagem de cliques aplicados.

| Medida | Valor |
| --- | --- |
| CPU com o painel aberto e a janela fechada | 0,05% a 0,1% |
| Memória com o painel aberto e a janela fechada | 87 a 90 MB |
| Memória na bandeja, sem painel | 75 a 82 MB |
| Memória retida após 30 aberturas do painel | Nenhuma |

As cores térmicas foram conferidas com leituras escolhidas pelo teste, porque a máquina não tem sensores.

Defeito encontrado e corrigido antes da publicação: preferências gravadas por uma versão anterior deixavam vazias as opções criadas depois, o que impediria a abertura após a atualização.

**Não verificado**: sensores reais, impacto no FPS de um jogo, vários monitores, outras escalas de tela e uso com o CS2. A lista está em [TESTING.md](../TESTING.md).

## 0.1.0-beta.2

Execução no GitHub Actions (Windows Server 2025), commit `e15b087`, em 23/12/2026.

- Testes automatizados aprovados: 126 do núcleo e 37 do Windows, nenhum reprovado ou ignorado.
- Novos: exclusão definitiva (arquivo escolhido, somente leitura, em uso, alterado, protegido, fora das pastas, junction, hard link e interrupção).
- Autoteste da interface: cancelar a exclusão não altera nada; confirmar remove somente o item escolhido; o T9Recovery deixa de oferecer itens já restaurados.
- Release conferido pelo link público: SHA-256 e atestado de origem válidos.

## 0.1.0-beta.1

Ambiente: Windows Server 2025 x64 no GitHub Actions, 4 threads, 16 GB de RAM, sem placa de vídeo real. O resultado de cada execução fica em [Actions](https://github.com/restrit0/t9boost/actions).

| Conjunto | Resultado |
| --- | --- |
| Núcleo | 123 de 123 aprovados |
| Integração com o Windows | 35 de 35 aprovados |
| Autoteste da interface | 13 páginas em dois temas e dois tamanhos, sem falhas de vinculação; ciclo de quarentena e restauração com hashes iguais |
| Instalador | Instalação interrompida, instalação, atualização, reabertura e desinstalação aprovadas |

| Medida | Valor | Meta |
| --- | --- | --- |
| Memória na bandeja | 75 a 78 MB | Menos de 100 MB |
| CPU na bandeja | 0% | Perto de zero |
| Memória com a janela aberta | 103 a 108 MB | Sem meta definida |
| CPU com a janela aberta | 0,2% a 0,5% | Sem meta definida |
| Abertura da janela | 0,8 s | Rápida |

Os valores são da máquina virtual e podem variar no seu computador.

### Defeitos encontrados pelos testes e corrigidos antes da publicação

- Uma cor e um estilo com o mesmo nome impediam a abertura de Armazenamento.
- A atualização recriava um atalho apagado pelo usuário.
- A página de memória oferecia fechar serviços sem janela, inclusive o antivírus. O pedido não teria efeito, mas a opção foi removida.
- Colunas espremidas escondiam as caixas de seleção em Arquivos antigos.

### Observação

Uma instalação interrompida no meio pode deixar dois arquivos do desinstalador anterior (`unins000`) na pasta do programa. Eles não têm efeito, e a desinstalação registrada no Windows funciona.

### Não verificado

A lista do que depende do seu computador está em [TESTING.md](../TESTING.md). A atualização de uma versão publicada para a seguinte só poderá ser exercida por completo quando existir a segunda versão.
