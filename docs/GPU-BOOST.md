# GPU Boost

Segura o FPS do Counter-Strike 2 no maior valor que mantém a placa de vídeo na meta de uso, de 70% a 95% (padrão de 85%). Vem desligado. Uma placa em 100% acumula quadros na fila, e isso aparece como atraso e engasgos; um limite um pouco abaixo evita a fila.

O limite não aumenta o FPS médio. O ganho possível é de regularidade e resposta, e só é afirmado depois de medido no computador do usuário.

## O que é alterado

Uma única opção: a **taxa máxima de quadros** do perfil do CS2 no driver da NVIDIA, a mesma do Painel de Controle dela. A gravação usa a NVAPI, a biblioteca oficial instalada com o driver (`NvidiaLimiter`), com o ajuste `FRL_FPS` documentado no `nvapi.h`.

- Nunca o perfil global, outro programa ou outro ajuste.
- Nunca BIOS, voltagem, clocks, limite de energia, Reflex, sincronização vertical ou parâmetros de inicialização.
- O processo do jogo não é aberto por este módulo, e nada é carregado nele.
- Sem administrador e sem driver próprio. Se o driver recusar a gravação, o módulo diz isso e para.

## Como decide

`FrameLimitController` recebe o uso da placa e o FPS que o T9Boost já mede, a cada dois segundos, só com o jogo à frente.

| Situação | Duração exigida | Ação |
| --- | --- | --- |
| Acima da meta mais 4 pontos | 10 s, com 70% das leituras acima da meta | Desce de 2% a 10% |
| Abaixo da meta menos 6 pontos, com o FPS encostado no limite | 20 s, e 30 s desde a última mudança | Sobe de 2% a 6% |
| Entre as duas | | Nada muda |

- Depois de cada mudança, 4 segundos de leituras são descartados e as médias recomeçam.
- Se uma subida saturar a placa, o limite volta ao anterior, e esse valor não é tentado de novo por 5 minutos.
- Abaixo de 60 FPS o limite não desce: a página recomenda reduzir os gráficos.
- Um limite que o usuário já usava é o teto. O módulo nunca passa dele.

## O driver muda o limite com o jogo aberto?

A NVIDIA não documenta isso, então o T9Boost mede. Depois de gravar, `LimitVerifier` compara o FPS do jogo com o limite novo:

- **Obedeceu:** o controle continua durante a partida, e a próxima começa do último limite bom.
- **Ignorou duas vezes:** o limite passa a ser gravado antes de o jogo abrir, a partir do que foi medido na partida anterior. Na partida em andamento, a página mostra o comando `fps_max` com o valor calculado para a cena. Quem digita é o usuário, no console do jogo: o T9Boost não envia teclas nem comandos ao CS2.

Um jogo que abre com o limite gravado também é conferido, por `OpeningVerifier`:

- **Seis leituras seguidas no limite:** ele vale, e fica comprovado.
- **Seis seguidas mais de 6% acima:** ele não vale. Se o T9Boost viu a abertura, o ajuste do driver é devolvido e não é gravado de novo, e o caminho passa a ser o `fps_max`.
- **FPS abaixo do limite:** pode ser um menu ou uma cena pesada, e nada é concluído.

No computador do dono (RTX 3060, driver 32.0.16.1656, 31/12/2026), o driver aceitou a gravação e o CS2 aberto continuou em 169 FPS com limite de 146. A abertura com o limite ainda não foi conferida nele.

O resultado vale para a placa e a versão do driver em que foi obtido. Se uma delas mudar, a prova é refeita.

## Calibrar

Com o jogo aberto em uma cena pesada, mede sem limite, procura o maior limite que cabe na meta e mede de novo com ele. Compara FPS, 1% low, P99, variação entre quadros, uso da placa, resposta e perda até o roteador. Se o 1% low e o P99 piorarem mais de 5%, o limite é retirado e o módulo desliga.

É uma medida de cada lado. Para uma prova com repetições, use o teste A/B do [CS2 Boost](CS2-BOOST.md). Enquanto um teste dele está em andamento, o GPU Boost devolve o limite original e espera.

## Rede ou imagem?

Só durante a partida, a cada dois segundos:

- **Roteador:** um ping ao gateway da conexão que o Windows usa para a internet, com resposta, variação e perda. Se ele ignorar os três primeiros, a medida passa a ser o aviso de um pacote que expira nele. Sem nenhuma resposta, não há perda a contar.
- **Provedor:** um pacote que expira no primeiro equipamento fora de casa. O destino é `192.0.2.1`, reservado para documentação pela RFC 5737; nenhum serviço é contatado.
- **Drivers:** tempo de DPC e interrupções do núcleo mais ocupado, pelos contadores do Windows. É tempo ocupado, e não a duração de cada DPC, que exigiria uma captura como administrador.

As leituras são comparadas com o uso da placa no mesmo período para dizer de onde vem a instabilidade. O ping até o servidor da partida não é medido: o jogo já o mostra. Nada é alterado no Wi-Fi ou na rede.

## Volta ao original

O valor original é registrado em `ChangeStore` antes da primeira gravação, e toda gravação é relida. Ele volta:

- ao fechar o jogo, desligar o módulo ou fechar o T9Boost;
- na abertura seguinte, se o T9Boost ou o PC tiver caído;
- por **Restaurar configurações originais**, pelo T9Recovery e pela desinstalação;
- na hora, se o driver não confirmar uma gravação. Depois de três falhas seguidas, o controle para até o fim da partida.

Quando o driver só lê o limite na abertura, ele fica gravado entre as partidas enquanto o módulo estiver ligado. Se o limite for mudado por fora, a escolha do usuário fica.

## Limites conhecidos

- Só placas NVIDIA. AMD e Intel aparecem como indisponíveis.
- O pipeline não tem placa NVIDIA nem o CS2. O controle é provado com um programa de teste e um driver de teste; a gravação no driver real e o efeito no jogo só são comprovados no computador do usuário. A lista está em [TESTING.md](../TESTING.md).
- Compatibilidade com anticheat não é garantida por ninguém além da Valve. O módulo usa só o ajuste que o próprio driver oferece.
