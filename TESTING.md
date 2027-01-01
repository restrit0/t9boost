# Testes

## No GitHub Actions, a cada alteração e antes de publicar

Rodam em várias máquinas virtuais descartáveis ao mesmo tempo, com Windows Server 2025 x64 e Windows 11 ARM, sobre os mesmos arquivos que vão para o usuário. Um teste reprovado ou ignorado impede a publicação.

Mudanças pequenas testam a parte alterada e o que depende dela; mudanças críticas, e uma vez por semana, tudo. A escolha é automática: [docs/PUBLICACAO.md](docs/PUBLICACAO.md).

| Área | O que é verificado | Onde |
| --- | --- | --- |
| Compilação | Avisos são erros; dependências com vulnerabilidade conhecida reprovam | `build.yml` |
| Proteção | Pastas críticas, projetos, credenciais, nuvem, caminhos ambíguos e fora do escopo | `T9Boost.Core.Tests` |
| Links e hard links | Junctions e links simbólicos reais não são atravessados; hard links não contam duas vezes | `T9Boost.Windows.Tests` |
| Caminhos longos, arquivos bloqueados e permissões | Mais de 260 caracteres, arquivo aberto e acesso negado, em NTFS | `T9Boost.Windows.Tests` |
| Falta de espaço e transferência | Volume real de 64 MB cheio e cópia verificada entre C: e D: | `T9Boost.Windows.Tests` |
| Quarentena, integridade e recuperação | Cópia corrompida, conteúdo adulterado, conflito de nomes, queda no meio da operação e banco perdido | `T9Boost.Core.Tests` |
| Duplicatas | Tamanho, hash parcial e hash completo | `T9Boost.Core.Tests` |
| Limpeza | Regras, dados preservados, aplicativo aberto e limpeza real no Windows descartável | ambos |
| Rede e atualização | Assinatura de um release real aceita; falsificações, redirecionamentos e quedas recusados | `T9Boost.Core.Tests` |
| Processo administrativo | Resultados pelo canal; argumentos desconhecidos recusados | `T9Boost.Windows.Tests` |
| Jogos | Reconhecimento pela escolha do usuário, pela lista do Windows e pela tela inteira; um processo com nome de jogo pausa as análises; ao fechar, elas voltam | `T9Boost.Windows.Tests` |
| Medição de FPS | Um programa Direct3D com ritmo conhecido é medido pelo PresentMon e registrado como partida; um usuário comum só mede com a permissão do grupo; autorizar com o jogo aberto mede na hora. FPS do desktop: parado, com uma janela se movendo, por usuário comum e na troca de ida e volta com um programa no papel do jogo, também minimizado | `T9Boost.Windows.Tests` e `tests/instalador` |
| Cálculos de desempenho | FPS, percentis, picos, limites térmicos por modelo, alertas, posição com vários monitores e escalas | `T9Boost.Core.Tests` |
| CPU Boost | Regras com falha em cada etapa, valor ignorado pelo Windows e queda no meio; plano de energia real criado, ativado, lido, restaurado e apagado; cálculo de teste sem erros; perfis, benchmark, cancelamento e T9Recovery na interface | `T9Boost.Core.Tests`, `T9Boost.Windows.Tests` e autoteste do aplicativo |
| Fan Boost | Motor com controlador simulado: curvas, proteção, recusa, falhas de leitura, devolução e suspensão; processo administrativo e vigia por um canal real; recusa em máquina sem ventoinhas; página, editor de curvas e cancelamento na interface. O controlador simulado existe só nos testes | `T9Boost.Core.Tests`, `T9Boost.Windows.Tests` e autoteste do aplicativo |
| Painel flutuante | Foco, clique, arraste com ímã, Shift, tela toda, atalho, cantos, tamanho, opacidade, cores, 40 aberturas sem vazamento e consumo. Com o Windows Glass: cor, opacidade, desfoque e textos medidos na tela em cada modo, prévia, descarte, tema claro, jogo, reabertura, desativação, 30 trocas sem vazamento e custo sobre um programa Direct3D | autoteste do aplicativo |
| Análise do PC | Nenhum arquivo contado duas vezes, sempre resta uma cópia, projetos ativos protegidos, links dentro de dependências não seguidos, remoção interrompida concluída | `T9Boost.Core.Tests` |
| Programas e inicialização | Lista real do Windows, desinstalador que continua em outro processo, desinstalador fechado sem concluir, inicialização desativada e devolvida ao valor original, com chaves descartáveis | `T9Boost.Windows.Tests` |
| Central de análise | Análise real, pausa, seleção, confirmação única, exclusão, transferência e desfazer com arquivos descartáveis | autoteste do aplicativo |
| Windows Glass | Ciclo com o Windhawk verdadeiro, em Windows Server 2025 x64 e Windows 11 ARM: instalação, níveis, componentes, jogo, religação, queda do Explorador, incompatibilidade, sem internet, usuário comum, Windhawk já existente, remoção, processos alcançados e consumo; cor, opacidade e desfoque das janelas de pastas medidos na tela, também em uma janela aberta depois e após desativar | `tests/glass` e testes de unidade |
| Widgets | Mouse e teclado reais: arrastar com ímã e com a mola medida quadro a quadro, bloquear, redimensionar e anotar; atrás dos programas, `Win+D`, parados quando cobertos, fechados durante um jogo, reinício do Explorador, 20 ciclos sem vazamento e consumo; leitura da previsão com respostas guardadas | autoteste do aplicativo e `T9Boost.Core.Tests` |
| Menu Iniciar | No Windows 11 e no Windows Server, com teclado e mouse reais: os cinco menus abrem, pesquisam, fecham e trocam; o original volta quando escolhido, durante um jogo e com a interface travada; a abertura e o fechamento quadro a quadro; o alinhamento do Painel, arrastar, adicionar e remover fixados e jogos e o céu em quatro condições; `Win+D`, tecla presa e consumo escondido |
| CS2 Boost | Detecção, edição do arquivo sem perder nada, fórmulas, decisão, gargalo e perfis; medição do PresentMon, também quando a detalhada não funciona, opções do Windows e prioridade gravadas e devolvidas; benchmark e testes A/B completos com um programa Direct3D no lugar do jogo: um ganho mantido, uma piora desfeita sozinha, queda no meio e volta idêntica do arquivo | `T9Boost.Core.Tests`, `T9Boost.Windows.Tests` e autoteste do aplicativo |
| GPU Boost | Controle, calibração, veredito, rede e volta ao original com placa e driver de teste; formatos que a NVAPI confere, computador sem NVIDIA e contadores do Windows; ponta a ponta com um programa de teste que obedece, ignora ou só lê o limite ao abrir, falha do driver, queda e T9Recovery. Sem placa NVIDIA nem CS2 |
| Ícones | Troca com um clique conferida pela imagem que o Windows entrega, restauração exata, lixeira que enche e esvazia, troca feita por fora, disco novo, recusa do Windows e desenhos em todos os tamanhos; pastas comuns e pessoais medidas na janela do Explorador, trocadas e devolvidas | autoteste do aplicativo, `tests/glass` e `T9Boost.Core.Tests` |
| Zoom da barra | Ponteiro real sobre a barra: o ícone passa por cima de uma janela maximizada, a imagem para com o ponteiro parado, volta ao sair e não gasta processador, em quatro formas de barra e desligado | `tests/glass` |
| Cursor | Os seis estilos aplicados e lidos de volta no Windows, tamanho gravado e aceito pelo Windows, importação, arquivo inválido, troca feita por fora e restauração exata pelo T9Recovery | autoteste do aplicativo e `T9Boost.Core.Tests` |
| Interface | Todas as páginas nos dois temas e em dois tamanhos, falhas de vinculação, ciclo de quarentena e restauração | autoteste do aplicativo |
| Consumo | Menos de 100 MB e menos de 1% de CPU na bandeja | autoteste do aplicativo |
| Instalador | Instalação interrompida, instalação, atualização com o aplicativo aberto, atualização com um jogo aberto e sendo medido, reabertura do T9Boost depois de atualizar e depois de uma atualização que falhou, e desinstalação | `tests/instalador` |
| Publicação | O verificador do aplicativo aceita os arquivos antes e depois de publicados, e a versão anterior encontra, baixa e comprova a nova | `release.yml` |
| Escolha dos testes | Áreas críticas sempre completas, arquivo desconhecido como crítico, aparência e texto separados de comportamento, dependências incluídas | `tools/pipeline` |

