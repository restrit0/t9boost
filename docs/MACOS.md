# macOS Experience

Barra superior, central de controle, pesquisa rápida, cantos da tela e vidro no estilo do macOS Tahoe, em **Aparência > macOS Experience**. Vem desligado e sai em etapas; o que falta está no [roteiro](../ROADMAP.md).

## Perfis

| Perfil | O que liga |
| --- | --- |
| Full Experience | Superfícies do T9Boost com vidro forte, Windows Glass intenso com dock flutuante, widgets e cursor no estilo do macOS |
| Balanced | Superfícies com vidro médio, Windows Glass leve com dock flutuante e widgets. O seu cursor é mantido |
| Lite | Só a barra superior, a central, a pesquisa e os cantos, sem desfoque nem animações. Não baixa nada e não muda o Windows |

O dock desta etapa é a própria barra de tarefas do Windows, no modo [Dock](WINDOWS-GLASS.md). Desligar a experiência desfaz só o que ela ligou: widgets, vidro ou cursor que você já usava continuam. **Voltar ao Windows original** desliga tudo.

## O que cada parte faz

- **Barra superior**: símbolo do T9, programa em uso, menus do programa, conexão, Bluetooth, volume, bateria, data e hora. Pode mostrar CPU, GPU e RAM, ficar em todos os monitores ou se esconder. As janelas maximizadas começam abaixo dela.
- **Central de controle** (`Ctrl+Alt+C`): Wi-Fi, Bluetooth, volume, brilho, tema escuro, música, perfis do CPU Boost, temperaturas, ventoinhas, painel, widgets, captura, bloqueio e energia.
- **Pesquisa** (`Alt+Espaço`): aplicativos, arquivos, configurações do Windows, páginas do T9Boost, contas, medidas, endereços e ações.
- **Cantos da tela**: uma ação em cada canto, com o ponteiro parado nele. Não acionam em tela cheia nem com um botão do mouse pressionado.
- **Temas**: guarde a aparência atual, exporte e importe em arquivos `.t9tema`. Cidade, anotações, histórico e cursores importados não vão no arquivo.

## Limites, sem rodeios

- **O vidro não é ao vivo.** Na barra superior, é o papel de parede desfocado. Na central e na pesquisa, é uma foto do que estava atrás no momento da abertura. O desfoque contínuo custaria placa de vídeo o tempo todo.
- **Menus do programa** aparecem só nos programas com menu clássico do Windows. Navegadores, aplicativos da Loja e programas com faixa de opções não permitem ler nem acionar os deles, e nada é mostrado no lugar.
- **Não perturbe** e a **troca de aparelho de som** abrem a página do Windows: não há forma oficial de um programa mudá-los.
- **Brilho** depende da tela: notebook ou monitor com DDC/CI ligado.
- **Arquivos na pesquisa** vêm do índice do Windows. Com ele desligado, a pesquisa avisa e o restante funciona. O T9Boost não cria outro índice.
- Um programa aberto como administrador não aceita comandos da barra.

## Desempenho e jogos

Não há processo novo, driver nem gancho de teclado ou mouse. A posição do ponteiro só é lida enquanto há um canto escolhido ou a barra se esconde. As leituras de CPU, GPU e RAM são as que o T9Boost já faz.

Medido em uma máquina do GitHub Actions, sem placa de vídeo: 107 MB e 0,03% de CPU com a barra superior e as leituras, e 109 MB e 0,16% com a experiência completa. Só na bandeja, o T9Boost usa 93 MB. O vidro da barra de tarefas também aumenta o uso do próprio Windows: veja [Windows Glass](WINDOWS-GLASS.md#consumo-medido). O uso da placa de vídeo não foi medido.

Ao abrir um jogo, a barra, a central, a pesquisa, os atalhos e os cantos saem, e o espaço da tela é devolvido. Tudo volta depois. Nada é colocado dentro do jogo.

## Segurança e recuperação

- As superfícies são janelas do T9Boost: nenhum arquivo do Windows é alterado. Fechar o T9Boost já devolve a tela.
- Troca de tema claro ou escuro, vidro e cursor ficam registrados e podem ser desfeitos no **T9Recovery**.
- Se o T9Boost fechar duas vezes seguidas ao abrir a experiência, ela é desligada e você é avisado.
- A barra de tarefas, o Menu Iniciar e a área de trabalho do Windows nunca são removidos.
- O que você digita na pesquisa não sai do computador. Só **Pesquisar na internet**, quando escolhido, abre o navegador. O histórico fica no computador e pode ser desligado ou apagado.

## Programas avaliados

Rainmeter, Seelen UI, Flow Launcher, QuickLook, Lively Wallpaper, AutoHotkey, PowerToys e TranslucentTB não são usados: cada um manteria outro programa aberto para algo que o Windows já oferece por recursos oficiais. O Windhawk continua só no Windows Glass, porque a barra de tarefas não tem recurso oficial para isso. Nada da Apple é usado ou distribuído: nem fontes, sons, imagens ou logotipos.

## Conferir no seu computador

1. Em **Aparência > macOS Experience**, escolha **Lite** e ative. Maximize uma janela: ela começa abaixo da barra.
2. Pressione `Alt+Espaço` e procure um programa e um arquivo seu. Depois `Ctrl+Alt+C` e mude o volume, o brilho e o Wi-Fi.
3. Troque para **Full Experience** e reinicie o computador.
4. Com mais de um monitor, ligue a barra em todos.
5. Abra o CS2: a barra some em alguns segundos e volta ao fechar o jogo.
6. Desative e confira se a tela ficou como antes.
