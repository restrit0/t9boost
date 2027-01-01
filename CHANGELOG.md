# Mudanças

As versões seguem o [versionamento semântico](https://semver.org/lang/pt-BR/). A seção de cada versão é publicada como notas do release.

## 0.1.0-beta.45

- **GPU Boost com o jogo aberto:** alguns drivers aceitam o limite, mas só o usam na próxima abertura do CS2. A página agora avisa e mostra o comando pronto para o limite valer na hora, pelo próprio jogo: é copiar e colar no console.
- **Limite conferido na abertura:** quando o CS2 abre com o limite gravado, o T9Boost mede se ele está valendo. Se não estiver, diz isso, devolve o ajuste do driver e indica o limite do próprio jogo.
- **Números certos na página:** ao sair do jogo para olhar o T9Boost, ela mostra o uso da placa e o FPS de quando você estava jogando, e não os do jogo em segundo plano.
- **Rede:** o roteador é o da conexão que você usa de verdade, mesmo com programas de rede virtual instalados, e mais modelos respondem à medição.

## 0.1.0-beta.44

- **GPU Boost:** página nova em **Otimizações**. Segura o FPS do CS2 no maior valor que não enche a placa de vídeo, com meta de 85% ajustável de 70% a 95%. Entra com o jogo e sai com ele. Vem desligado e exige uma placa NVIDIA.
- **Só o driver:** usa o limitador oficial da NVIDIA, apenas no perfil do CS2. Não altera BIOS, voltagem, clocks nem energia, e não toca no processo do jogo.
- **Calibrar:** mede sem o limite, encontra o melhor e mede de novo. Se os quadros piorarem, o limite é retirado.
- **Rede ou imagem?** Durante a partida, mostra se a instabilidade vem do roteador, do provedor ou da placa de vídeo.
- **Volta ao original:** ao fechar o jogo, ao desligar, depois de uma queda, pelo T9Recovery ou pelo botão da página.
- **Testar neste PC:** grava, confere e devolve um limite no seu driver, com o CS2 fechado.

## 0.1.0-beta.42

- **Painel flutuante:** agora é uma faixa única e baixa, com logotipo, FPS, CPU, GPU e RAM. Os números não empurram mais nada ao mudar, e os botões só aparecem com o mouse por cima.
- **FPS do desktop:** sem jogo aberto, o painel mostra os quadros que o Windows está apresentando de verdade. Com a tela parada o número é baixo, porque não há nada novo para desenhar; ele sobe quando algo se mexe.
- **FPS nos jogos:** a medição é a mesma de antes. Quando um jogo abre, a do desktop para; quando ele fecha, ela volta sozinha.

## 0.1.0-beta.41

- **Painel flutuante:** volta inteiro, com o uso do processador, da placa de vídeo e da memória. Ele estava minimizado, e a seta de detalhes não o trazia de volta. Agora traz.
- **Barra de tarefas:** uma falha passageira não deixa mais o zoom dos ícones e o vidro desligados por tempo indeterminado. O T9Boost tenta de novo sozinho, e esta atualização já faz uma nova tentativa.
- **Religar agora:** se algo do Windows Glass estiver desligado por uma falha, **Glass & Dock** mostra o aviso e religa com um clique.

## 0.1.0-beta.40

- **Arraste magnético:** ao arrastar um widget ou o painel flutuante, nove posições prontas aparecem na tela: os quatro cantos, o meio de cada lado e o centro. Perto de uma delas, a janela é atraída e encaixa com um movimento elástico.
- **Qualquer lugar:** longe das marcas, a janela fica onde você soltar. Com **Shift** pressionado, nada atrai.
- **Bordas:** a janela também pode ficar presa só a uma borda ou à linha do meio, em qualquer altura.
- **Tela toda:** a opção **Usar a tela toda** inclui o espaço da barra de tarefas.
- **Nos ajustes:** escolha a posição em uma lista, e a janela desliza até lá. O encaixe pode ser desligado. Vale para os widgets e o painel.

## 0.1.0-beta.39

- **Brilho dos jogos:** mais fraco e contínuo, sem as linhas entre os tons. A luz agora é desenhada dentro do fundo do menu, e não por cima dele.
- **Alterar ícone:** o botão direito em qualquer aplicativo ou jogo do menu Iniciar aceita PNG, ICO, SVG, WebP e JPG, com fundo transparente e sem distorção. As sobras transparentes em volta do desenho são retiradas, para o ícone ficar do tamanho dos outros.
- **Restaurar ícone original:** fica no mesmo menu e volta só aquele ícone. O brilho do jogo acompanha a troca na hora.

## 0.1.0-beta.38

- **Painel:** o brilho atrás dos jogos ficou com cerca de um terço da força, no mesmo tamanho.

## 0.1.0-beta.37

**Painel**

- O brilho atrás dos jogos ficou **mais fraco, maior e mais desfocado**.
- Os fixados ocupam **cinco colunas**, sem espaço vazio à direita.

## 0.1.0-beta.36

**Painel redesenhado**

- Os **jogos** ficam em uma linha embaixo dos fixados, com um **brilho sutil** atrás de cada ícone, na cor dele. Com mais de cinco, a roda do mouse anda pela linha.
- O **calendário** ganhou setas para ver os outros meses, e o dia de hoje aparece em uma folhinha com o dia da semana.
- O quadro do T9Boost mostra o **ícone, o nome e uma seta**.
- Pesquisa com contorno fino, títulos maiores, medidores e rodapé mais limpos.
- O menu ficou mais baixo, e todas as colunas começam e terminam juntas.

## 0.1.0-beta.35

**Painel**

- Os programas e os jogos ficaram **sem retângulo atrás**. Com o mouse em cima, só o ícone cresce um pouco.
- A coluna de jogos agora é **preta, com pontos sutis**.
- O quadro do T9Boost mostra o **ícone do aplicativo**, sobre o mesmo fundo preto com pontos.
- A imagem do que está tocando aparece **inteira e no formato original**: a miniatura de um vídeo fica na horizontal, com a largura do texto.
- A previsão do tempo ficou **sem fundo**, só com os textos, alinhada com a hora.
- O rodapé mostra a **foto da sua conta do Windows**, ou a inicial com um anel azul, e botões novos para as configurações e a energia.

## 0.1.0-beta.34

**Ícones da barra**

- Um ícone que o Windows demora a entregar, como pode acontecer logo ao ligar o PC, agora é **buscado de novo sozinho**. Antes ele ficava com as bordas corroídas quando o mouse não estava em cima.
- Enquanto o desenho grande não chega, as **bordas são limpas** no próprio ícone.

**Painel**

- **Trocar ícone:** clique com o botão direito em um aplicativo ou jogo e escolha uma imagem ou um programa. **Voltar ao ícone original** desfaz.
- O ícone do **Roblox** vem da versão instalada agora, mesmo que o atalho tenha ficado em uma versão apagada. O do **San Andreas Multiplayer** aparece do tamanho dos outros, sem moldura.
- A hora e a previsão ficaram **sem espaços sobrando**, e o menu, um pouco mais baixo.
- A coluna de jogos agora escurece **até o preto**.
- O quadro do T9Boost tem o **fundo azul do logotipo**, com pontos pequenos.

**Menus**

- Corrigida uma **piscada rápida** que podia aparecer no fim da abertura, principalmente no Tela cheia.

## 0.1.0-beta.33

**Tudo mais fluido**

- O zoom dos ícones da barra e os cinco menus Iniciar agora se movem pela **placa de vídeo**, na **taxa do seu monitor**. Antes, o zoom mudava só umas 60 vezes por segundo, qualquer que fosse o monitor.
- O zoom **segue o mouse na hora**, sem esperar o próximo passo.

**Ícones perfeitos parados**

- Os ícones dos programas na barra usam o **desenho grande também com o mouse longe**: bordas limpas parado e no zoom.

**Sua cidade sozinha**

- A previsão **reconhece a sua cidade** pela localização do Windows, sem você escolher nada. O Windows pede a sua permissão **uma vez**: clique em **Sim**.
- Só as coordenadas da cidade vão para o serviço de previsão. A sua posição exata nunca sai do computador.
- Prefere outra cidade? Escolha em **Aparência > Widgets > Previsão do tempo**, e ela não muda mais sozinha.

## 0.1.0-beta.32

**Barra de tarefas**

- Sem os **quadros cinza** atrás dos ícones: só o ícone cresce.
- Bordas **limpas** no zoom, sem o contorno branco serrilhado.

**Painel do seu jeito**

- **Arraste** os fixados para mudar a ordem e leve qualquer programa de **Fixados** para **Jogos**, e de volta. O botão direito agora também funciona nos jogos.
- A coluna **Jogos** só mostra o que você escolher. Ela começa com o **CS2** e os jogos que você já tinha fixado; o **+** adiciona outros. Nenhum deles se repete nos fixados.
- **CS2 com o ícone oficial**, e ícones pequenos, como o do San Andreas Multiplayer, no tamanho dos outros e sem moldura branca.
- **Previsão completa**: ícone, máxima e mínima, alerta do Windows e as **próximas cinco horas** com chance de chuva. Escolha sua cidade uma vez para ver as horas.
- O **céu de agora** fica atrás da hora: sol, nuvens, chuva ou noite, em movimento lento.
- Medidores menores, agora com a **GPU** e as **temperaturas**.
- Calendário e usuário mais **enxutos**, menu mais estreito e compacto, em **preto e cinza**, sem contornos nos quadros e sem a linha que separava os jogos.

**Abertura**

- Os menus **sobem da barra** ao abrir e **descem** ao fechar.

## 0.1.0-beta.31

**Atualizações mais rápidas**

- O T9Boost não muda por fora nesta versão. Mudou o caminho até você: cada atualização agora é compilada uma vez só e testada em **várias máquinas ao mesmo tempo**.
- O tamanho do teste acompanha o **risco da mudança**. Ajustes de texto e cor saem mais rápido; o que mexe com processador, ventoinhas, limpeza ou instalação continua passando por **todos os testes**.
- Depois de publicada, a versão anterior precisa **encontrar, baixar e comprovar** a nova. Se não conseguir, a publicação é recolhida.

## 0.1.0-beta.30

**Menus Iniciar mais suaves**

- Os cinco menus agora **saem do botão Iniciar**: crescem e aparecem aos poucos, com o vidro acompanhando, e voltam para ele ao fechar.
- Os quadros acendem e afundam de leve com o mouse, e a troca entre fixados, pesquisa e todos os apps também ficou suave.
- Com as animações do Windows desligadas, os menus abrem direto. A página **Menu Iniciar** avisa e tem um botão para **animar só os menus**.

**Painel**

- A **previsão do tempo é a mesma da barra do Windows**, sem escolher cidade. Se a barra não mostrar nenhuma, vale a cidade escolhida no T9Boost.
- Nova **coluna de jogos** ao lado dos fixados, com o último jogado em cima.
- A previsão divide o espaço com o **T9Boost**, os dois alinhados com o relógio e o calendário.

## 0.1.0-beta.29

**Cinco menus Iniciar para escolher**

- Nova aba **Menu Iniciar** em Personalização, com **Vidro, Duas colunas, Painel, Tela cheia e Jogos**. Um clique troca, outro devolve o **original do Windows**.
- Abrem com a **tecla Windows** e com o **botão Iniciar**, já com os seus aplicativos fixados.
- Digite para pesquisar aplicativos, configurações e arquivos. O **botão direito** fixa, desafixa e muda a ordem.
- O Painel mostra **hora, previsão do tempo, calendário, música, CPU e RAM**. O Jogos coloca os seus **jogos instalados** na frente.
- **Nada do Windows é alterado**: durante os jogos, ou se o T9Boost for fechado, o menu original volta sozinho. `Ctrl+Esc` sempre o abre.

**Previsão do tempo na barra**

- A previsão **não tem mais nenhum efeito** ao passar o mouse. O zoom continua igual no Iniciar e nos programas.

## 0.1.0-beta.27

**Zoom da barra refeito**

- O ícone agora **salta da barra e fica por cima de qualquer programa**, como na Dock do Mac. Antes, ele era cortado no alto dela.
- Os programas crescem com o **desenho grande deles**, sem ficar borrados ou serrilhados.
- A **previsão do tempo parou de pulsar**: o botão cresce uma vez e fica parado.
- A barra flutuante não ocupa mais espaço extra da tela por causa do zoom.

**Pasta da barra de tarefas**

- Com os ícones trocados, o **Explorador na barra** também muda. Quem já tinha trocado recebe o novo na primeira abertura, e a barra recarrega **uma única vez**.

## 0.1.0-beta.26

**Ícones do Windows trocados com um clique**

- Nova aba **Ícones** em Aparência: um clique troca, outro **devolve os originais**. São ícones inspirados no macOS, desenhados para o T9Boost.
- Mudam **as pastas, Este Computador, discos, Lixeira, Downloads, Documentos, Imagens, Músicas, Vídeos** e os arquivos que abrem no próprio Windows. Os seus programas continuam com os ícones deles.
- As **pastas**, inclusive Documentos e Downloads, mudam com o Windows Glass ligado.
- Ao trocar, a barra do Windows **some por alguns segundos e volta**. A troca continua depois de reiniciar o PC.

**Zoom na barra de tarefas**

- Os ícones da barra **crescem conforme o mouse passa**, como na Dock do Mac. O ajuste **Zoom ao passar o mouse** fica em Glass & Dock, de 0% (desligado) a 80%.
- A animação só trabalha com o mouse em cima da barra.

## 0.1.0-beta.25

**Painel flutuante visível sobre qualquer fundo**

- Sobre um fundo liso, como um site preto, o vidro sumia e sobravam **só as letras**. Agora o painel tem sempre um **véu bem leve e um contorno fino**, que aparecem no preto, no branco e em qualquer cor.
- Os ajustes de opacidade, desfoque e estilo em **Glass & Dock** continuam valendo para a barra, as pastas e o painel.

**Atualizações mais rápidas**

- A publicação não repete mais os testes que a mesma versão já passou.

## 0.1.0-beta.24

**Painel flutuante: o vidro não some mais com um jogo aberto**

- Com um jogo aberto e pouca opacidade na barra, o painel perdia o desfoque e ficava **só com as letras**. Agora, ao olhar qualquer outra janela, ele mostra o **mesmo vidro da barra e das pastas**.
- **Com o jogo na frente** e **Suspender durante jogos** ligado, o desfoque para, para não pesar, e um fundo translúcido fica no lugar. Para manter o desfoque também dentro do jogo, desligue essa opção em **Glass & Dock**.
- Se o Windows recusar o desfoque, o painel também usa o fundo translúcido, e as **Configurações** avisam.

## 0.1.0-beta.23

**Temperatura do processador: autorizou uma vez, não pede mais**

- A autorização agora **fica guardada no Windows**. Ao ligar o PC, a temperatura aparece sozinha no aplicativo e no painel.
- Se você já lia a temperatura, a própria atualização guarda a autorização, sem outro aviso além do da instalação. Ela continua valendo nas próximas atualizações.
- Se o leitor demorar a responder ou cair, o T9Boost **o abre de novo sozinho**, sem perguntar.
- Se a autorização for recusada ou não puder ser guardada, o T9Boost não insiste: o motivo aparece nas Configurações, e ele só pede de novo quando você clicar.

A permissão vale só para ler a temperatura. Para retirar: **Voltar a avisar**, nas Configurações, ou **T9Recovery**. Desinstalar também a retira.

**Painel flutuante com o mesmo vidro da barra**

- O painel de FPS, CPU, GPU e RAM agora segue o **Windows Glass**: estilo, opacidade, desfoque e tom são os que você escolhe para a barra em **Glass & Dock**. Não há nada a mais para configurar.
- **Mudou, apareceu**: cada ajuste surge no painel na hora, antes mesmo de clicar em Aplicar. Descartar ou desativar o Windows Glass devolve o painel original.
- O **desfoque é de verdade** e usa a **mesma intensidade da barra**, de 1 a 60 px. Ele acompanha o que passa atrás do painel.
- A **borda** clara também segue a da barra: aparece na barra flutuante e some na barra de ponta a ponta.
- Só o fundo muda. Textos, números, logotipo, tamanho e posição continuam iguais.
- Durante um jogo, com **Suspender durante jogos** ligado, o painel mantém a cor e a opacidade e desliga só o desfoque.

**Correções**

- Cancelar o teste do **CPU Boost** em um instante exato podia registrar 0 pontos em um núcleo. Agora aparece sempre **Não medido**.
- O leitor de temperatura fecha em até 2 segundos quando a leitura é cancelada enquanto ele abre. Antes podia levar 10.

## 0.1.0-beta.21

- **Atualizou, abriu**: o T9Boost volta a abrir sozinho no fim da atualização, mesmo que ela não possa ser concluída. Com um jogo aberto, ele volta na bandeja.
- Se você recusar o aviso do Windows, o T9Boost **continua aberto** e avisa que nada mudou.

## 0.1.0-beta.20

**CS2 Boost: otimização do Counter-Strike 2 com prova**

- Nova página **CS2 Boost**, em Otimizações. Ela mede o jogo, testa uma mudança por vez, com e sem ela, e **só mantém o que melhorou de verdade no seu computador**. O que não ajudou é desfeito sozinho.
- **Analisar computador** mostra o que está certo, o que atrapalha e o botão que resolve: jogo, hardware, Windows e rede.
- **Benchmark** com FPS médio, 1% low, 0,1% low, tempo de quadro, temperaturas e **o que limita o seu FPS**.
- **Seis perfis**: Automático, Competitivo, Máximo FPS, Equilibrado, FPS estável e Menos calor. As sombras que mostram inimigos são preservadas, e a resolução nunca é alterada.
- **Durante o jogo**, se você quiser: energia no perfil Jogos e programas escolhidos por você em baixa prioridade ou fechados. Tudo volta quando o jogo fecha.
- **Restaurar configurações** desfaz tudo, também pelo **T9Recovery**. O arquivo original do jogo é guardado antes.
- **Validar neste computador** confere o jogo, os sensores e a medição, sem alterar nada.

O T9Boost não toca no processo do jogo e não promete ganho: quem diz é a medição. Os testes automáticos usaram um programa no lugar do CS2, então **falta conferir com o jogo de verdade**.

## 0.1.0-beta.18

**Janelas de pastas iguais à barra de tarefas**

- O **estilo, a opacidade e o desfoque** que você escolhe para a barra agora valem também para as janelas de pastas, como **Documentos** e **Downloads**. Não há nada a mais para configurar.
- Uma pasta aberta depois já aparece com o mesmo fundo. Textos e ícones continuam inteiros: só o fundo muda.
- A prévia mostra a pasta junto com a barra antes de você aplicar.
- Nas pastas, o Windows só tem uma intensidade de desfoque: em **0** ele desliga, e em qualquer outro valor, liga.
- O desfoque ao vivo pesa mais ao mover janelas. Se sentir peso, deixe o **Desfoque** em 0: a transparência continua.
- Precisa do T9Boost aberto ou na bandeja. Para deixar as pastas de fora, desligue **Explorador de Arquivos** em **Componentes**.

**Removido**

- O **macOS Experience** saiu do aplicativo. Em **Aparência** ficam **Glass & Dock**, **Widgets** e **Cursor**, com tudo o que você já ajustou.

## 0.1.0-beta.15

**macOS Experience, primeira etapa**

- Nova aba **Aparência > macOS Experience**, com três perfis: **Full Experience**, **Balanced** e **Lite**. Um botão liga tudo e o mesmo botão desfaz só o que ele ligou.
- **Barra superior** com o programa em uso, os menus dele quando o Windows permite, conexões, volume, bateria, data e hora. Pode mostrar CPU, GPU e RAM, e se esconder sozinha.
- **Central de controle** (`Ctrl+Alt+C`): Wi-Fi, Bluetooth, volume, brilho, tema escuro, música, perfis do CPU Boost, temperaturas, captura, bloqueio e energia.
- **Pesquisa** (`Alt+Espaço`): aplicativos, arquivos, configurações, contas, medidas, sites e ações. O que você digita não sai do computador.
- **Cantos da tela** com a ação que você escolher.
- **Vidro ajustável**: opacidade, desfoque, reflexo, sombra e arredondamento, com prévia.
- **Temas** para guardar, exportar e importar a sua aparência.
- Durante um jogo, tudo isso sai da tela e devolve os atalhos.

**Glass & Dock: barra de tarefas flutuante**

- A barra do Windows agora pode **flutuar, compacta e centralizada**, com cantos arredondados, e cresce conforme os aplicativos abertos.
- **Bandeja separada**, no canto ou ao lado da barra.
- Ajuste **altura, tamanho e espaço dos ícones, arredondamento, distância da borda, opacidade e desfoque**, com prévia antes de aplicar.
- Aplicativos fixados, notificações, Menu Iniciar e menus são os do próprio Windows. Durante um jogo, tudo volta à forma original.

**Seis modos para a barra**

- **Original, Transparente, Glass, Dock flutuante, Dock escuro e Só ícones.** O transparente também pode ser compacto e centralizado.
- **Opacidade de 0% a 100%** só no fundo: os ícones continuam nítidos.
- **Oculte** a pesquisa, a visão de tarefas, os widgets do Windows e o botão de mostrar a área de trabalho, e ajuste as margens.

**Cursor do mouse**

- **Seis estilos gratuitos**: Windows 11, macOS, Dark, Light, Minimalista e T9, com prévia e aplicação em um clique.
- **Importe** arquivos `.cur` e `.ani`, mude o **tamanho** e escolha um cursor para cada situação.
- Continua depois de reiniciar, sem nada aberto em segundo plano. **Restaurar cursor original** desfaz tudo.

**Widgets na área de trabalho**

- **14 widgets**: relógio, dia da semana, data, calendário, previsão do tempo, anotações, CPU, temperatura, memória, placa de vídeo, armazenamento, internet, ventoinhas e música.
- **Arraste** para mudar de lugar e **puxe o canto** para mudar o tamanho. Fonte, cores, opacidade, fundo Glass, borda e monitor são escolhidos em cada um.
- Ficam **atrás dos programas**, usam as leituras que o T9Boost já faz, param quando estão cobertos e somem durante os jogos.
- **Modo de baixo consumo** e botão para **desativar tudo** de uma vez.

**Correção**

- O campo de atalho do painel flutuante, em Configurações, aparecia vazio. Agora mostra a combinação escolhida.

Tudo começa desligado. Abra **Aparência** no menu para ativar. Na primeira vez, a barra pode levar alguns minutos para ficar pronta. Dock próprio, visualização rápida, papéis de parede e o restante do macOS Experience chegam nas próximas etapas.

## 0.1.0-beta.13

**Fan Boost: controle das ventoinhas**

- Nova aba **CPU Boost > Fan Boost**, com temperatura, rotação do cooler, estado da refrigeração e todas as ventoinhas que a placa-mãe informa.
- **Turbo Cooling**: ventoinhas em 100% por 5, 15, 30 minutos, 1 hora ou até desligar. Só aparece como ligado depois de conferir na placa-mãe, e diz quais ventoinhas responderam.
- **Perfis** Silencioso, Equilibrado, Desempenho, Jogos e Personalizado, com **curvas que você arrasta no gráfico**, salva, importa e exporta.
- **Reforço durante os jogos**, opcional: entra no perfil Jogos com a partida e volta depois que o processador esfria.
- **Proteção térmica**: perto do limite do processador, as ventoinhas vão a 100% em qualquer perfil.
- **Teste das ventoinhas** com a rotação medida em cada velocidade, e diagnóstico que explica quando a temperatura está alta demais para o uso.
- **Restaurar padrão** devolve tudo à BIOS. Fechar o T9Boost também. Se algo falhar, as ventoinhas ficam em 100%, nunca lentas.

**Também mudou**

- O histórico ganhou o período **Sessão**, de até 24 horas, e a **exportação em planilha**.
- O painel flutuante pode mostrar a **rotação do cooler** e o perfil de refrigeração.
- Com o processador perto do limite, o CPU Boost **não aplica** ajustes que geram mais calor.

O controle depende da placa-mãe e ainda **não foi confirmado em um computador real**. Se a sua não aceitar, o T9Boost avisa e mostra o caminho pela BIOS. Feche antes o Fan Control e o Gigabyte Control Center.

## 0.1.0-beta.12

**Temperatura do processador sem avisos**

- Autorize **uma única vez** e a temperatura da CPU passa a aparecer sozinha sempre, como a da GPU, inclusive ao ligar o PC.
- **Só o leitor de temperatura** ganha essa permissão. Ele apenas lê, e o resto do T9Boost continua sem administrador.
- Já usava com o aviso? Clique em **Configurações > Painel flutuante > Temperatura do processador > Abrir sem avisos**.
- **Dá para desfazer** no mesmo lugar, em **Voltar a avisar**, ou no **T9Recovery**. Desinstalar o T9Boost também remove a permissão.
- Se o T9Boost for aberto com um jogo em andamento, a temperatura aparece mesmo assim.

**CPU Boost**

- Nova página no menu com temperatura, uso por núcleo, frequência, consumo, tensão e ventoinhas, e gráficos de **até 60 minutos**.
- **Perfis Eco, Equilibrado e Jogos**, aplicados e conferidos no Windows. O seu plano de energia original não é alterado e volta com um clique, ali ou no **T9Recovery**.
- **Otimização inteligente**: mede, pede a sua autorização, testa e só mantém o que provou o benefício.
- **Benchmark com antes e depois** e **teste de estabilidade**, que param sozinhos perto do limite térmico.
- **Diagnóstico térmico** que considera uso, consumo e tempo, e não só a temperatura do momento.
- **Assistente de BIOS** para Eco Mode, PBO e Curve Optimizer. O T9Boost orienta e testa, mas não altera a BIOS.
- Ao fechar um jogo, um **resumo da partida** com recomendações.

**Também corrigido**

- O **Windows Glass** podia falhar ao aplicar um efeito quando o Windhawk lia o arquivo de configuração no mesmo instante. Agora ele espera a vez.

Consumo, tensão e ventoinhas dependem do seu processador e da sua placa-mãe. O que não puder ser lido aparece como **Indisponível**.

## 0.1.0-beta.10

**Temperatura do processador**

- Clique em **ver °C**, embaixo da CPU no painel, e o T9Boost instala o leitor para você. A temperatura aparece na mesma hora, com uma única autorização do Windows.
- Usa o **PawnIO**, driver gratuito e de código aberto, assinado pela Microsoft. Vem do endereço oficial e é conferido antes de instalar.
- **Dá para desfazer** em **Configurações > Painel flutuante > Remover leitor** ou no **T9Recovery**. Um PawnIO que já era seu nunca é removido.
- Nada é instalado ou removido com um jogo aberto.
- Correção: um PawnIO instalado com o T9Boost aberto só era percebido depois de reabrir o aplicativo.
- Se o processador não informar a temperatura, o painel agora explica em vez de ficar esperando.

## 0.1.0-beta.9

**Painel flutuante com o Windows**

- O painel **abre sozinho sempre que você ligar o PC**, mesmo que tenha sido fechado antes. O T9Boost inicia na bandeja, sem abrir a janela.
- Quem já usava o T9Boost recebe a opção ligada ao atualizar. Para mudar, use **Configurações > Painel flutuante > Abrir junto com o Windows**.
- **Abrir com o Windows** agora mostra a situação real quando o T9Boost foi desativado no Gerenciador de Tarefas, e ligar a opção o reativa.

## 0.1.0-beta.8

**Windows Glass**

- Nova categoria **Personalização**: transparência e desfoque no Explorador de Arquivos, inclusive na área dos arquivos, na barra de tarefas, no Menu Iniciar, na central de notificações, nas configurações rápidas e nos menus clássicos.
- Três níveis: **Leve**, **Equilibrado** e **Intenso**, com prévia sobre o seu papel de parede. Cada componente pode ser ligado ou desligado.
- **Suspende durante os jogos** e volta depois. Enquanto o jogo está aberto, nada do efeito fica em execução.
- **Desfaz tudo** com um clique, na própria página ou no **T9Recovery**. Se o Explorador travar ou algo não for compatível com o seu Windows, o T9Boost desliga só aquela parte.
- Usa o **Windhawk**, gratuito e de código aberto, baixado do endereço oficial e conferido antes de usar. Não pede administrador e ocupa menos de 50 MB. Se você já tem o Windhawk, ele é aproveitado, e os seus módulos não são alterados.

## 0.1.0-beta.7

**Analisar meu PC**

- Um botão no Início analisa tudo de uma vez: temporários e caches, arquivos sem uso, duplicados e grandes em todos os discos, programas, projetos parados, o que abre com o Windows, memória e saúde do PC. Há também análise rápida e personalizada, e dá para pausar.
- **Cada item aparece na própria página**, com miniatura ou ícone, tamanho, local, por que está ali, o que acontece se sair e se dá para recuperar.
- **Resolva ali mesmo**: marque o que quiser, por categoria, só os seguros ou pelo filtro de tamanho, tipo e período. Uma única confirmação apaga, limpa, desinstala ou transfere para outro disco.
- Ao apagar, você escolhe entre guardar na quarentena e apagar de vez. A escolha fica lembrada.
- Nos duplicados, você escolhe qual cópia fica. Uma cópia sempre fica.
- No fim, um resumo mostra o que saiu e o espaço livre antes e depois, medido no disco.

**Também novo**

- **Programas**: lista os instalados com a última abertura registrada pelo Windows e abre o desinstalador oficial, um ou vários. Sem registro de uso, o T9Boost diz isso em vez de chamar de abandonado.
- **Projetos parados**: encontra `node_modules` e builds que podem ser recriados. Projetos alterados nos últimos 30 dias ficam protegidos, e o código nunca é tocado.
- **Inicialização**: impeça um programa de abrir com o Windows e desfaça quando quiser em **T9Recovery**.

## 0.1.0-beta.6

- **Atualização com o jogo aberto**: não é mais preciso fechar o jogo. O T9Boost atualiza e volta na bandeja, sem abrir janela sobre a partida.
- **Notas de versão**: títulos, listas e destaques agora aparecem formatados, no azul do T9Boost, em vez de asteriscos.
- Corrigido: fechar o T9Boost durante uma partida podia deixar o medidor de FPS aberto até o jogo terminar.
- Corrigido: ao abrir o T9Boost no meio de uma partida, o aviso de administrador do Windows podia aparecer sobre o jogo.

## 0.1.0-beta.5

- **FPS sem reiniciar**: quando falta a permissão, o painel mostra **autorizar**. Um clique, a confirmação do Windows, e o FPS aparece na hora, mesmo com o jogo aberto. Depois que você reiniciar o PC, ele não pergunta mais.
- **Mais jogos reconhecidos**: além da Steam e da Epic, agora também os que o Windows conhece e os que ocupam a tela inteira. Em **Desempenho**, dá para adicionar um jogo ou dizer que um programa não é jogo.
- Quando um jogo não entrega quadros no modo leve, a medição tenta sozinha o modo que inclui Vulkan e OpenGL, e os outros processos do jogo.
- O painel mostra só o logotipo, sem o nome ao lado.

## 0.1.0-beta.4

**Painel flutuante de desempenho**

- FPS com 1% low, uso e temperatura da CPU e da GPU e memória, em uma janela pequena sobre o jogo. Abra pelo botão no Início, pela bandeja ou com `Ctrl+Shift+F10`.
- Arraste para qualquer lugar ou encaixe nos cantos. Tamanho, opacidade, monitor, atalho, passagem de cliques e indicadores extras ficam em **Configurações > Painel flutuante**.
- Não tira o foco do jogo e pode abrir e fechar junto com ele.
- Cores térmicas pelo limite do seu modelo. Sem um limite confiável, a temperatura aparece sem cor.
- Nova página **Desempenho**: histórico térmico, temperatura dos SSDs e o resultado de cada partida, com FPS médio, 1% low, 0,1% low, picos de frametime e temperaturas.

**Precisa de uma ação sua**

- **FPS**: clique em **Autorizar** na página Desempenho e reinicie o PC. É uma vez só.
- **Temperatura do processador**: depende do driver PawnIO, que o T9Boost não instala. A página Desempenho explica.
- **Tela cheia exclusiva**: o Windows não mostra o painel. Use tela cheia em janela no jogo.

**Limpeza e armazenamento**

- Armazenamento agora abre em **Liberar espaço**: mostra os temporários e caches, com o botão **Limpar agora**, e os arquivos sem uso por categoria, com acesso direto à lista para apagar.
- No mapa, cada pasta tem **Procurar arquivos sem uso** e **Mostrar no Explorador**.
- Em **Maiores arquivos**, além de transferir, é possível mover para a quarentena ou excluir definitivamente.
- A limpeza agora esvazia as pastas Temp. Antes, só saíam arquivos com mais de 3 dias, e as pastas ficavam. Permanece apenas o que está em uso ou mudou na última hora.
- Novas regras marcadas por padrão: instaladores temporários da Adobe (`C:\adobeTemp`) e de driver NVIDIA e AMD. O cache de mídia da Adobe também passa a vir marcado.
- Novas regras opcionais: cache de shaders e downloads antigos do Windows Update.
- O cache de navegadores não vem mais marcado.
- Atalho para desinstalar programas pelas Configurações do Windows.

## 0.1.0-beta.2

- Arquivos antigos agora tem **Excluir definitivamente**, que apaga do computador sem passar pela quarentena. Pede confirmação, mostra o que será apagado e avisa se houver itens selecionados escondidos por um filtro.
- Arquivos protegidos, em uso ou alterados depois da análise continuam fora do alcance da exclusão.
- Corrigido: depois de restaurar, o T9Recovery ainda mostrava os itens como se estivessem em quarentena.

O que é excluído assim não pode ser recuperado pelo T9Recovery.

## 0.1.0-beta.1

Primeira versão de teste.

Funciona nesta versão:

- Painel com saúde do PC, leituras em tempo real, componentes e jogos detectados.
- Diagnóstico que separa problemas confirmados de possíveis causas e explica cada ponto descontado.
- Limpeza de temporários, relatórios de erros e caches de navegadores e aplicativos, com simulação antes de executar.
- Busca de arquivos antigos com evidências de uso, seleção em massa, quarentena e transferência para outro disco.
- Mapa de armazenamento, maiores arquivos e duplicatas comparadas por conteúdo.
- Quarentena recuperável e T9Recovery, inclusive após uma interrupção no meio da operação.
- Páginas de memória RAM e hardware.
- Atualização pelo próprio aplicativo, com assinatura verificada e volta para a versão anterior.

Ainda não disponível:

- Otimização do Windows com um clique, Game Boost e perfis de utilização, previstos para a versão 1.0.
- Temperatura do processador, que exigiria instalar um driver de terceiros.

O instalador não tem certificado de assinatura de código. O Windows SmartScreen pode mostrar um aviso na primeira execução.
