# Windows Glass

Barra de tarefas flutuante, transparência e desfoque na interface do Windows 11, controlados pelo T9Boost e feitos pelo [Windhawk](https://windhawk.net/), gratuito e de código aberto. Vem desligado.

## O que muda

| Componente | Módulo do Windhawk | Processos |
| --- | --- | --- |
| Explorador de Arquivos | Windows 11 File Explorer Styler 1.7.2 | `explorer.exe` |
| Barra de tarefas | Windows 11 Taskbar Styler 1.11.2; só com a barra flutuante, Taskbar height and icon size 1.3.11; só com zoom, a compilação do T9Boost do Taskbar Icon Pop-Up Animation 1.1.0 | `explorer.exe` |
| Menu Iniciar e pesquisa | Windows 11 Start Menu Styler 1.8 | `StartMenuExperienceHost.exe`, `SearchHost.exe`, `SearchApp.exe` |
| Notificações e configurações rápidas | Windows 11 Notification Center Styler 1.8 | `ShellExperienceHost.exe`, `ShellHost.exe` |
| Menus clássicos ("Mostrar mais opções") | Explorer Translucent Menus 1.4.1 | `explorer.exe` |
| Desenho das pastas, só com os [ícones trocados](ICONES.md) | Resource Redirect 1.3 | `explorer.exe` |

Os estilos são do T9Boost. Fora da barra, eles só mudam fundos. O tema WindowGlass foi avaliado, mas altera também tamanhos, margens e botões de todos os componentes.

## Barra flutuante

É a barra do próprio Windows em outra forma, e não uma cópia dela. Aplicativos fixados, notificações, Menu Iniciar, miniaturas e menus continuam sendo os originais.

- O grupo de aplicativos vira uma barra centralizada, que cresce e encolhe com a quantidade de ícones. A bandeja (relógio, rede, volume) fica em um bloco separado, no canto ou ao lado.
- Ajustes: altura, tamanho dos ícones, espaço entre eles, arredondamento, distância da borda, opacidade e desfoque. **Aplicar** confirma no Windows; antes disso, só a prévia muda.
- A área vazia em volta da barra deixa o clique passar para o que está atrás.
- A barra flutuante não esconde aplicativos enquanto houver espaço na tela.

### Zoom ao passar o mouse

Os ícones crescem sob o ponteiro, e os vizinhos acompanham, como na Dock do Mac. Vem em 40%, vai até 80%, e 0 desliga. Vale para os seis modos, menos Original.

- Quem anima é um módulo dentro do próprio Explorador: o Taskbar Icon Pop-Up Animation 1.1.0, de VibeHurt, com mudanças do T9Boost. O código está em [`src/T9Boost.Barra`](../src/T9Boost.Barra), e o arquivo pronto vai dentro do aplicativo. `compilar.sh` refaz o mesmo arquivo, byte a byte, e o hash fixado é conferido antes de usar. Ele não acessa a rede nem o registro, não grava nada e só lê, dos programas da barra, o ícone deles.
- O ícone ampliado é desenhado em uma janela por cima dos programas, que não recebe cliques. Os botões de verdade não mudam de tamanho nem de lugar, e a barra não ocupa mais espaço da tela.
- **Movimento.** O módulo só diz para onde o ícone vai, a cada movimento do mouse. Quem faz o caminho é o compositor do Windows, na placa de vídeo e na taxa do monitor. O original movia o ícone em um relógio do Windows que anda, no máximo, umas 64 vezes por segundo.
- **Nitidez.** Os programas usam o desenho de 48 pixels deles, no zoom e também parados. Sem isso, o Explorador reduz o ícone sem suavizar as bordas. O desenho só é trocado quando é o mesmo: um programa que muda o próprio ícone, como um contador, continua com o dele. Nada fica rodando para isso: a barra avisa quando um botão muda, e a troca acontece a partir da primeira janela que abrir depois de ligar o PC. O botão Iniciar e a pesquisa não têm outro tamanho e continuam com a imagem da barra.
- **Ícone que falta.** A leitura do desenho grande pode falhar por um tempo, como logo ao ligar o PC. Ela é refeita em 6 s, 15 s, 1 min e 5 min, e quando o botão muda ou o zoom consegue ler. Até lá, os pontos escuros da borda do ícone pequeno recebem a cor dos vizinhos.
- A previsão do tempo fica parada.
- As bordas dos ícones ficam limpas: o Windows entrega alguns sem a cor multiplicada pela opacidade, e sobrava um contorno claro.
- Não há mais o quadro cinza atrás dos ícones, ao passar o mouse ou no programa aberto. O traço embaixo dos programas abertos continua.
- A animação só roda com o ponteiro sobre a barra. Ao sair, tudo volta ao lugar e ela para.
- Com ícones grandes e pouco espaço entre eles, o zoom para antes de um cobrir o vizinho, e a página avisa.
- Mudar o módulo exige compilar de novo, trocar os dois hashes em `GlassCatalog.TaskbarZoom`, dar outro nome à compilação (`Build`) e passar o anterior para `Retired`.
- Até a beta 26 o módulo era o Taskbar Dock Animation, que desenhava dentro da barra e por isso cortava o ícone. Ele é retirado na atualização.
- Se este módulo não servir para a sua versão do Windows, a barra funciona do mesmo jeito, sem o zoom, e a página avisa.

### Modos

| Modo | Forma | Fundo |
| --- | --- | --- |
| Original do Windows | A do Windows | O do Windows; a barra fica fora do Windows Glass |
| Transparente | Inteira ou flutuante | Nenhum |
| Glass | Inteira ou flutuante | Desfoque |
| Dock flutuante | Flutuante | Desfoque |
| Dock escuro | Flutuante, mais baixa | Escuro e liso, sem desfoque; o mais leve dos que têm fundo |
| Só ícones | Flutuante | Nenhum, e sem os botões do sistema |

A opacidade vai de 0% a 100% e vale só para o fundo. Sem fundo, o relógio e os ícones brancos podem sumir sobre um papel de parede claro, e a página avisa. Miniaturas e a lista de aplicativos excedentes mantêm um fundo mínimo para continuarem legíveis.

Podem ser ocultados a pesquisa, a visão de tarefas, os widgets do Windows e o botão de mostrar a área de trabalho. Eles continuam no teclado: `Win+S`, `Win+Tab`, `Win+W` e `Win+D`. Nos modos de dock, o botão de widgets do Windows já começa oculto, porque abre um vão no meio da barra.

A altura e o tamanho dos ícones dependem de um segundo módulo, que precisa consultar os símbolos públicos do Windows na primeira vez. Isso pode levar alguns minutos e exige internet (`ramensoftware.github.io` e, se faltar, o servidor de símbolos da Microsoft, com mais de 100 MB que são apagados depois de usados). Se ele não servir para a sua versão do Windows, a barra flutua do mesmo jeito, na altura original, e a página avisa.

A barra vale para todos os monitores em que o Windows mostra a barra de tarefas. Com um jogo aberto, ela volta à forma original junto com o restante, e o próprio Windows a esconde em tela cheia.

## Janelas de pastas

Com a barra e o Explorador de Arquivos ligados em **Componentes**, as janelas de pastas usam o mesmo modo, a mesma opacidade e o mesmo desfoque da barra, sem ajuste separado.

| Na barra | Nas pastas |
| --- | --- |
| Opacidade de 0% a 100% | A mesma, só no fundo |
| Desfoque em 0 | Sem desfoque |
| Desfoque acima de 0 | O desfoque do Windows, que tem uma intensidade só |
| Transparente e Só ícones | Sem fundo |
| Dock escuro | O mesmo tom no tema escuro. No claro, um tom claro, porque o texto das pastas é preto |
| Original do Windows | As pastas voltam a seguir o nível, como na tabela abaixo |

O módulo do Windhawk deixa o fundo da janela transparente, mas usa uma cor fixa. O T9Boost pede a cor escolhida ao próprio Windows, de fora, e só nas janelas em que o módulo está atuando. Nada a mais entra no Explorador. Ele age quando você muda o ajuste e quando uma janela passa para a frente, sem consultas em intervalos. Ao desativar ou abrir um jogo, o módulo devolve o fundo original.

- O T9Boost precisa estar aberto ou na bandeja. Sem ele, uma pasta nova fica com o vidro escuro do módulo até ele abrir.
- Com pouca opacidade, a leitura dos nomes depende do que estiver atrás. A página avisa abaixo de 30%.
- O Windows às vezes não percebe uma janela que surge atrás da pasta e continua mostrando o que estava lá. Isso também acontece sem o ajuste do T9Boost, e costuma se corrigir quando algo se move atrás. É mais comum com desfoque; sem ele, foi visto uma vez nos testes.
- O Painel de Controle antigo e as janelas de outros programas não mudam.
- O Menu Iniciar, as notificações e as configurações rápidas continuam seguindo o nível.

## Painel flutuante

O painel de desempenho usa o mesmo fundo da barra, lido das mesmas preferências. Não há ajuste próprio nem cópia: `PanelFill` faz a conta a partir de `GlassSettings`.

| Na barra | No painel |
| --- | --- |
| Opacidade de 0% a 100% | A mesma, só no fundo |
| Desfoque de 1 a 60 px | O mesmo desfoque, com a mesma intensidade |
| Desfoque em 0 | Sem desfoque |
| Transparente e Só ícones | Só o véu leve e o contorno |
| Dock escuro | O mesmo tom, nos dois temas |
| Borda clara, só na barra flutuante | A mesma quando a barra a tem; nos outros modos, um contorno cinza fino |
| Tema claro da barra | Fundo claro com textos escuros |
| Altura, cantos, margens e ícones | Não mudam o painel |
| Original do Windows, ou Windows Glass desativado | Aparência original, com a opacidade escolhida em Configurações |

- **Na hora**: cada ajuste na página aparece no painel antes de Aplicar. Descartar, sair da página ou uma falha ao aplicar devolvem o que está em vigor. Tudo chega por eventos, sem consultas em intervalos.
- **Como o desfoque é feito**: uma janela vazia do próprio T9Boost fica logo abaixo do painel, com a mesma conta do módulo da barra: o pincel de fundo do compositor do Windows (`CreateBackdropBrush`) e um desfoque gaussiano do Direct2D (`BlurEffect`). Não há captura de tela, processo novo nem código em outro programa. A janela só existe enquanto há desfoque. Implementação em `BackdropWindow`.
- **Prova de igualdade**: o ciclo do Windows Glass lê na tela a barra de verdade e o fundo do painel sobre a mesma imagem, ponto a ponto, em quatro ajustes, antes do véu.
- **Sem suporte**: se o Windows recusar o efeito, uma cor translúcida, com pelo menos 60% de opacidade, fica no lugar. As Configurações avisam, e o motivo vai para o registro local.
- **Efeitos de transparência desligados no Windows**, economia de energia ligada ou PC sem placa de vídeo: onde haveria desfoque, a cor fica inteira.
- **Com um jogo aberto** e a suspensão ligada, o desfoque para só enquanto o jogo está na frente, e uma cor translúcida, com pelo menos 60% de opacidade, fica no lugar. Ao olhar outra janela, o vidro volta inteiro, mesmo com a barra ainda suspensa. O Windows avisa quando a janela da frente muda. Com a suspensão desligada, o desfoque continua no jogo e tem um custo na placa de vídeo, que só pode ser medido no seu computador.
- **Sempre visível**: desfocar um fundo liso não muda nada nele, e o painel sumia sobre preto. Por isso ele tem um véu cinza de 14%, embaixo da cor da barra, e um contorno fino. O cinza médio clareia o preto e escurece o branco. O véu diminui conforme a opacidade sobe e some em 100%. É a única diferença em relação à barra.
- **Windhawk que você já usava**: se a barra é personalizada por você nele, o painel mantém a aparência original.
- Com pouca opacidade, a leitura depende do que estiver atrás.

## Níveis

A coluna do Explorador vale quando ele não acompanha a barra.


| Nível | Explorador | Demais componentes |
| --- | --- | --- |
| Leve (padrão) | Mica: cores do papel de parede, sem desfoque ao vivo | Desfoque 6, cor a 75% |
| Equilibrado | Acrílico no tema escuro; Mica Alt no claro | Desfoque 15, cor a 62% |
| Intenso | Desfoque mais transparente no tema escuro; acrílico no claro | Desfoque 30, cor a 48% |

A cor é calculada para o texto continuar legível até sobre uma janela toda branca ou toda preta: contraste mínimo de 4,5 nos dois primeiros níveis e de 3 no Intenso. A exceção são as pastas que acompanham a barra, em que a opacidade é a que você escolher, e o Explorador quando usa acrílico ou desfoque, porque o módulo não permite ajustar a cor dele. Com uma janela branca atrás no tema escuro, os textos perdem um pouco de contraste no Equilibrado e bastante no Intenso. No tema claro, com uma janela escura atrás, isso só acontece no Intenso. A página avisa no nível Intenso.

Nos menus clássicos, a cor fica a 70%, 60% e 50%. O Mica é a opção mais barata do Windows: ele desfoca o papel de parede uma vez, em vez de desfocar continuamente o que está atrás da janela.

## Como funciona

1. Confere a versão do Windows (22H2 ou mais nova), a arquitetura e se já existe um Windhawk.
2. Baixa o Windhawk 1.7.3 do GitHub oficial. O arquivo só é usado se o SHA-256 e a assinatura digital do autor conferirem.
3. Extrai o modo portátil em `%LocalAppData%\T9Boost\Glass`. Não há serviço nem administrador. O compilador e a interface do Windhawk são removidos.
4. Baixa os módulos de `mods.windhawk.net`, com versão e SHA-256 fixos em `GlassCatalog.cs`.
5. Liga o motor com uma lista fechada de processos: todo o resto é excluído.
6. Espera o motor informar que cada módulo foi carregado e que o Explorador continua de pé. Só então avisa que ativou.

O painel de notificações e o de configurações rápidas ficam suspensos pelo Windows até serem abertos. Por isso podem aparecer como "Aparece ao abrir".

Enquanto o efeito está ligado, um processo `windhawk.exe` fica aberto. O T9Boost não precisa ficar aberto, exceto para a suspensão durante jogos e para o fundo das pastas. Ao entrar no Windows, uma tarefa curta religa o efeito e termina.

## Jogos

Quando um jogo reconhecido fica aberto por 3 segundos, o motor é encerrado por completo. Ele volta 15 segundos depois que o jogo fecha, para não oscilar quando o jogo troca de processo. O Explorador não é reiniciado em nenhum momento.

O motor nunca entra em jogos, na Steam ou em anticheats. Ainda assim, um anticheat restritivo pode não aceitar programas que modificam a interface do Windows. Isso não foi testado com o VAC, o FACEIT ou outros. Para não correr nenhum risco, desative o Windows Glass antes de jogar.

## Se você já usa o Windhawk

O T9Boost usa o seu em vez de instalar outro. Módulos que você já tinha nunca são alterados: o componente aparece como "Já personalizado por você no Windhawk".

No Windhawk instalado como programa, cada mudança pede administrador. Por isso a suspensão durante jogos e a troca automática entre tema claro e escuro não estão disponíveis nele. Funciona com o Windhawk 1.7.3 até antes do 2.0.

## Desfazer

- **Desativar**, **Restaurar aparência original** e **T9Recovery** fazem o mesmo: encerram o motor, retiram a religação e devolvem a opção de transparência do Windows ao valor original. Os arquivos ficam prontos para religar.
- **Remover componentes** também apaga o que foi baixado. Desinstalar o T9Boost faz isso sozinho.
- Um arquivo que o Windows ainda esteja usando é apagado na próxima abertura do T9Boost.

## Quando algo falha

| Situação | O que acontece |
| --- | --- |
| Sem internet, arquivo trocado ou cancelamento | Nada é alterado e os restos são removidos |
| Um módulo não é confirmado | Só ele é desligado. O T9Boost tenta de novo em 5 minutos, até três vezes, e a cada versão nova dele ou do Windows. **Religar agora** tenta na hora |
| O módulo de altura não é baixado ou não é confirmado | A barra flutua na altura original |
| Nenhum módulo é confirmado | Volta ao ajuste anterior ou à aparência original |
| O Explorador trava logo depois de uma mudança, ou duas vezes em pouco tempo | Os módulos que atuam nele são desligados e tentados de novo no dia seguinte, com os mesmos limites |
| Um módulo sumiu com o restante de pé | É percebido ao abrir o T9Boost ou entrar no Windows, e o efeito é aplicado de novo |
| Queda de energia no meio de uma mudança | A próxima entrada no Windows conclui ou desfaz |
| Atualização do Windows | O efeito é conferido de novo na próxima entrada |

### Arquivo preso por um painel congelado

Nos testes, uma configuração ficou presa por mais de 6 segundos logo depois de o painel do relógio ser aberto. A explicação mais provável, ainda não confirmada: o Windows congela painéis fechados, e um deles parou no meio da leitura. Depois de 1,5 segundo de recusa, o T9Boost pergunta ao Windows quem está com o arquivo (Restart Manager) e encerra o processo **somente** se ele for um dos painéis da lista do Glass, estiver congelado, for da mesma sessão e estiver na pasta do Windows. O Explorador e qualquer outro programa ficam de fora. Um painel congelado não tem janela à vista, e o Windows o abre outra vez quando precisa. Módulos sem mudança não são gravados de novo.

## Consumo medido

Soma do Explorador, do Menu Iniciar, da pesquisa, das notificações, do `dwm.exe` e do `windhawk.exe`, nas máquinas do GitHub, em 24/12/2026. Elas **não têm placa de vídeo**: o processador desenha todo o efeito, o que não acontece em um computador comum. Os números servem para comparar os níveis, e não para prever o seu consumo.

| Cenário | Memória x64 / ARM | CPU movendo uma janela x64 / ARM |
| --- | --- | --- |
| Windows original | 239 / 387 MB | 13% / 9% |
| Leve | 322 / 467 MB | 21% / 19% |
| Equilibrado | 335 / 503 MB | 20% / 28% |
| Intenso | 356 / 514 MB | 46% / 47% |
| Suspenso para o jogo | 375 / 529 MB | 12% / 18% |
| Desativado | 370 / 458 MB | 7% / 6% |

Na beta.18, com as pastas acompanhando a barra, em cinco execuções de 26/12/2026:

| Cenário | CPU movendo uma pasta x64 | ARM |
| --- | --- | --- |
| Windows original | 2,1% a 7,3% | 6,5% a 10,2% |
| Pastas com desfoque, nos três níveis | 31% a 48% | 26% a 60% |
| Pastas com transparência e desfoque em 0 | 2,8% a 4,9% | 12% a 17% |

O nível Leve ficou mais caro do que na tabela acima, porque antes ele não desfocava as pastas ao vivo.

Com tudo parado, o x64 ficou entre 0% e 0,3% de CPU em todos os cenários. O ARM oscilou entre 0% e 5%, inclusive 1,2% sem o efeito.

A memória não voltou ao valor inicial ao suspender ou desativar, embora nenhum código do Windhawk continue carregado no Explorador. Parte dela vem das próprias janelas e menus abertos durante o teste, e não foi possível separar uma coisa da outra. Ela volta ao normal quando o Windows é reiniciado.

## Limites

- O menu de contexto novo do Windows 11 não é alterado: já é translúcido, e nenhum dos módulos usados o controla.
- O efeito usa a composição do Windows e, portanto, a placa de vídeo. O custo nela não foi medido, porque as máquinas de teste não têm uma.
- Com a economia de bateria ou os efeitos de transparência do Windows desligados, o próprio Windows usa cores sólidas.

## Conferir no seu computador

1. Em **Aparência > Glass & Dock**, clique em **Ativar** e confirme o download.
2. Abra uma pasta, o Menu Iniciar, `Win+A` e `Win+N`. Confira se os textos estão legíveis nos temas claro e escuro.
3. Passe pelos três níveis e desligue e ligue um componente. Na barra, passe pelos seis modos, mude a altura, os ícones e a bandeja e clique em **Aplicar**. Com uma pasta aberta, confira se ela muda junto. Abra e feche programas para vê-la se ajustar, e teste o botão direito, as miniaturas e o ícone de notificações. Com mais de um monitor, confira os dois.
4. Com o painel flutuante aberto, mova **Opacidade do fundo** e **Desfoque**: ele deve mudar enquanto você arrasta. Clique em **Aplicar** e confira se painel, barra e pastas combinam.
5. Reinicie o computador. O efeito deve voltar sozinho.
6. Com o T9Boost na bandeja, abra o CS2. Em alguns segundos aparece "Efeitos suspensos durante o jogo.", e `windhawk.exe` some do Gerenciador de Tarefas. Feche o jogo e espere 15 segundos.
7. Clique em **Restaurar aparência original** e confira se tudo voltou.

Para comparar o consumo, abra o Gerenciador de Tarefas em **Processos** e anote CPU, memória e GPU de **Gerenciador de Janelas da Área de Trabalho**, **Windows Explorer** e `windhawk.exe`. Repita com o efeito desligado e em cada nível, sempre com a mesma pasta aberta e a janela em movimento.