Resultados de cada versão em [docs/RELATORIO-DE-TESTES.md](docs/RELATORIO-DE-TESTES.md).

## Dependem do seu computador

Não são considerados aprovados até serem conferidos.

- [ ] Análise completa nos seus discos: tempo, fluidez e se as explicações correspondem aos arquivos
- [ ] Última abertura e classificação dos seus programas, e uma desinstalação de verdade
- [ ] `node_modules` de um projeto parado apagado e recriado
- [ ] Um programa que deixa de abrir com o Windows depois de reiniciar, e volta ao desfazer
- [ ] Windows Glass: roteiro em [docs/WINDOWS-GLASS.md](docs/WINDOWS-GLASS.md#conferir-no-seu-computador)
- [ ] Barra flutuante com os seus aplicativos, em mais de um monitor, e o custo dela na placa de vídeo
- [ ] Widgets: música, cidade reconhecida pela localização do Windows, previsão dela, mais de um monitor e volta depois de reiniciar ([roteiro](docs/WIDGETS.md#conferir-no-seu-computador))
- [ ] Ícones com os seus programas e discos, e depois de reiniciar ([roteiro](docs/ICONES.md#conferir-no-seu-computador))
- [ ] Menus Iniciar: música, seus jogos e os ícones deles, a previsão da sua cidade, as temperaturas, a fluidez no seu monitor, barra flutuante, mais de um monitor e depois de reiniciar ([roteiro](docs/MENU-INICIAR.md#conferir-no-seu-computador))
- [ ] Zoom da barra: suavidade na sua tela de 180 Hz e custo na placa de vídeo
- [ ] Cursor: tamanho visto na tela (na máquina de testes, o Windows aceitou a troca, mas continuou informando 32 pixels) e volta depois de reiniciar ([roteiro](docs/CURSOR.md#conferir-no-seu-computador))
- [ ] Placa de vídeo: uso, temperatura, frequência, memória e consumo
- [ ] Temperatura da CPU com o PawnIO e limites térmicos do seu processador e da sua placa
- [ ] CPU Boost: perfil aplicado na sua conta comum, sem administrador; consumo, tensão, frequência efetiva e ventoinhas; efeito dos perfis na temperatura e no desempenho; interrupção por temperatura; teste de estabilidade longo; perfil mantido depois de reiniciar ([roteiro](docs/CPU-BOOST.md#conferir-no-seu-computador))
- [ ] CS2 Boost com o Counter-Strike 2: detecção, benchmark comparado ao contador do jogo, configurações aceitas pelo jogo, ganho real de cada mudança, medição detalhada da placa de vídeo, proteção térmica e energia durante a partida ([roteiro](docs/CS2-BOOST.md#conferir-no-seu-computador))
- [ ] GPU Boost com a placa NVIDIA e o Counter-Strike 2 ([detalhes](docs/GPU-BOOST.md)):
  - [ ] **Testar neste PC** com o jogo fechado: o driver aceita, confirma e devolve o limite sem administrador
  - [ ] O limite aparece no Painel da NVIDIA, no perfil do CS2, e some ao fechar o jogo
  - [x] O driver muda o limite com o jogo aberto, ou só na abertura: com a RTX 3060 do dono, o CS2 aberto ignorou a mudança (beta.44)
  - [ ] O CS2 aberto já com o limite gravado o respeita
  - [ ] O comando `fps_max` sugerido tira a placa da saturação na partida em andamento
  - [ ] Cena leve e cena pesada: o limite entra, segura e sobe, com o contador do jogo confirmando
  - [ ] Calibração: FPS, 1% low, P99, resposta e perda antes e depois
  - [ ] Reiniciar o PC e encerrar o T9Boost pelo Gerenciador de Tarefas com o limite aplicado
  - [ ] Convivência com Reflex, G-Sync e uma partida em servidor com VAC
- [ ] Fan Boost em uma placa-mãe real: leitura, controle, Turbo, curvas, devolução ao fechar, suspender e reiniciar, e vigia ([roteiro](docs/FAN-BOOST.md#conferir-no-seu-computador))
- [ ] Painel sobre o CS2 em janela sem bordas, FPS comparado ao contador do jogo e impacto no FPS com e sem painel
- [ ] Painel com o vidro da barra: aparência em cada modo, leitura sobre o seu papel de parede e custo do desfoque na placa de vídeo, com e sem jogo
- [ ] Temperatura do processador depois de reiniciar o PC de verdade, com o aviso do Windows ligado: aparece sozinha e sem perguntar
- [ ] Painel aparecendo sozinho depois de ligar o PC de verdade
- [ ] FPS do desktop com placa de vídeo real, a 180 Hz e com monitores de frequências diferentes
- [ ] Troca entre o FPS do desktop e o do CS2: abrir, minimizar, restaurar e fechar o jogo de verdade
- [ ] Painel em mais de um monitor e nas escalas de 125%, 150% e 200%
- [ ] Botão **autorizar** com o aviso do Windows, FPS na hora e, depois de reiniciar, sem perguntar
- [ ] FPS em um jogo Vulkan e em um OpenGL
- [ ] Reconhecimento de um jogo fora da Steam e da Epic
- [ ] SMART dos SSDs e HDs reais
- [ ] Frequência das memórias e taxa de atualização dos monitores
- [ ] Aviso de administrador do Windows ao limpar itens do sistema e ao ler a saúde dos discos
- [ ] Detecção dos jogos instalados e pausa com o CS2 aberto
- [ ] Notebook: bateria e plano de energia
- [ ] Escalas de 125%, 150% e 200%, e mais de um monitor
- [ ] Pastas do OneDrive e do iCloud
- [ ] Análise com centenas de milhares de arquivos
- [ ] Limpeza com Chrome, Discord, Spotify, Claude e Adobe realmente instalados
- [ ] Discord na barra com o mouse longe, logo depois de ligar o PC: bordas lisas em até 5 minutos
- [ ] Ícones do Roblox e do San Andreas Multiplayer na coluna de jogos do Painel
- [ ] Aviso do SmartScreen na instalação
- [ ] Atualização da versão instalada para a próxima publicada, também com um jogo aberto, com o T9Boost voltando a abrir sozinho depois do aviso do Windows (as máquinas do pipeline têm esse aviso desligado)

Sugestão de roteiro: abra o T9Boost, faça o diagnóstico, exporte o relatório, ative a simulação em **Configurações**, analise os arquivos antigos e, só depois, mova poucos arquivos sem importância e restaure-os.

## Rodar localmente

```bash
dotnet test tests/T9Boost.Core.Tests
```

Os testes do Windows exigem Windows. Alguns só rodam como administrador, com `T9BOOST_SMALL_VOLUME` (volume NTFS de até 64 MB) e `T9BOOST_PUBLISH` (pasta do aplicativo publicado). Fora do pipeline, eles aparecem como ignorados, com o motivo.

O autoteste da interface usa somente a pasta informada:

```bash
T9BOOST_DATA=<pasta-descartável> T9Boost.exe --autoteste <pasta-de-saída>
```

Para ver as telas no registro da CI, inclua `[capturas]` na mensagem do commit. `tests/instalador/Testar-Instalador.ps1` altera a máquina e só roda com `CI=true`.
