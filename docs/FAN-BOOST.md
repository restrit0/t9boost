# Fan Boost

Controle das ventoinhas da placa-mãe pela temperatura, dentro de **CPU Boost > Fan Boost**. O código fica em `T9Boost.Core/Fans` (regras, sem Windows), `T9Boost.Windows/Fans` (placa-mãe e processo administrativo) e `FanBoostService.cs` (aplicativo).

## Como funciona

| Parte | Função |
| --- | --- |
| `FanEngine` | A cada segundo lê a temperatura, calcula a velocidade, escreve só o que mudou e confere por releitura |
| `BoardFans` | Fala com o controlador da placa-mãe pelo LibreHardwareMonitorLib e pelo driver PawnIO, já usados para ler a temperatura |
| `FanServer` | Processo administrativo que executa o motor. Funciona mesmo se a janela do T9Boost travar |
| `FanGuardian` | Segundo processo. Se o primeiro cair, põe em 100% as ventoinhas que ele controlava |
| `FanSession` | Lado do aplicativo. Enquanto o controle está ativo, a temperatura vem dele, e o leitor separado é dispensado |

Nenhuma dependência nova foi adicionada. O Fan Control não foi integrado porque não é de código aberto. Outro controlador entra no projeto implementando `IFanHardware`, que declara o que realmente permite.

## O que o usuário autoriza

- O aviso do Windows aparece ao ativar o controle. A dispensa do aviso vale só para a leitura da temperatura e não inclui o controle.
- O processo administrativo aceita somente os pedidos de `FanCommand`, com valores conferidos: perfil, Turbo, teste e devolução. Não recebe endereço, registrador, caminho ou comando.
- O controle não liga sozinho com o Windows. Depois de reiniciar, quem manda é a BIOS.

## Limites que valem sempre

- Mínimo de 30% na ventoinha do processador e 20% nas de gabinete. Máximo de 100%. Tensão e modo PWM ou DC não são alterados.
- 100% a partir de 5 °C abaixo do limite do processador e pelo menos 60% a partir de 15 °C abaixo, com qualquer perfil, curva ou teste. No Ryzen 7 5800X, de 90 °C, são 85 e 75 °C. Sem limite conhecido, o motor usa 85 °C.
- Três segundos sem temperatura: 100%. Quinze segundos: o controle volta para a BIOS.
- Conectores com nome de bomba nunca são controlados. O T9Boost não tem como saber se há uma bomba em um conector comum, e por isso pergunta antes do primeiro uso.
- Uma ventoinha que para em velocidade baixa tem o mínimo elevado.
- Subir é imediato. Descer espera e tem folga de 3 °C, para a rotação não oscilar.

## Quando algo dá errado

| Situação | O que acontece |
| --- | --- |
| Fechar o T9Boost | As ventoinhas voltam para a BIOS |
| Interface travada ou encerrada à força | O processo administrativo percebe o canal fechado e devolve o controle |
| Processo administrativo encerrado à força | O vigia põe as ventoinhas em 100% até o PC reiniciar |
| Os dois encerrados ao mesmo tempo | Fica a última velocidade pedida até reiniciar. Nunca é menor que os mínimos acima |
| Suspensão ou hibernação | O controle é devolvido antes e retomado depois |
| Placa-mãe não mantém o valor | Após seis tentativas, a ventoinha volta para a BIOS e aparece como não controlada |
| Reiniciar o PC | A BIOS reassume tudo |

A devolução é confirmada por leitura nos controladores que informam o modo automático, como os da ITE. Nos outros, o T9Boost avisa que não pode confirmar.

## Diagnóstico

O teste pede 50, 75 e 100% e mede a rotação. Com o processador quente, ele só acelera, e a proteção continua valendo. O resultado separa o que foi medido do que é hipótese: o T9Boost não afirma que a pasta térmica ou a montagem estão ruins, porque isso só se confirma olhando.

0 RPM pode ser conector vazio, ventoinha parada de propósito ou sem fio de sinal. "Possivelmente parada" só aparece para uma ventoinha que estava girando, após várias leituras.

Com um programa que sempre controla ventoinhas aberto, como Fan Control ou SIV, o Fan Boost não liga. Com os que só às vezes controlam, como o Gigabyte Control Center, ele avisa e a releitura percebe a disputa. Nenhum programa do usuário é fechado.

## Compatibilidade

- **Confirmada em computador real**: nenhuma placa ainda. As máquinas de teste não têm controlador de ventoinhas.
- **Reconhecida pela biblioteca, sem teste nosso**: placas com controladores ITE, Nuvoton, Fintek e Winbond suportados pelo LibreHardwareMonitor 0.9.6. A B550M AORUS ELITE está na lista, com CPU Fan, System Fan #1 e System Fan #2.
- Na B550M AORUS ELITE, há relatos de controladores Gigabyte que ignoram o comando enquanto o Smart Fan da BIOS está ativo ([discussão no driver it87](https://github.com/frankcrawford/it87/issues/11)). Se acontecer, o Fan Boost mostra a recusa e a BIOS é o caminho.
- Notebooks e computadores de marca costumam não expor o controle.

## Conferir no seu computador

1. Feche Gigabyte Control Center, SIV e Fan Control. Abra **CPU Boost > Fan Boost** e clique em **Ativar controle**.
2. Veja se a temperatura e a rotação do cooler aparecem e quais conectores são controláveis.
3. Clique em **Testar ventoinhas**. A rotação deve subir a cada passo e o ruído deve acompanhar.
4. Ligue o **Turbo Cooling** por 5 minutos e anote a temperatura antes e depois.
5. Aplique o perfil **Desempenho** e use o PC normalmente. Confira se a velocidade em vigor segue a pedida.
6. Clique em **Restaurar padrão** e confira se a rotação volta ao que era.
7. Com um perfil ativo, feche o T9Boost pela bandeja e confira se a rotação volta ao que era.
