# Vídeos de divulgação

Dois filmes, ambos com 1080 × 300, 20 segundos, 30 FPS, H.264, sem áudio e em loop contínuo:

- `t9boost-twitch-pista-1080x300.mp4`: **A pista**, em 3D. O ícone do T9Boost percorre as palavras.
- `t9boost-twitch-1080x300.mp4`: **Pergunta e resposta**. Um problema, um clique, uma resposta.

## No OBS

Fontes > **+** > **Fonte de mídia** > escolha o arquivo e marque **Loop**. Mantenha a proporção ao reduzir: os títulos foram conferidos a 480 pixels de largura.

## A pista

- O ícone salta sobre "LIMPA" e derruba a pilha de arquivos, aperta "Analisar meu PC" e encaixa "OTIMIZA", atravessa os quadros de "FPS", acende CPU, GPU e RAM, sobe o termômetro de "TEMPERATURA", para ao lado de "T9Boost" e volta à pilha.
- A pista é circular: a volta seguinte é a mesma pista mais adiante, e o arquivo começa com o ícone no ar. Não há abertura nem encerramento.
- O botão, os nomes dos arquivos, os 328 MB, o cartão de alerta e a tela Limpeza são recortes da interface real da `0.1.0-beta.23`. As cores dos rótulos foram ajustadas ao cenário. A tela mostra só a parte de cima e da esquerda da janela.
- As teclas, os quadros e o termômetro são objetos do cenário e não representam uma medição. O vídeo não mostra números de FPS nem de temperatura e não promete ganho de FPS.

Para gerar de novo, com Python 3.13, `pip install bpy==5.3.1 uharfbuzz` e FFmpeg. Leva mais de uma hora sem placa de vídeo, e uma segunda execução aproveita os quadros prontos.

```bash
assets/divulgacao/fonte-pista/exportar.sh assets/divulgacao/t9boost-twitch-pista-1080x300.mp4 <pasta dos quadros>
```

Percurso, tempos e palavras ficam em `fonte-pista/pista.py`.

## Pergunta e resposta

- Uma pergunta, um clique, uma resposta: "PC cheio?" vira "Limpo.", "Windows pesado?" vira "Otimizado.", "Travando?" abre FPS, CPU, GPU e RAM, e "Esquentando?" vira "Você vê na hora.". A marca é só mais uma palavra da conversa.
- O ponto azul nunca some. Ele é o ponto da interrogação, o botão, o ponto final, o bulbo do termômetro e o ícone do T9Boost, e salta de uma cena para a outra. Não há abertura nem encerramento: o arquivo começa no meio da primeira cena, com tudo em movimento.
- Os botões, os nomes dos arquivos, os 328 MB, os alertas de temperatura e a janela do aplicativo são recortes da interface real da `0.1.0-beta.23` no tema claro, capturados na máquina de testes. O cursor é o do estilo "T9", gerado por `CursorArt`.
- Os cartões FPS, CPU, GPU e RAM, o traço embaixo deles e o termômetro são desenhados no filme e não representam uma medição. O vídeo não mostra números de FPS nem de temperatura e não promete ganho de FPS.

Para gerar de novo, requer Node com Playwright, Python com NumPy e Pillow, e FFmpeg.

```bash
assets/divulgacao/fonte/exportar.sh assets/divulgacao/t9boost-twitch-1080x300.mp4
```

Textos e tempos ficam em `fonte/index.html`; as telas, em `fonte/ui`. A fonte dos títulos é a Inter, sob a licença SIL OFL 1.1.
