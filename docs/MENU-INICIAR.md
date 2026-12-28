# Menu Iniciar

Cinco menus do T9Boost no lugar do menu Iniciar do Windows, escolhidos em **Personalização > Menu Iniciar** com um clique. O sexto cartão devolve o original.

| Menu | O que tem |
| --- | --- |
| Vidro | Pesquisa, fixados em seis colunas e sugestões |
| Duas colunas | Todos os aplicativos em ordem alfabética, fixados e atalhos de pastas |
| Painel | Hora com o céu de agora, previsão das próximas horas, calendário, fixados, seus jogos, música, CPU, GPU e RAM com temperaturas, T9Boost |
| Tela cheia | Todos os aplicativos com ícones grandes sobre o papel de parede desfocado |
| Jogos | Jogos instalados primeiro, com um botão para jogar, e outros aplicativos |

## Regras

- **Nada do Windows é alterado.** Não há registro, módulo no Explorador nem arquivo trocado. O T9Boost percebe a tecla Windows sozinha e o clique no botão Iniciar pelas funções documentadas do Windows (`SetWindowsHookEx`, no próprio processo) e abre a própria janela. Por isso não há o que desfazer no T9Recovery: escolher o original, ou fechar o T9Boost, já devolve tudo.
- **O original nunca some.** `Ctrl+Esc` sempre o abre. Ele responde sozinho com um jogo aberto, nos primeiros segundos depois de ligar o PC, se a interface não responder em 1,5 segundo e se um menu falhar.
- **Só a tecla Windows interessa.** Nenhuma outra tecla é guardada, contada ou registrada. O mouse só é observado perto da barra de tarefas. Durante os jogos nada é observado. `Win` com outra tecla continua sendo do Windows.
- Os aplicativos, nomes e ícones vêm da lista do próprio Windows (`shell:AppsFolder`), e os fixados são copiados do menu original na primeira vez, pelo comando `Export-StartLayout`.
- A janela fica pronta e escondida entre uma abertura e outra. Escondida, não lê hora, música, previsão nem uso do computador.
- **Abertura.** O menu sobe de trás da barra, crescendo a partir do botão Iniciar, em 0,34 segundo, e desce de volta em 0,19. A janela vai até a barra com um vão transparente, para o menu sumir atrás dela. O movimento é do compositor do Windows, na placa de vídeo e na taxa do monitor (`BackdropFilm`): o menu pronto é desenhado uma vez como imagem, e ela se move junto com o desfoque, sem voltar ao aplicativo a cada quadro. No fim, a janela de verdade aparece no mesmo lugar e só então a imagem sai. A imagem é só a do próprio menu; nada da tela é capturado. Sem esse recurso, a própria janela se move. O lugar do botão é lido depois de cada abertura, nunca antes, para não atrasar. Com "Efeitos de animação" desligado no Windows, nada se move, a menos que o usuário peça na página o movimento só dos menus.
- **Previsão.** Temperatura e condição são as que a barra do Windows mostra, lidas do texto que ela oferece aos leitores de tela (`WidgetsButton`), sem internet. Sem previsão na barra, entra a da cidade, pelo Open-Meteo. As próximas horas a barra não informa: também vêm da cidade, no relógio dela.
- **Cidade.** `CityFinder` pergunta a posição ao Windows, que pede a permissão ao usuário uma vez, e `CityIndex` acha a cidade em uma lista dentro do aplicativo. Regras em [WIDGETS.md](WIDGETS.md#previsão-do-tempo-e-privacidade).
- **Alertas.** O vermelho é o alerta que o Windows mostra na barra, com as palavras dele, por até uma hora depois da última vez em que apareceu. O amarelo é uma conta simples sobre a previsão das próximas 12 horas (tempestade, 35° ou mais, chuva a partir de 60%, 5° ou menos) e nunca é apresentado como alerta oficial.
- **Céu.** `SkyPainter` calcula as imagens, sem nenhum arquivo pronto e sem nada da Apple. Elas são pintadas uma vez por condição e depois só deslizam, com o menu aberto. Sem previsão, fica um fundo liso: nenhum céu é inventado.
- **Jogos do Painel.** A linha só tem o que o usuário escolheu (`StartMenuSettings.Games`). Antes da primeira mudança, ela traz o CS2 e os jogos que já estavam fixados, nunca tudo o que está instalado. Um jogo da linha não se repete nos fixados, e removê-lo dela também o desafixa. Um jogo desinstalado some da tela e volta ao mesmo lugar se for reinstalado.
- **Desenho do Painel.** Programas, jogos e previsão não têm quadro atrás: só o ícone cresce com o mouse. As medidas vêm da imagem de referência do dono, reduzida à largura de 1080. Os jogos ficam em uma linha embaixo dos fixados; com mais de cinco, a roda do mouse anda por ela. A luz atrás de cada jogo (`IconPixels.Glow`) é uma imagem pequena feita uma vez a partir do ícone, sem efeito calculado a cada quadro. Com o desfoque ligado, ela é somada ao fundo escuro do menu (`IconPixels.Shine`), que é quase opaco. Não a desenhe solta em uma camada transparente: com HDR ou gerenciamento de cor, o Windows mistura em luz linear, e cada tom fraco vira um degrau visível.
- **Calendário.** As setas mudam o mês mostrado. Ao abrir de novo, o menu volta ao mês de hoje.
- **O que está tocando.** A imagem aparece inteira, no formato em que o programa a entrega (`CoverShape`): um vídeo na horizontal, um disco quadrado. As faixas pretas que o YouTube põe em algumas miniaturas são retiradas.
- **Foto do usuário.** É a que a pessoa escolheu para a conta do Windows, lida só para aparecer no menu. Sem foto, fica a inicial.
- **Ícones.** O de um jogo da Steam é o que ela usa no atalho. Ícones que o Windows entrega sem a cor multiplicada pela opacidade são corrigidos (`IconPixels`), para não sobrar contorno claro; os pequenos são pedidos em um tamanho que o Windows não emoldura e recortados. Quando o Windows entrega a imagem de um programa qualquer, porque o atalho ficou em uma versão apagada ou a imagem guardada está errada, ela vem do próprio programa (`AppProgram`): o do atalho, o mesmo arquivo na pasta da versão mais nova ou o que o programa registrou. Abrir um atalho desses abre a versão mais nova.
- **Alterar ícone.** O botão direito aceita PNG, ICO, SVG, WebP, JPG, BMP, GIF, um programa ou um atalho (`CustomIcons`, `PictureReader`). A imagem é copiada para a pasta do T9Boost, sem as sobras transparentes, em um quadrado de até 256 pontos. Vale só para os menus dele, e **Restaurar ícone original** apaga a cópia. O arquivo escolhido, o programa, o atalho e o registro não mudam. Um SVG passa antes por `SvgCleaner`, que retira programas e endereços: abrir um ícone nunca acessa a internet nem outro arquivo.
- Desligar, reiniciar e sair usam o `shutdown.exe` do Windows, sem forçar o fechamento de programas com trabalho não salvo.
- Os jogos abrem pela própria loja. As capas são as que a Steam já guardou no computador; sem capa, o cartão usa a cor do ícone.
- O desfoque é o do Windows, o mesmo do painel flutuante. Sem ele, o fundo fica quase opaco.

## Uso

Digite para pesquisar aplicativos e páginas das Configurações, ou para procurar nos arquivos. As setas e Enter funcionam em todos. O botão direito fixa, desafixa, leva para o início, troca o ícone, abre o local do arquivo e executa como administrador. `Esc` volta e depois fecha.

Nos menus Vidro, Duas colunas e Painel, segure e arraste um fixado para mudar a ordem. No Painel, arraste entre **Fixados** e **Jogos**, ou da lista de todos os apps para um dos dois; o **+** de Jogos mostra os jogos encontrados e deixa escolher outro programa. Soltar fora de uma área, ou apertar `Esc`, não muda nada.

## Limites

- O menu é do T9Boost: para valer desde que o PC liga, o T9Boost precisa iniciar com o Windows. A página avisa quando isso está desligado.
- Com um programa **executado como administrador** na frente, o Windows não mostra a tecla a outros programas. Nesse caso abre o menu original.
- Com o botão de widgets do Windows desligado ou escondido, a previsão usa a cidade dos widgets do T9Boost. Sem cidade, o Painel diz o motivo e oferece a solução: ligar a localização do Windows ou escolher a cidade.
- Um jogo sem atalho no Windows fica só na coluna de jogos: não há o que fixar.

## Testes

No Windows 11 e no Windows Server, com teclado e mouse de verdade (`--autoteste-menu`): cada menu abre, fecha, pesquisa e fica na frente; o original não abre junto; o clique no botão Iniciar; abrir um programa; `Win+D`; tecla presa; pausa por jogo; interface travada; consumo escondido; no Painel, adicionar pelo +, arrastar a ordem e entre os dois lados, desistir, remover com o botão direito e o céu em quatro condições; escolha e restauração pela página. As opções de energia são conferidas só pelos argumentos, nunca acionadas.

## Conferir no seu computador

1. Escolha cada um dos cinco e aperte a tecla Windows.
2. Clique no botão Iniciar com a barra flutuante ligada.
3. No Painel, toque uma música e um vídeo do YouTube, e confira a imagem e os botões. Veja se a foto da sua conta apareceu.
4. No Painel, veja se a cidade apareceu sozinha na previsão, compare a temperatura com a da barra e confira os ícones do CS2, do Roblox e do San Andreas Multiplayer na coluna de jogos. Troque um deles com o botão direito e volte ao original.
5. Arraste um fixado para outro lugar e um programa para os jogos.
6. No Jogos, abra o CS2 pelo cartão. Dentro do jogo, a tecla Windows deve abrir o menu original.
7. Reinicie o PC e aperte a tecla Windows.
