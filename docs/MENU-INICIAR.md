# Menu Iniciar

Cinco menus do T9Boost no lugar do menu Iniciar do Windows, escolhidos em **Personalização > Menu Iniciar** com um clique. O sexto cartão devolve o original.

| Menu | O que tem |
| --- | --- |
| Vidro | Pesquisa, fixados em seis colunas e sugestões |
| Duas colunas | Todos os aplicativos em ordem alfabética, fixados e atalhos de pastas |
| Painel | Hora, previsão do tempo, calendário, fixados, música, CPU e RAM |
| Tela cheia | Todos os aplicativos com ícones grandes sobre o papel de parede desfocado |
| Jogos | Jogos instalados primeiro, com um botão para jogar, e outros aplicativos |

## Regras

- **Nada do Windows é alterado.** Não há registro, módulo no Explorador nem arquivo trocado. O T9Boost percebe a tecla Windows sozinha e o clique no botão Iniciar pelas funções documentadas do Windows (`SetWindowsHookEx`, no próprio processo) e abre a própria janela. Por isso não há o que desfazer no T9Recovery: escolher o original, ou fechar o T9Boost, já devolve tudo.
- **O original nunca some.** `Ctrl+Esc` sempre o abre. Ele responde sozinho com um jogo aberto, nos primeiros segundos depois de ligar o PC, se a interface não responder em 1,5 segundo e se um menu falhar.
- **Só a tecla Windows interessa.** Nenhuma outra tecla é guardada, contada ou registrada. O mouse só é observado perto da barra de tarefas. Durante os jogos nada é observado. `Win` com outra tecla continua sendo do Windows.
- Os aplicativos, nomes e ícones vêm da lista do próprio Windows (`shell:AppsFolder`), e os fixados são copiados do menu original na primeira vez, pelo comando `Export-StartLayout`.
- A janela fica pronta e escondida entre uma abertura e outra. Escondida, não lê hora, música, previsão nem uso do computador.
- Desligar, reiniciar e sair usam o `shutdown.exe` do Windows, sem forçar o fechamento de programas com trabalho não salvo.
- Os jogos abrem pela própria loja. As capas são as que a Steam já guardou no computador; sem capa, o cartão usa a cor do ícone.
- O desfoque é o do Windows, o mesmo do painel flutuante. Sem ele, o fundo fica quase opaco.

## Uso

Digite para pesquisar aplicativos e páginas das Configurações, ou para procurar nos arquivos. As setas e Enter funcionam em todos. O botão direito fixa, desafixa, leva para o início, abre o local do arquivo e executa como administrador. `Esc` volta e depois fecha.

## Limites

- O menu é do T9Boost: para valer desde que o PC liga, o T9Boost precisa iniciar com o Windows. A página avisa quando isso está desligado.
- Com um programa **executado como administrador** na frente, o Windows não mostra a tecla a outros programas. Nesse caso abre o menu original.
- A previsão usa a cidade dos widgets. Sem cidade, o Painel oferece a escolha.

## Testes

No Windows 11 e no Windows Server, com teclado e mouse de verdade (`--autoteste-menu`): cada menu abre, fecha, pesquisa e fica na frente; o original não abre junto; o clique no botão Iniciar; abrir um programa; `Win+D`; tecla presa; pausa por jogo; interface travada; consumo escondido; escolha e restauração pela página. As opções de energia são conferidas só pelos argumentos, nunca acionadas.

## Conferir no seu computador

1. Escolha cada um dos cinco e aperte a tecla Windows.
2. Clique no botão Iniciar com a barra flutuante ligada.
3. No Painel, toque uma música e confira a capa e os botões.
4. No Jogos, abra o CS2 pelo cartão. Dentro do jogo, a tecla Windows deve abrir o menu original.
5. Reinicie o PC e aperte a tecla Windows.
