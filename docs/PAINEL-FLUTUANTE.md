# Painel flutuante e medições de desempenho

Janela comum do Windows, fora do processo do jogo. Não há injeção de DLL, leitura de memória do jogo, gancho de teclado ou de vídeo, nem driver do T9Boost.

## De onde vem cada número

| Indicador | Origem | Exige |
| --- | --- | --- |
| FPS, 1% low e frametime | [PresentMon](https://github.com/GameTechDev/PresentMon) 2.3.1, da Intel, que lê eventos do próprio Windows (ETW) | Autorização única do Windows |
| FPS do desktop, quando não há jogo | O mesmo PresentMon, apontado para o compositor do Windows (`dwm.exe`) | A mesma autorização |
| CPU, GPU e memória | Monitoramento que o T9Boost já tinha (`LiveMonitor`) | Nada |
| Temperatura da GPU | LibreHardwareMonitor, pela biblioteca do driver de vídeo | Nada |
| Limite e redução por temperatura da GPU | NVML, da NVIDIA | Placa NVIDIA |
| Temperatura da CPU | LibreHardwareMonitor com o driver PawnIO 2.1.0 ou mais novo | PawnIO, instalado com a sua autorização, e administrador |
| Consumo, tensão e frequência efetiva da CPU, ventoinhas e temperatura da placa-mãe | Mesmo leitor da temperatura da CPU, somente leitura | Processador e placa-mãe reconhecidos |
| Temperatura dos discos | Consulta de armazenamento do Windows | Unidade que a informe, em geral NVMe |

Um valor que não pode ser lido aparece como `N/D` ou `—`, com o motivo ao passar o mouse.

### Como o FPS é calculado

- **FPS**: quadros apresentados no último segundo.
- **1% low**: percentil 99 dos tempos de quadro do último minuto, convertido em FPS. Precisa de 200 quadros.
- **0,1% low**, no histórico: o mesmo cálculo sobre a partida toda. Precisa de 2.000 quadros.
- **Pico de frametime**: quadro de 10 ms ou mais que levou mais de 2,5 vezes o ritmo do momento.
- Pausas acima de um segundo são carregamento ou jogo minimizado e não contam.

### FPS do desktop

Sem jogo aberto, o painel mostra quantos quadros por segundo o Windows está apresentando, contados nos eventos do compositor dele.

- **É uma fonte separada.** Tem a própria sessão de eventos, `T9Boost-Desktop`, e o próprio cálculo. O coletor, o cálculo e o reconhecimento dos jogos não mudaram.
- **Nunca se mistura com o do jogo.** Quando um jogo é reconhecido, a medição do desktop para, e só vale a dele, mesmo minimizado. Quando ele fecha, a do desktop recomeça do zero.
- **Tela parada mostra um número baixo.** O Windows só desenha quando algo muda. Alguns quadros por segundo, ou zero, com tudo parado é o correto; o número sobe ao mover janelas, rolar páginas ou ver vídeos.
- **Não é a frequência do monitor.** Com mais de um, vale o mais ativo, sem somar.
- **Janela de dois segundos**, para o número não oscilar. Sem um segundo medido, aparece `—`.
- **Só enquanto é visto.** Existe apenas com o painel aberto, sem jogo e com a permissão. Não entra no histórico de partidas.

## Permissão para medir FPS

O Windows só entrega esses eventos a administradores ou ao grupo **Usuários de Log de Desempenho**. Sem a permissão, o painel mostra **autorizar**. Ao clicar e confirmar no Windows:

1. o seu usuário entra no grupo, o que vale a partir da próxima vez que você entrar no Windows;
2. até lá, um processo do T9Boost mede como administrador, e o FPS aparece na hora.

Se você fechar e abrir o T9Boost antes de reiniciar o PC, o Windows pergunta de novo ao abrir o painel, nunca com um jogo aberto. Depois de reiniciar, a medição não usa mais administrador nem pergunta nada. Para desfazer, use **Retirar permissão** em **Desempenho**.

Desinstalar o T9Boost não retira a permissão. Retire antes pelo botão ou, como administrador:

```
net localgroup "Usuários de log de desempenho" SEU_USUARIO /delete
```

## Temperatura do processador

O Windows não oferece essa leitura. Ela depende do [PawnIO](https://pawnio.eu/), driver de código aberto feito por terceiros e assinado pela Microsoft. O T9Boost o instala somente quando você clica em **ver °C** no painel, ou em **Instalar e ativar** nas Configurações, e confirma.

Como a instalação é feita:

1. Um processo administrativo do T9Boost, autorizado por você, baixa a versão 2.2.0 do endereço oficial, para uma pasta em que só administradores escrevem.
2. O arquivo só é executado se o SHA-256 for o fixado no T9Boost e a assinatura digital for do autor. Endereço, versão e hash não vêm de fora do aplicativo.
3. O mesmo processo começa a ler, sem pedir outra autorização.

Depois disso, um processo somente de leitura roda como administrador enquanto o T9Boost estiver aberto. O acesso ao driver continua restrito a administradores.

### Abrir sem o aviso do Windows

A leitura precisa de um processo administrativo, e é ele que faz o Windows perguntar. A autorização é pedida uma vez e fica guardada, a menos que **Não pedir autorização de novo** seja desmarcado. O T9Boost cria no Agendador de Tarefas a tarefa `T9Boost\Temperatura do processador`, que não tem horário e só começa quando ele pede. É a única exceção à regra de pedir autorização a cada operação administrativa, e estes são os limites:

- **Só leitura.** A tarefa abre o `T9Boost.Leitor.exe`, que aceita apenas o nome de um canal e só sabe iniciar a operação `CpuSensors`. Limpeza, instalação e as demais operações continuam com aviso.
- **Ambiente limpo.** O Windows entrega às tarefas as variáveis de ambiente do usuário, e algumas fazem o .NET carregar código. O iniciador é nativo e as descarta.
- **Arquivos fechados.** A tarefa só é criada se o T9Boost estiver em Arquivos de Programas e se nada na pasta puder ser alterado sem administrador. Em outra pasta, o aviso continua.
- **Tarefa fechada.** O usuário pode vê-la e iniciá-la. Só administradores a alteram ou apagam.
- **Conta comum.** Se outra pessoa é o administrador do PC, o aviso continua.

Quando ela é criada:

- **No clique**, depois da primeira leitura bem-sucedida.
- **Na instalação e em cada atualização**, para quem já tinha ativado a leitura e tem o driver. Aproveita a autorização dada ao instalador e não faz nada em outra conta do Windows.
- **Na abertura do T9Boost**, se ainda faltar, com um único pedido e nunca com um jogo aberto. Se ele for recusado ou a autorização não puder ser guardada, o motivo aparece nas Configurações e o T9Boost só pede de novo no clique.

Ao ligar o PC, o Agendador do Windows pode demorar a responder. O T9Boost espera por ele e abre de novo um leitor que não respondeu ou caiu, até quatro vezes seguidas, sempre sem aviso. Depois disso, o painel volta a mostrar **ver °C**. As regras estão em `CpuStartPolicy`.

Para desfazer: **Voltar a avisar**, T9Recovery ou desinstalar o T9Boost. Quem volta a ser avisado continua assim depois de atualizar.

Um serviço do Windows não foi necessário: ele ficaria aberto o tempo todo como sistema, com mais poder do que a tarefa, que só existe enquanto a leitura acontece.

Qualquer programa da sua conta pode iniciar a tarefa. O que ele consegue com isso é ler a temperatura.

### Remover e conviver com outros programas

- **Remover**: em **Remover leitor**, no T9Recovery ou ao desinstalar o T9Boost, que pergunta. É usado o desinstalador oficial, que para o driver e apaga a pasta e o registro; o Windows guarda uma cópia inativa do pacote no repositório de drivers.
- **PawnIO que já existia**: é aproveitado e nunca é removido. Versões anteriores à 2.1.0 não são usadas.
- **Com um jogo aberto**, nada é instalado ou removido.

O FACEIT [recusava versões anteriores à 2.1.0](https://github.com/namazso/PawnIO.Setup/issues/1). Não há teste do T9Boost com FACEIT nem com VAC. Se você joga em plataformas com anticheat próprio, confira antes.

## Cores térmicas

A cor depende da distância até o limite **do seu modelo**, nunca de uma temperatura fixa. O número está sempre ao lado, para a cor não ser a única indicação.

| Situação | Distância até o limite |
| --- | --- |
| Normal, verde | Mais de 18 °C |
| Elevada, amarelo | 18 °C ou menos |
| Perto do limite, laranja | 8 °C ou menos |
| Crítica, vermelho | 2 °C ou menos |

Origem do limite:

- **Intel**: o próprio processador informa (TjMax).
- **NVIDIA**: o driver informa.
- **AMD Ryzen**: temperatura máxima divulgada para o modelo, somente quando o valor foi confirmado: 5600G, 7600X, 7700X, 7900X, 7950X, 9800X3D, 9950X e 9950X3D (95 °C); 5800X e 5800X3D (90 °C); 7800X3D, 7900X3D e 7950X3D (89 °C). Os valores do [9950X](https://www.amd.com/en/products/processors/desktops/ryzen/9000-series/amd-ryzen-9-9950x.html) e do [9950X3D](https://www.amd.com/en/products/processors/desktops/ryzen/9000-series/amd-ryzen-9-9950x3d.html) constam das páginas da AMD. Os demais vêm de fontes secundárias concordantes, porque o site da AMD não pôde ser aberto durante o desenvolvimento.
- **Outros**: sem cor. O 5600X, por exemplo, ficou de fora porque as fontes divergem. Você ainda pode definir uma temperatura de alerta própria.

O triângulo ao lado da temperatura indica redução de desempenho por calor. Na NVIDIA o driver informa o motivo; no processador, significa que ele chegou ao próprio limite.

## Quais jogos são reconhecidos

Nesta ordem:

1. os que você adicionou em **Desempenho > Jogos**;
2. os instalados pela Steam e pela Epic Games;
3. alguns conhecidos pelo nome, como VALORANT, League of Legends e Roblox;
4. os que o próprio Windows reconhece, a mesma lista do Modo de Jogo;
5. qualquer programa que ocupe o monitor inteiro e use o motor 3D da placa de vídeo, exceto navegadores, reprodutores de vídeo e outros programas conhecidos.

Um jogo em janela que não esteja em nenhuma lista precisa ser adicionado por você. Se um programa for confundido com jogo, use **Não é um jogo**.

A medição começa pelo modo leve, que cobre DirectX. Sem quadros em 8 segundos, tenta o modo completo, que inclui Vulkan e OpenGL, e depois os outros processos do mesmo jogo.

## Aparência

Uma faixa só: logotipo, FPS, CPU, GPU e RAM. Cada coluna tem largura fixa e algarismos de largura igual, para nada se mexer quando os valores mudam. Os botões de fechar, minimizar e expandir aparecem com o mouse por cima, em um lugar reservado. Minimizado, ficam o FPS e as duas temperaturas. O 1% low aparece ao passar o mouse no FPS e nos detalhes.

Com o Windows Glass ligado, o fundo do painel é o da barra de tarefas, sem ajuste separado, e a opacidade das configurações do painel espera. Regras em [WINDOWS-GLASS.md](WINDOWS-GLASS.md#painel-flutuante).

## Abrir junto com o Windows

Ligado por padrão em **Configurações > Painel flutuante > Abrir junto com o Windows**. O T9Boost inicia na bandeja e o painel aparece, mesmo que você o tenha fechado antes de desligar o PC. Fechar o painel vale até a próxima vez que você entrar no Windows.

- Quem já usava uma versão anterior recebe a opção ligada uma única vez, com um aviso. Se você desligar, ela não volta sozinha.
- Se o T9Boost já estava desativado em **Gerenciador de Tarefas > Aplicativos de inicialização**, essa escolha é mantida. Ligar a opção no T9Boost o reativa.
- O Windows pode segurar os programas de inicialização por alguns segundos.

## Limitações

- **Tela cheia exclusiva**: o Windows não mostra outras janelas por cima. Use janela ou janela sem bordas. O T9Boost não tenta contornar isso; a partida continua sendo registrada.
- **FPS do desktop**: programas em tela cheia que o Windows apresenta direto no monitor, sem passar pelo compositor, não entram na conta.
- Placas AMD e Intel mostram a temperatura sem cor, por não informarem um limite.
- Com a passagem de cliques ligada, feche o painel pelo atalho, pela bandeja ou pelas Configurações.

## Privacidade

As partidas ficam em `t9boost.db`, neste computador. Nada é enviado.
