# Widgets da área de trabalho

Relógio, dia da semana, data, calendário, previsão do tempo, anotações, CPU, temperatura do processador, memória, placa de vídeo, armazenamento, internet, ventoinhas e música. Vêm desligados.

## Por que não o Rainmeter

O [Rainmeter](https://www.rainmeter.net/) é gratuito e foi avaliado. Ele exigiria instalar e manter aberto outro programa, com leitura própria de sensores, duplicando a que o T9Boost já faz. Os widgets são janelas do próprio T9Boost: não há processo novo, navegador embutido nem dependência nova.

## Como se comportam

- Ficam presos ao fundo, atrás de qualquer programa, e não aparecem no `Alt+Tab`. Com `Win+D`, continuam à vista.
- Não alteram o Explorador. Se ele reiniciar, eles continuam lá.
- Arraste para mudar de lugar e puxe o canto para mudar o tamanho. O botão direito abre as opções. Tudo é salvo na hora.
- O arraste é magnético: `Magnet` atrai a janela para nove posições prontas, ou só para uma borda ou linha do meio, e fora delas qualquer lugar vale. **Shift** solta o ímã. A mesma regra vale para o painel flutuante. As marcas e os quadros da mola só existem durante o movimento.
- **Usar a tela toda** inclui o espaço da barra de tarefas. Os widgets continuam atrás dela; o painel, com **Sempre visível**, fica à frente.
- Precisam do T9Boost aberto ou na bandeja. Para aparecerem ao ligar o computador, deixe **Iniciar com o Windows** ligado.
- Se o T9Boost fechar duas vezes seguidas ao abri-los, eles são desligados e você é avisado.

O fundo Glass mostra o papel de parede desfocado, calculado uma vez por monitor. Ele não desfoca os ícones da área de trabalho que estiverem atrás do widget, e um papel de parede animado de outro programa não é reconhecido.

## De onde vêm os dados

| Widget | Fonte | Ritmo (baixo consumo) |
| --- | --- | --- |
| CPU, memória, placa de vídeo, temperatura e ventoinhas | O mesmo monitoramento do painel flutuante | 2 s (5 s) |
| Internet | Contadores das conexões ativas no Windows | 2 s (5 s) |
| Música | Controles de mídia do Windows, com capa e botões quando o programa oferece | 3 s (10 s) |
| Armazenamento | Espaço livre de cada disco | 1 min |
| Previsão | [Open-Meteo](https://open-meteo.com/), com cópia guardada no computador | 30 min (60 min) |
| Relógio e calendário | Relógio do Windows | Na virada do minuto |

Um dado que o computador não informa aparece como não disponível, nunca como zero.

Nada é lido para um widget desligado, totalmente coberto por uma janela ou com a tela bloqueada. Durante um jogo, eles são fechados (opção ligada por padrão); se você preferir mantê-los, passam sozinhos ao ritmo de baixo consumo.

## Previsão do tempo e privacidade

O Open-Meteo é gratuito, sem cadastro nem chave, para uso não comercial, e os dados seguem a licença [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). O T9Boost só fala com ele quando há uma cidade, e envia apenas as coordenadas dela, ou o nome que você buscar. Como em qualquer site, o serviço vê o seu endereço IP.

A cidade é reconhecida sozinha (`CityFinder`), a pedido do dono, desde a beta 33:

- Quem informa a posição é o Windows, e só com a sua permissão, que ele pede uma vez e guarda. O T9Boost não liga a localização nem insiste: com ela desligada, mostra o botão que abre a página certa das Configurações.
- O nome vem de uma lista dentro do aplicativo, com os 5.571 municípios do Brasil e as cidades do mundo com mais de 15 mil habitantes. A posição exata não sai do computador, não é guardada e não vai para o registro. Longe de qualquer cidade, vale uma região de uns 10 km, sem nome.
- Só acontece se um menu do T9Boost ou o widget de previsão estiver ligado, nunca durante um jogo, e no máximo a cada seis horas.
- Uma cidade escolhida à mão nunca é trocada. **Esquecer a cidade** também desliga o reconhecimento, e **Reconhecer sozinho** liga de novo.

As anotações ficam em `%LocalAppData%\T9Boost\anotacoes.txt` e não saem do computador.

## Consumo medido

No Windows Server 2025 do GitHub Actions, com os oito widgets do padrão abertos e a janela principal fechada:

| Situação | Memória | CPU |
| --- | --- | --- |
| Só a bandeja, sem widgets | 94,6 a 96,9 MB | 0 a 0,1% |
| Widgets à vista | 107 a 109 MB | 0,05 a 0,08% |
| Widgets à vista, em baixo consumo | igual | 0 a 0,05% |
| Widgets cobertos por outro programa | igual | 0 a 0,05% |

Abrir e fechar todos os widgets 20 vezes não deixou memória nem objetos gráficos para trás. Essas máquinas não têm placa de vídeo, então o uso de GPU não foi medido. Os widgets são desenhados pelo processador, em áreas pequenas e quase paradas.

## Conferir no seu computador

1. Em **Aparência > Widgets**, clique em **Ativar**. Arraste um widget, mude o tamanho pelo canto e reinicie o computador: tudo deve voltar no mesmo lugar.
2. Abra um programa por cima e pressione `Win+D`.
3. Em **Previsão do tempo > Personalizar**, confira a cidade reconhecida, ou busque outra.
4. Toque uma música no Spotify ou no navegador e use os botões do widget.
5. Abra o CS2 com o T9Boost na bandeja: os widgets somem em alguns segundos e voltam ao fechar o jogo.
6. Com mais de um monitor ou escala diferente de 100%, mova um widget para o outro monitor.
