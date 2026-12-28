# Motor nativo em Rust: avaliação

`src/T9Boost.Motor` desenha janelas flutuantes com Direct2D e DirectWrite, sob demanda, em uma só linha de execução e com recursos compartilhados. **Ainda não faz parte do aplicativo.** Serve para medir antes de trocar o que funciona.

## Decisão do dono, 28/12/2026

Rust só nas novidades. Os widgets, o painel e o zoom da barra continuam como estão. Uma novidade só usa o motor se a medição mostrar ganho sobre fazê-la com o que já existe.

## Medidas de 28/12/2026

Windows Server 2025 do GitHub Actions, sem placa de vídeo. O motor abre 9 janelas (painel e oito widgets) com textos e gráficos parecidos com os reais, atualizadas a cada 1 e 2 segundos, em um programa separado. Os números do aplicativo são da beta.39.

| | Hoje (WPF) | Rust, pelo processador | Rust, DirectComposition |
| --- | --- | --- | --- |
| Memória que as janelas somam | cerca de 7 MB com os widgets; o painel não somou | 4 MB | 7 a 8 MB |
| CPU com tudo à vista | 0 a 0,1% | 0,10 a 0,12% | 0,10 a 0,16% |
| CPU com tudo escondido | 0% | 0% | 0% |
| Sobra depois de 20 aberturas | nenhuma | nenhuma | nenhuma |

O aplicativo na bandeja ocupa de 64 a 81 MB **sem nenhuma janela flutuante**: é o .NET, o WPF, o monitoramento e o menu Iniciar. Trocar só as janelas não mexe nessa parte.

## Limites da comparação

- As cenas do motor são parecidas com as reais, não iguais: faltam mouse, vidro, animações, vários monitores e acessibilidade, que somam consumo.
- A memória do aplicativo varia uns 15 MB entre execuções, mais do que a diferença em jogo.
- Uso de placa de vídeo, impacto no FPS e fluidez a 180 Hz não foram medidos: dependem de um computador com placa de vídeo.
