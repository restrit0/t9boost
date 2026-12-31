# CS2 Boost

Otimização do Counter-Strike 2 com prova: mede, testa uma mudança por vez e mantém só o que melhorou de verdade. O código fica em `T9Boost.Core/Cs2` (regras, sem Windows), `T9Boost.Windows/Cs2` (Steam, Windows, programas e rede) e `Cs2BoostService.cs` (aplicativo).

> Nenhum ganho foi medido no jogo de verdade ainda. A integração contínua não tem o CS2 nem placa de vídeo: lá, o teste A/B é exercitado com um programa que desenha em Direct3D. O resultado que vale é o do seu computador.

## Limites

- O processo do jogo nunca é aberto para leitura ou escrita. Nada é injetado, e nenhum arquivo do jogo além das suas configurações é alterado. O tempo de quadro vem dos eventos do Windows, pelo PresentMon.
- Só valores que o menu do próprio jogo oferece são gravados, e só com o jogo fechado. Uma opção que não existe no arquivo não é criada.
- Resolução, proporção, modo de tela, taxa, brilho e cor são lidos e nunca alterados.
- Sem prioridade alta ou de tempo real, afinidade, parâmetros de inicialização, ajustes de rede, timers, limpeza de memória ou de cache de shaders, overclock, tensão ou BIOS. Parâmetros como `-high`, `-threads`, `-heapsize`, `-tickrate` e `mat_queue_mode` são apontados para você retirar.
- As sombras dinâmicas completas são preservadas em todos os perfis, porque mostram inimigos. O próprio jogo avisa da desvantagem de reduzi-las.
- Não há como prometer risco zero com sistemas anticheat. Se um recurso se mostrar incompatível, ele sai.
- Medir em partidas online não serve: nenhuma é igual à outra.

## Como os arquivos são tratados

`ValveDocument` altera só o número da opção pedida e preserva todo o resto, inclusive o que não conhece. Antes de gravar, `ValveFileTarget` guarda uma cópia em `CS2`, na pasta de dados do T9Boost: a primeira de todas e as 20 mais recentes. `Cs2SettingsManager` registra o valor de antes, grava, lê de volta e, se algo falhar, desfaz o que já tinha feito. Depois que o jogo fecha, o T9Boost confere se ele aceitou os valores. O que você mudar no jogo depois nunca é sobrescrito ao desfazer.

O **limite de FPS** só pode ser ajustado depois que o jogo o gravou uma vez, isto é, depois que você mexeu nele no menu. Antes disso, o valor não existe no arquivo.

## Medição

Cada captura dura de 60 a 120 segundos, depois de um aquecimento de 30. Só conta a superfície do jogo que mais apresentou quadros. A captura é recusada quando o jogo perde o primeiro plano, há uma pausa de mais de um segundo, faltam quadros ou um componente chega ao limite térmico.

| Medida | Fórmula |
| --- | --- |
| FPS médio | quadros ÷ tempo total |
| FPS mediano | 1000 ÷ mediana dos tempos de quadro |
| 1% low e 0,1% low | 1000 ÷ percentil 99 e 99,9 dos tempos de quadro, pelo posto mais próximo. O 0,1% exige 2.000 quadros |
| P95 e P99 | percentis dos tempos de quadro, em ms |
| Variação entre quadros | média da diferença entre um quadro e o seguinte |
| Travada | quadro de 10 ms ou mais, 2,5 vezes acima do ritmo do momento |
| Placa de vídeo ocupada | soma do tempo de trabalho da placa ÷ soma dos tempos de quadro (`msGPUActive`) |
| Entrega até a tela | da entrega do quadro pelo jogo até a exibição (`msUntilDisplayed`). **Não** é a latência entre o mouse e a tela, que nenhum programa mede sozinho |
| Uso fora do jogo | uso total do processador menos o tempo do jogo |

A medição detalhada precisa que o driver de vídeo confirme cada quadro. Sem isso, o benchmark segue pela medição simples: FPS, 1% low e tempos continuam valendo, e a placa de vídeo e a entrega até a tela ficam indisponíveis. Uma comparação nunca mistura as duas. A integração contínua, sem placa de vídeo, só exercita a simples.

Outros programas podem calcular o 1% low de outra forma. Compare sempre resultados do T9Boost entre si. O que o Windows não informa aparece como **Indisponível**.

## Teste A/B

- Ordem padrão A, B, A, B, com duas capturas em cada etapa. A opção mais simples é A, B, com três. São sempre pelo menos três capturas de cada lado.
- A comparação usa medianas. A variação natural é a maior distância entre capturas iguais.
- Uma mudança só é **validada** com pelo menos 3% no FPS médio ou 5% no 1% low, acima da variação natural. Os dois valores podem ser mudados em **Benchmark**.
- Queda de 3% no FPS médio ou no 1% low, quadros 15% mais irregulares, 5 °C a mais ou mais tempo no limite térmico **reprovam**, mesmo que outra medida tenha melhorado. A irregularidade só conta quando muda pelo menos 5% do tempo de quadro: abaixo disso ninguém percebe.
- Dentro da variação natural, o resultado é **inconclusivo**. Trocar de jogo, driver ou Windows no meio do teste também.
- Só fica o que melhorou e você aprovou. O resto é desfeito sozinho, assim que o jogo fecha. Um resultado antigo é marcado quando muda o hardware, o driver, o Windows ou a versão do jogo.
- **Comparar com o original** mede tudo o que está em vigor contra o estado de antes do CS2 Boost.

## Durante o jogo

Só o que você ligar em **Durante o jogo**: o perfil de energia **Jogos** e os programas que você escolher, em prioridade abaixo do normal ou fechados pelo mesmo pedido do X da janela. Tudo é registrado antes e volta quando o jogo fecha ou, se o T9Boost cair, na próxima abertura.

O perfil Jogos não é usado sem leitura de temperatura, perto do limite térmico ou quando você limitou o processador. Se o calor subir na partida, ele sai na hora.

## Fundamentos

| Ajuste | Base | Situação |
| --- | --- | --- |
| NVIDIA Reflex | [NVIDIA](https://www.nvidia.com/en-us/geforce/news/counter-strike-2-released-featuring-nvidia-reflex/) | Recomendado |
| Suavização, sombras, texturas, efeitos e HDR | Predefinições e textos do próprio CS2 1.42.0.2 | Recomendados |
| Reflex + Boost | A NVIDIA avisa que consome mais e reduz um pouco o FPS | Experimental |
| Sem V-Sync | A [Valve](https://help.steampowered.com/en/faqs/view/418E-7A04-B0DA-9032) recomenda G-Sync, V-Sync e Reflex juntos quando os três existem | Experimental |
| FSR, limite de FPS, energia e segundo plano | Dependem do computador | Experimentais |
| Otimizações para jogos em janela | A [Microsoft](https://support.microsoft.com/en-us/windows/hardware/display-graphics/optimizations-for-windowed-games-in-windows-11) limita a jogos que usam o caminho antigo até a tela | A medição diz se há o que ganhar |

Medidor: [PresentMon](https://github.com/GameTechDev/PresentMon), já usado pelo painel. Nenhuma dependência foi adicionada.

## O que não é possível

- Ler se o G-Sync ou o FreeSync está ativo, ou medir a latência do mouse. O limite de FPS do driver é do [GPU Boost](GPU-BOOST.md).
- Medir o caminho até o servidor da partida: só o jogo mostra isso, na telemetria. O T9Boost mede até o roteador.
- Dizer em quais canais estão os módulos de memória.

## Conferir no seu computador

1. Feche o CS2 e abra **CS2 Boost > Analisar computador**. Confira o modelo do processador, da placa, a memória e os 180 Hz.
2. Em **Benchmark**, escolha uma demo, copie o comando, abra o CS2 e cole no console.
3. Com a demo rodando, clique em **Validar** e volte para o jogo. Tudo deve aparecer como OK. **Copiar resultado** leva a lista para a conversa.
4. Clique em **Benchmark** e volte para o jogo até o terceiro par de sons. Compare o FPS com o contador do jogo.
5. Rode **Otimização inteligente** com uma mudança e veja se ela é aplicada ao fechar o jogo e desfeita quando não ajuda.
6. **Restaurar configurações** e confira o menu de vídeo do jogo.
